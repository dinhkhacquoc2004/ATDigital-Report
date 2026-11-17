using System.Data;
using System.Globalization;
using Npgsql;
using Seal.Helpers;
using Seal.Model;

namespace ATDigital.Desktop;

internal sealed class ReportService
{
    public const string OverviewName = "Tổng quan";
    public static readonly string[] Bays = ["132", "402", "432", "472", "474", "TUC42"];
    public static readonly int[] Intervals = [1, 2, 5, 10, 15, 20, 30, 60, 120, 180, 360, 720];
    public string RepositoryPath { get; }
    public DatabaseSettings Settings { get; set; }
    public string ConnectionString { get; set; }
    private readonly Repository _repository;

    public ReportService(DatabaseSettings settings, string? password)
    {
        Settings = settings;
        ConnectionString = settings.ConnectionString(password);
        RepositoryPath = FindRepository();
        Repository.RepositoryConfigurationPath = RepositoryPath;
        // No dynamic assemblies are needed by this self-contained VPL repository.
        Repository.DynamicAssembliesLoaded = true;
        _repository = Repository.Create(RepositoryPath);
        _repository.Configuration.EnableRazorCache = false;
        _repository.Configuration.LogDays = 0;
        FileHelper.AlternateTemporaryDirectory = Path.Combine(AppSettings.DataDirectory, "temp");
        RazorHelper.RazorCacheDirectory = Path.Combine(AppSettings.DataDirectory, "cache");
    }
    public static string FindRepository()
    {
        var adjacent = Path.Combine(AppContext.BaseDirectory, "Repository");
        if (Directory.Exists(Path.Combine(adjacent, "Reports", "VPL"))) return adjacent;
#if DEBUG
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "Repository");
            if (File.Exists(Path.Combine(candidate, "Reports", "VPL", "Ngan lo.srex"))) return candidate;
        }
#endif
        throw new DirectoryNotFoundException("Không tìm thấy thư mục Repository bên cạnh ATDigital Report.exe.");
    }
    public async Task TestConnectionAsync(CancellationToken token = default)
    {
        try
        {
            await using var connection = new NpgsqlConnection(ConnectionString);
            await connection.OpenAsync(token);
            await using var command = new NpgsqlCommand("SELECT count(*) FROM information_schema.tables WHERE table_schema='public' AND table_name IN ('Meas_132','Meas_402','Meas_432','Meas_472','Meas_474','Meas_TUC42','Annotations')", connection);
            if (Convert.ToInt32(await command.ExecuteScalarAsync(token)) != 7) throw new InvalidOperationException("DB thiếu bảng hoặc tài khoản chưa được SELECT đủ 7 bảng VPL.");
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception error) { throw new InvalidOperationException($"Không kết nối được DB MEAS tại {Settings.Host}:{Settings.Port}\n{error.Message}", error); }
    }
    public static void Validate(string bay, DateTime from, DateTime to, int interval, bool export = false)
    {
        if (!Bays.Contains(bay)) throw new ArgumentException("Ngăn lộ không hợp lệ.");
        if (to <= from) throw new ArgumentException("Thời điểm Đến phải sau Từ. Đến không bao gồm trong khoảng báo cáo.");
        if (!Intervals.Contains(interval)) throw new ArgumentException("Tần suất không hợp lệ.");
        if (export && to - from > TimeSpan.FromDays(31)) throw new ArgumentException("Chỉ xuất Excel tối đa 31 ngày mỗi lần.");
    }
    public async Task<(DateTime First, DateTime Last)?> GetDataRangeAsync(string? bay, CancellationToken token = default)
    {
        if (bay is not null && !Bays.Contains(bay)) throw new ArgumentException("Ngăn lộ không hợp lệ.");
        // Indexed first/last lookups only; exclude the same all-NULL rows as the reports.
        var bounds = (bay is null ? Bays : [bay]).SelectMany(current =>
        {
            var prefix = $"Substation_Level_{(current == "132" ? "110kV" : "22kV")}_Bay{current}";
            var columns = new[] { "Ua", "Ub", "Uc", "Uab", "Ubc", "Uca", "Ia", "Ib", "Ic", "In", "F", "P", "Q", "PF" }
                .Select(suffix => $"\"{prefix}_Meas_{suffix}\"").ToList();
            if (current == "132") columns.AddRange([$"\"{prefix}_Meas_S\"", $"\"{prefix}_F90T_Meas_Oil_Temperature\"", $"\"{prefix}_F90T_Meas_Winding_1_Temperature\""]);
            return new[] { "ASC", "DESC" }.Select(order => $"(SELECT \"UTCTimestamp_Ticks\" FROM public.\"Meas_{current}\" WHERE num_nonnulls({string.Join(",", columns)}) > 0 ORDER BY \"UTCTimestamp_Ticks\" {order} LIMIT 1)");
        });
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync(token);
        await using var command = new NpgsqlCommand($"SELECT min(\"UTCTimestamp_Ticks\"), max(\"UTCTimestamp_Ticks\") FROM ({string.Join(" UNION ALL ", bounds)}) available", connection);
        await using var reader = await command.ExecuteReaderAsync(token);
        await reader.ReadAsync(token);
        if (reader.IsDBNull(0)) return null;
        return (VplTime.Local(new DateTime(reader.GetInt64(0), DateTimeKind.Utc).AddHours(7)), VplTime.Local(new DateTime(reader.GetInt64(1), DateTimeKind.Utc).AddHours(7)));
    }
    public Report Load(string bay, DateTime from, DateTime to, int interval, bool embedded = false)
    {
        Validate(bay, from, to, interval);
        return LoadCore("Ngan lo.srex", bay, from, to, interval, embedded);
    }
    public Report LoadOverview(DateTime from, DateTime to, bool embedded = false)
    {
        Validate("132", from, to, 30);
        return LoadCore("00-Tong quan VPL.srex", "132", from, to, 30, embedded);
    }
    private Report LoadCore(string fileName, string bay, DateTime from, DateTime to, int interval, bool embedded)
    {
        var repository = _repository.CreateFast();
        repository.Sources.Single(s => s.Name == "VPL MEAS").Connection.PostgreSQLConnectionString = ConnectionString;
        var report = Report.LoadFromFile(Path.Combine(RepositoryPath, "Reports", "VPL", fileName), repository);
        foreach (var model in report.Models)
        foreach (var r in model.CommonRestrictions)
        {
            if (r.Name == "Bay") { r.EnumValues.Clear(); r.EnumValues.Add(bay); }
            if (r.Name is "From" or "To") { r.Date1Keyword = ""; r.Date1 = VplTime.Local(r.Name == "From" ? from : to); }
            if (r.Name == "Interval") { r.EnumValues.Clear(); r.EnumValues.Add(interval.ToString(CultureInfo.InvariantCulture)); r.Value1 = interval.ToString(CultureInfo.InvariantCulture); }
        }
        report.DisplayName = fileName.StartsWith("00-") ? "Tổng quan VPL" : $"Vận hành ngăn lộ VPL · {bay}";
        report.CurrentViewGUID = report.ViewGUID;
        report.SkipExternalViewer = true;
        report.AuditExecution = false;
        //Seal only adds template defaults during initialization; set host overrides afterwards.
        report.InitForExecution();
        if (embedded)
        {
            foreach (var r in report.Models.SelectMany(m => m.CommonRestrictions)) r.Prompt = PromptType.None;
            report.ExecutionView.SetParameter("restriction_button", false);
            report.ExecutionView.SetParameter("execute_button", false);
            report.ExecutionView.SetParameter(Parameter.EnableResultsMenuParameter, false);
            report.ExecutionView.SetParameter(Parameter.ForceExecutionParameter, true);
            report.ExecutionView.SetParameter("additional_css", "#restrictions_panel,.restrictions_panel{display:none!important;}body{background:#f4f7fb;} .container-fluid{padding-left:8px;padding-right:8px;}");
        }
        FileHelper.AlternateTemporaryDirectory = Path.Combine(AppSettings.DataDirectory, "temp");
        RazorHelper.RazorCacheDirectory = Path.Combine(AppSettings.DataDirectory, "cache");
        return report;
    }
    public async Task<Report> ExecuteAsync(string bay, DateTime from, DateTime to, int interval, CancellationToken token, Action<Report>? started = null)
    {
        await TestConnectionAsync(token);
        var report = await Task.Run(() => Load(bay, from, to, interval), token);
        started?.Invoke(report);
        using var registration = token.Register(() => Cancel(report));
        await Task.Run(async () =>
        {
            var execution = new ReportExecution { Report = report };
            report.ExecutionContext = ReportExecutionContext.TaskScheduler;
            token.ThrowIfCancellationRequested();
            execution.Execute();
            if (token.IsCancellationRequested) Cancel(report);
            while (report.IsExecuting) await Task.Delay(100);
        }, CancellationToken.None);
        token.ThrowIfCancellationRequested();
        if (report.HasErrors) throw new InvalidOperationException(report.ExecutionErrors);
        return report;
    }
    public static DataTable Table(Report report) => report.Models.Single(m => m.Name == "Bảng 30 phút").ResultTable;
    public static void Cancel(Report? report)
    {
        if (report is null) return;
        report.Cancel = true;
        //Seal's CancelExecution waits synchronously for up to 30 seconds. Its public
        //model cancellation API also sends PostgreSQL's cancel request immediately.
        _ = Task.Run(() =>
        {
            foreach (var model in report.Models)
                try { model.CancelCommand(); } catch (Exception e) { AppSettings.Log(e); }
        });
    }
}
