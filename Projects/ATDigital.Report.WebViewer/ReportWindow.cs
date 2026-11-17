using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace ATDigital.WebViewer;

internal sealed class ReportWindow : Form
{
    private readonly WebView2 _browser = new() { Dock = DockStyle.Fill };
    private readonly Uri _address;
    private static readonly ThemeStylesheet Theme = new(Program.UserDataDirectory);
    private readonly ToolStripMenuItem _appearance = new("Giao diện…") { Enabled = false, ToolTipText = "F9" };
    private readonly List<ReportWindow> _windows;
    private readonly ReportWindow _root;
    private string? _themeScriptId;
    private bool _editingTheme;

    public ReportWindow(Uri address, ReportWindow? root = null)
    {
        _address = address;
        _root = root ?? this;
        _windows = root?._windows ?? [];
        Text = Program.ProductName;
        Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? Icon;
        WindowState = FormWindowState.Maximized;
        Controls.Add(_browser);

        var menu = new MenuStrip { ShowItemToolTips = true };
        menu.Items.Add(_appearance);
        MainMenuStrip = menu;
        Controls.Add(menu);
        _appearance.Click += (_, _) => OpenTheme();
        _browser.KeyDown += (_, e) =>
        {
            if (e.KeyData != Keys.F9) return;
            e.Handled = true;
            BeginInvoke((Action)OpenTheme);
        };

        if (root is null) Shown += OpenReport;
        FormClosed += (_, _) => _windows.Remove(this);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData != Keys.F9) return base.ProcessCmdKey(ref msg, keyData);
        BeginInvoke((Action)OpenTheme);
        return true;
    }

    private async void OpenReport(object? sender, EventArgs e)
    {
        try
        {
            string profile = Path.Combine(Program.UserDataDirectory, "WebView2");
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: profile);
            if (IsDisposed) return;

            await InitializeBrowserAsync(environment);
            if (!IsDisposed) _browser.Source = _address;
        }
        catch (WebView2RuntimeNotFoundException)
        {
            ShowError("Cài Microsoft Edge WebView2 Runtime rồi mở lại ATDigital Report.");
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    private async Task InitializeBrowserAsync(CoreWebView2Environment environment)
    {
        await _browser.EnsureCoreWebView2Async(environment);
        if (IsDisposed) return;

        var browser = _browser.CoreWebView2;
        browser.NewWindowRequested += OpenReportPopup;
        if (_root != this) browser.WindowCloseRequested += (_, _) => Close();
        try
        {
            await RegisterThemeAsync(Theme.Read());
        }
        catch (Exception ex)
        {
            ShowError($"Không thể nạp giao diện cá nhân.\n\n{ex.Message}");
        }
        if (IsDisposed) return;

        _windows.Add(this);
        _appearance.Enabled = true;
    }

    private async void OpenReportPopup(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        // Let WebView2 handle external links. Keep report popups on the same profile and theme,
        // including report actions submitted by forms to a new window.
        if (e.Uri != "about:blank" &&
            (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var target) ||
             Uri.Compare(target, _address, UriComponents.SchemeAndServer, UriFormat.SafeUnescaped,
                 StringComparison.OrdinalIgnoreCase) != 0))
        {
            return;
        }

        var deferral = e.GetDeferral();
        e.Handled = true;
        var popup = new ReportWindow(_address, _root);
        try
        {
            await popup.InitializeBrowserAsync(_browser.CoreWebView2.Environment);
            if (IsDisposed)
            {
                popup.Dispose();
                return;
            }
            e.NewWindow = popup._browser.CoreWebView2;
            popup.Show(this);
        }
        catch (Exception ex)
        {
            popup.Dispose();
            ShowError(ex.Message);
        }
        finally
        {
            deferral.Complete();
        }
    }

    private async void OpenTheme()
    {
        if (IsDisposed || !_appearance.Enabled || _root._editingTheme) return;
        _root._editingTheme = true;
        try
        {
            using var dialog = new ThemeDialog(Theme);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            string css = Theme.Read();
            foreach (var window in _windows.ToArray())
            {
                if (window.IsDisposed) continue;
                await window.RegisterThemeAsync(css);
                if (window != this && !window.IsDisposed)
                {
                    // Apply to open report windows without resubmitting their original POST.
                    await window._browser.CoreWebView2.ExecuteScriptAsync(CreateThemeScript(css));
                }
            }
            if (!IsDisposed) _browser.Reload();
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
        finally
        {
            _root._editingTheme = false;
        }
    }

    private async Task RegisterThemeAsync(string css)
    {
        var browser = _browser.CoreWebView2;
        if (_themeScriptId is not null)
        {
            browser.RemoveScriptToExecuteOnDocumentCreated(_themeScriptId);
            _themeScriptId = null;
        }
        if (!string.IsNullOrWhiteSpace(css))
        {
            _themeScriptId = await browser.AddScriptToExecuteOnDocumentCreatedAsync(CreateThemeScript(css));
        }
    }

    private string CreateThemeScript(string css) => $$"""
        (() => {
            if (location.origin !== new URL({{JsonSerializer.Serialize(_address.AbsoluteUri)}}).origin) return;
            const apply = () => {
                const id = "atdigital-user-theme";
                document.getElementById(id)?.remove();
                const css = {{JsonSerializer.Serialize(css)}};
                if (!css.trim()) return;
                const style = document.createElement("style");
                style.id = id;
                style.textContent = css;
                document.head?.append(style);
            };
            if (document.readyState === "loading") {
                document.addEventListener("DOMContentLoaded", apply, { once: true });
            } else {
                apply();
            }
        })();
        """;

    private void ShowError(string message)
    {
        if (!IsDisposed)
        {
            MessageBox.Show(this, message, Program.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
