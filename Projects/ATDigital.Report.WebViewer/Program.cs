using System.Text.Json;

namespace ATDigital.WebViewer;

internal static class Program
{
    internal const string ProductName = "ATDigital Report";
    internal static string UserDataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ATDigital");

    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();

        Uri address;
        try
        {
            address = ReadReportAddress();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            MessageBox.Show($"Kiểm tra ReportUrl trong atdigital.json cạnh ATDigital.Report.WebViewer.exe.\n\n{ex.Message}",
                ProductName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        using var window = new ReportWindow(address);
        Application.Run(window);
    }

    private static Uri ReadReportAddress()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "atdigital.json");
        using var config = JsonDocument.Parse(File.ReadAllText(path));
        if (config.RootElement.ValueKind == JsonValueKind.Object &&
            config.RootElement.TryGetProperty("ReportUrl", out var value) &&
            value.ValueKind == JsonValueKind.String &&
            Uri.TryCreate(value.GetString(), UriKind.Absolute, out var address) &&
            address.Host.Length > 0 && address.UserInfo.Length == 0 &&
            (address.Scheme == Uri.UriSchemeHttps ||
             (address.Scheme == Uri.UriSchemeHttp && address.IsLoopback)))
        {
            return address;
        }

        throw new InvalidOperationException("ReportUrl cần dùng HTTPS hoặc HTTP qua địa chỉ loopback.");
    }
}
