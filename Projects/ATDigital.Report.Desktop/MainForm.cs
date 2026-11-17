using Microsoft.Web.WebView2.WinForms;
using Seal.Forms;
using Seal.Model;

namespace ATDigital.Desktop;

internal sealed class MainForm : Form
{
    private readonly ReportService _service;
    private readonly ListBox _bays = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 13), ItemHeight = 42, IntegralHeight = false };
    private readonly DateTimePicker _from = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "dd/MM/yyyy HH:mm", Width = 154 };
    private readonly DateTimePicker _to = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "dd/MM/yyyy HH:mm", Width = 154 };
    private readonly ComboBox _interval = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 65 };
    private readonly Button _view = new() { Text = "Xem", AutoSize = true }, _export = new() { Text = "Xuất Excel", AutoSize = true }, _exportAll = new() { Text = "Xuất tất cả ngăn lộ", AutoSize = true }, _cancel = new() { Text = "Huỷ", AutoSize = true, Enabled = false };
    private readonly Button _latestPeriod = new() { Text = "Kỳ có dữ liệu", AutoSize = true };
    private readonly Label _emptyNotice = new() { Dock = DockStyle.Top, Height = 58, Padding = new Padding(12, 8, 12, 4), BackColor = Color.FromArgb(255, 247, 220), ForeColor = Color.FromArgb(115, 77, 16), Visible = false };
    private readonly Panel _content = new() { Dock = DockStyle.Fill, BackColor = Color.White };
    private readonly ToolStripStatusLabel _status = new() { Text = "Sẵn sàng", Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripMenuItem _connectionMenu = new("Đổi kết nối…"), _testMenu = new("Kiểm tra kết nối");
    private CancellationTokenSource? _operation;
    private Report? _activeReport;
    private ReportViewerForm? _viewer;
    private bool _busy, _suppressSelection;
    private readonly bool _smoke;
    private readonly string _evidenceDirectory;
    public event Func<string, DateTime, DateTime, CancellationToken, Task>? ExportRequested;

    public MainForm(ReportService service, bool smoke = false, string? evidenceDirectory = null)
    {
        _service = service; _smoke = smoke; _evidenceDirectory = evidenceDirectory ?? Path.Combine(AppSettings.DataDirectory, "temp");
        Text = "ATDigital Report"; Font = new Font("Segoe UI", 10); MinimumSize = new Size(1120, 760); StartPosition = FormStartPosition.CenterScreen;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        var saved = AppSettings.LoadWindow(); Size = new Size(Math.Max(1120, saved.Width), Math.Max(760, saved.Height));
        if (saved.Maximized) WindowState = FormWindowState.Maximized;
        var menu = new MenuStrip(); var config = new ToolStripMenuItem("Kết nối"); config.DropDownItems.AddRange([_connectionMenu, _testMenu]); menu.Items.Add(config); MainMenuStrip = menu;
        var sidebar = new Panel { Dock = DockStyle.Left, Width = 160, Padding = new Padding(16), BackColor = Color.FromArgb(233, 241, 249) };
        var title = new Label { Text = "ATDIGITAL\nREPORT\n\nNGĂN LỘ", Dock = DockStyle.Top, Height = 122, ForeColor = Color.FromArgb(28, 65, 99), Font = new Font("Segoe UI", 12, FontStyle.Bold) };
        _bays.BackColor = sidebar.BackColor; _bays.Items.Add(ReportService.OverviewName); _bays.Items.AddRange(ReportService.Bays); sidebar.Controls.Add(_bays); sidebar.Controls.Add(title);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 83, Padding = new Padding(12, 10, 0, 0), WrapContents = true, BackColor = Color.FromArgb(244, 247, 251) };
        foreach (var control in new Control[] { new Label { Text = "Từ", AutoSize = true, Padding = new Padding(0, 5, 0, 0) }, _from, new Label { Text = "Đến", AutoSize = true, Padding = new Padding(0, 5, 0, 0) }, _to, new Label { Text = "Phút", AutoSize = true, Padding = new Padding(0, 5, 0, 0) }, _interval, _view, _latestPeriod, _export, _exportAll, _cancel }) toolbar.Controls.Add(control);
        toolbar.SetFlowBreak(_cancel, true);
        toolbar.Controls.Add(new Label { Text = "Giờ Việt Nam (UTC+7). Khoảng từ Từ đến trước Đến. Bảng và Excel cố định 30 phút/dòng.", AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(0, 7, 0, 0) });
        toolbar.AutoSize = true; toolbar.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        var right = new Panel { Dock = DockStyle.Fill }; right.Controls.Add(_content); right.Controls.Add(_emptyNotice); right.Controls.Add(toolbar);
        var statusStrip = new StatusStrip(); statusStrip.Items.Add(_status);
        Controls.Add(right); Controls.Add(sidebar); Controls.Add(statusStrip); Controls.Add(menu);
        _interval.Items.AddRange(ReportService.Intervals.Select(x => (object)x).ToArray()); _interval.SelectedItem = ReportService.Intervals.Contains(saved.Interval) ? saved.Interval : 30;
        _from.Value = saved.From; _to.Value = saved.To > saved.From ? saved.To : saved.From.AddDays(1);
        _suppressSelection = true; _bays.SelectedItem = ReportService.Bays.Contains(saved.Bay) || saved.Bay == ReportService.OverviewName ? saved.Bay : "132"; _suppressSelection = false;
        _view.Click += async (_, _) => await ViewAsync();
        _latestPeriod.Click += async (_, _) => await SelectLatestPeriodAsync();
        _bays.SelectedIndexChanged += async (_, _) => {
            if (!_suppressSelection && !_busy) {
                if (SelectedBay == ReportService.OverviewName) { _from.Value = VplTime.Now.Date; _to.Value = VplTime.Now; }
                await ViewAsync();
            }
        };
        _cancel.Click += (_, _) => { _operation?.Cancel(); ReportService.Cancel(_activeReport); _status.Text = "Đang huỷ…"; };
        _connectionMenu.Click += async (_, _) => { if (ConfigureConnection()) await ViewAsync(); };
        _testMenu.Click += async (_, _) => await TestConnectionAsync();
        _export.Click += async (_, _) => await ExportAsync(false); _exportAll.Click += async (_, _) => await ExportAsync(true);
        Shown += async (_, _) =>
        {
            if (_smoke) { await SmokeAsync(); return; }
            if (AppSettings.LoadPassword(_service.Settings) is null && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PGPASSFILE")) && !ConfigureConnection()) return;
            await ViewAsync();
        };
        FormClosing += (_, _) =>
        {
            _operation?.Cancel(); ReportService.Cancel(_activeReport);
            var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            AppSettings.SaveWindow(new WindowSettings { Bay = SelectedBay, From = SelectedFrom, To = SelectedTo, Interval = SelectedInterval, Width = bounds.Width, Height = bounds.Height, Maximized = WindowState == FormWindowState.Maximized });
        };
    }
    private string SelectedBay => _bays.SelectedItem?.ToString() ?? "132";
    private DateTime SelectedFrom => new(_from.Value.Ticks - _from.Value.Ticks % TimeSpan.TicksPerMinute, DateTimeKind.Unspecified);
    private DateTime SelectedTo => new(_to.Value.Ticks - _to.Value.Ticks % TimeSpan.TicksPerMinute, DateTimeKind.Unspecified);
    private int SelectedInterval => _interval.SelectedItem is int value ? value : 30;
    private void SetBusy(bool value, string message)
    {
        _busy = value; _status.Text = message; _status.ForeColor = Color.FromArgb(28, 65, 99);
        _cancel.Enabled = value;
        foreach (var control in new Control[] { _bays, _from, _to, _interval, _view, _latestPeriod, _export, _exportAll }) control.Enabled = !value;
        _connectionMenu.Enabled = _testMenu.Enabled = !value;
        if (!value && SelectedBay == ReportService.OverviewName) _export.Enabled = _interval.Enabled = false;
    }
    private bool ConfigureConnection()
    {
        using var dialog = new ConnectionForm(_service.Settings, AppSettings.LoadPassword(_service.Settings));
        if (dialog.ShowDialog(this) != DialogResult.OK) return false;
        _service.Settings = dialog.Settings; _service.ConnectionString = dialog.Settings.ConnectionString(dialog.Password);
        return true;
    }
    private async Task TestConnectionAsync()
    {
        try { await _service.TestConnectionAsync(); _status.Text = "Kết nối thành công — chỉ đọc"; }
        catch (Exception error) { ShowError(error); }
    }
    private void ShowError(Exception error)
    {
        AppSettings.Log(error, _service.ConnectionString); _status.ForeColor = Color.Firebrick; _status.Text = error.Message.Split('\n')[0];
        if (!_smoke) MessageBox.Show(this, error.Message, "ATDigital Report", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
    private async Task SelectLatestPeriodAsync()
    {
        if (_busy) return;
        _operation?.Dispose(); _operation = new CancellationTokenSource();
        SetBusy(true, "Đang tìm kỳ có dữ liệu…");
        try
        {
            var range = await _service.GetDataRangeAsync(SelectedBay == ReportService.OverviewName ? null : SelectedBay, _operation.Token);
            if (range is null) { SetBusy(false, "DB chưa có số đo cho ngăn lộ đã chọn"); return; }
            _from.Value = new DateTime(range.Value.Last.Year, range.Value.Last.Month, 1);
            _to.Value = range.Value.Last.Date.AddDays(1);
            SetBusy(false, "Đã chọn tháng có số liệu gần nhất");
        }
        catch (OperationCanceledException) { SetBusy(false, "Đã huỷ"); return; }
        catch (Exception error) { SetBusy(false, "Không tìm được kỳ có dữ liệu"); ShowError(error); return; }
        await ViewAsync();
    }
    private async Task ViewAsync(bool propagate = false)
    {
        if (_busy) return;
        _operation?.Dispose(); _operation = new CancellationTokenSource();
        var token = _operation.Token;
        _emptyNotice.Visible = false;
        SetBusy(true, $"Đang tải ngăn lộ {SelectedBay}…");
        try
        {
            ReportService.Validate(SelectedBay == ReportService.OverviewName ? "132" : SelectedBay, SelectedFrom, SelectedTo, SelectedInterval);
            await _service.TestConnectionAsync(token);
            var bay = SelectedBay; var from = SelectedFrom; var to = SelectedTo; var interval = SelectedInterval;
            var report = await Task.Run(() => bay == ReportService.OverviewName ? _service.LoadOverview(from, to, true) : _service.Load(bay, from, to, interval, true), token);
            token.ThrowIfCancellationRequested(); _activeReport = report;
            _viewer?.Close(); _viewer?.Dispose();
            _viewer = new ReportViewerForm(false, false) { TopLevel = false, Dock = DockStyle.Fill, FormBorderStyle = FormBorderStyle.None };
            FindBrowser(_viewer).NavigationStarting += (_, e) =>
            {
                if (!e.Uri.StartsWith("vpl://bay/", StringComparison.OrdinalIgnoreCase)) return;
                e.Cancel = true;
                var selected = new Uri(e.Uri).AbsolutePath.Trim('/');
                if (ReportService.Bays.Contains(selected)) BeginInvoke(() => _bays.SelectedItem = selected);
            };
            _content.Controls.Clear(); _content.Controls.Add(_viewer);
            _viewer.ViewReport(report, false, null, null, report.FilePath);
            using var cancelRegistration = token.Register(() => ReportService.Cancel(report));
            var deadline = DateTime.UtcNow.AddMinutes(2);
            while (report.Status != ReportStatus.Executed)
            {
                token.ThrowIfCancellationRequested();
                if (DateTime.UtcNow > deadline) throw new TimeoutException("Báo cáo chưa phản hồi sau 2 phút. Kiểm tra WebView2 và kết nối DB.");
                _status.Text = $"Ngăn lộ {bay} · {report.ExecutionProgression}% · {report.ExecutionProgressionMessage}";
                await Task.Delay(150, token);
            }
            if (report.HasErrors) throw new InvalidOperationException(report.ExecutionErrors);
            if (bay == ReportService.OverviewName) { SetBusy(false, $"Tổng quan VPL · {from:dd/MM/yyyy HH:mm} → {to:dd/MM/yyyy HH:mm} · 6 ngăn lộ"); return; }
            var rows = ReportService.Table(report);
            var hasMeasurements = rows.Rows.Cast<System.Data.DataRow>().Any(r => !r.IsNull("real_ts"));
            if (!hasMeasurements)
            {
                var range = await _service.GetDataRangeAsync(bay, token);
                _emptyNotice.Text = $"Ngăn lộ {bay}: không có số đo từ {from:dd/MM/yyyy HH:mm} đến trước {to:dd/MM/yyyy HH:mm}.\n" + (range is null
                    ? "DB chưa có số đo cho ngăn lộ này."
                    : $"DB có dữ liệu từ {range.Value.First:dd/MM/yyyy HH:mm} đến {range.Value.Last:dd/MM/yyyy HH:mm}. Bấm “Kỳ có dữ liệu” để xem tháng gần nhất.");
                _emptyNotice.Visible = true;
            }
            SetBusy(false, hasMeasurements ? $"Ngăn lộ {bay} · {rows.Rows.Count:N0} mốc 30 phút · {_from.Value:dd/MM/yyyy HH:mm} → {_to.Value:dd/MM/yyyy HH:mm}" : $"Ngăn lộ {bay} · Không có số đo trong khoảng đã chọn ({rows.Rows.Count:N0} mốc trống)");
        }
        catch (OperationCanceledException) { ReportService.Cancel(_activeReport); SetBusy(false, "Đã huỷ"); if (propagate) throw; }
        catch (Exception error) { SetBusy(false, "Lỗi báo cáo"); ShowError(error); if (propagate) throw; }
        finally { if (!IsDisposed && _busy) SetBusy(false, "Sẵn sàng"); }
    }
    private async Task ExportAsync(bool all)
    {
        if (_busy) return;
        _operation?.Dispose(); _operation = new CancellationTokenSource();
        try
        {
            ReportService.Validate(SelectedBay == ReportService.OverviewName ? "132" : SelectedBay, SelectedFrom, SelectedTo, 30, true);
            if (ExportRequested is null) throw new InvalidOperationException("Chưa có bộ xuất mẫu Excel. Kiểm tra thành phần VPL_Template.xlsx.");
            SetBusy(true, "Đang xuất Excel…");
            await ExportRequested(all ? "all" : SelectedBay, SelectedFrom, SelectedTo, _operation.Token);
            SetBusy(false, "Đã xuất Excel");
        }
        catch (OperationCanceledException) { SetBusy(false, "Đã huỷ xuất Excel"); }
        catch (Exception error) { SetBusy(false, "Xuất Excel thất bại"); ShowError(error); }
    }
    private async Task SmokeAsync()
    {
        Directory.CreateDirectory(_evidenceDirectory);
        var logPath = Path.Combine(_evidenceDirectory, "ui-smoke.log");
        try
        {
            _from.Value = new DateTime(2026, 8, 1); _to.Value = new DateTime(2026, 8, 12);
            foreach (var bay in ReportService.Bays)
            {
                _suppressSelection = true; _bays.SelectedItem = bay; _suppressSelection = false;
                await ViewAsync(true);
                var browser = FindBrowser(_viewer!);
                var deadline = DateTime.UtcNow.AddSeconds(30);
                string state = "";
                while (DateTime.UtcNow < deadline)
                {
                    var raw = await browser.CoreWebView2.ExecuteScriptAsync("JSON.stringify({charts:document.querySelectorAll('[_echarts_instance_]').length,rows:document.querySelectorAll('table[id^=dt_] tbody tr').length,table:document.body.innerText.includes('RealTS')})");
                    state = System.Text.Json.JsonSerializer.Deserialize<string>(raw) ?? "{}";
                    using var parsed = System.Text.Json.JsonDocument.Parse(state);
                    if (parsed.RootElement.TryGetProperty("charts", out var count) && count.GetInt32() == (bay == "132" ? 5 : 4) && parsed.RootElement.GetProperty("rows").GetInt32() == 528) break;
                    await Task.Delay(200);
                }
                File.AppendAllText(logPath, $"Bay {bay}: {state}\n");
                using var result = System.Text.Json.JsonDocument.Parse(state);
                if (result.RootElement.GetProperty("charts").GetInt32() != (bay == "132" ? 5 : 4) || result.RootElement.GetProperty("rows").GetInt32() != 528) throw new InvalidOperationException("Dashboard chưa render đủ biểu đồ hoặc bảng.");
                if (bay == "132")
                {
                    await using var stream = File.Create(Path.Combine(_evidenceDirectory, "dashboard-132.png"));
                    await browser.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png, stream);
                }
            }
            _suppressSelection = true; _bays.SelectedItem = "132"; _suppressSelection = false;
            await ViewAsync(true);
            File.AppendAllText(logPath, "PASS: all six bay dashboards opened in embedded Seal viewer.\n");
        }
        catch (Exception error) { File.AppendAllText(logPath, "FAIL: " + error + "\n"); ShowError(error); Environment.ExitCode = 1; }
    }
    private static WebView2 FindBrowser(Control parent)
    {
        foreach (Control child in parent.Controls) { if (child is WebView2 browser) return browser; try { return FindBrowser(child); } catch (InvalidOperationException) { } }
        throw new InvalidOperationException("WebView2 chưa được tạo.");
    }
}
