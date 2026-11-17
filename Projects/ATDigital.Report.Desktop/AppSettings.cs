using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;

namespace ATDigital.Desktop;

internal sealed record DatabaseSettings
{
    public string Host { get; init; } = "localhost";
    public int Port { get; init; } = 5432;
    public string Database { get; init; } = "MEAS";
    public string Username { get; init; } = "vpl_reader";

    public string ConnectionString(string? password = null)
    {
        if (string.IsNullOrWhiteSpace(Host) || string.IsNullOrWhiteSpace(Database) || string.IsNullOrWhiteSpace(Username) || Port is < 1 or > 65535)
            throw new ArgumentException("Nhập đầy đủ máy chủ, cổng, tên DB và tài khoản.");
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = Host.Trim(), Port = Port, Database = Database.Trim(), Username = Username.Trim(),
            ApplicationName = "ATDigital Report", Timeout = 8, CommandTimeout = 60,
            Options = "-c default_transaction_read_only=on", IncludeErrorDetail = false
        };
        if (password is not null) builder.Password = password;
        return builder.ConnectionString;
    }
    [System.Text.Json.Serialization.JsonIgnore]
    public string Identity => $"{Host.Trim().ToLowerInvariant()}:{Port}/{Database}/{Username}";
}

internal sealed class WindowSettings
{
    public string Bay { get; set; } = "132";
    public DateTime From { get; set; } = new(VplTime.Now.Year, VplTime.Now.Month, 1);
    public DateTime To { get; set; } = VplTime.Now;
    public int Interval { get; set; } = 30;
    public int Width { get; set; } = 1440;
    public int Height { get; set; } = 940;
    public bool Maximized { get; set; }
}

internal static class AppSettings
{
    public static string DataDirectory { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ATDigital Report");
    private static string LegacyDataDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VPL Report");
    public static string ConfigPath => Path.Combine(DataDirectory, "atdigital-report.json");
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    public static void Initialize()
    {
        foreach (var dir in new[] { "", "temp", "logs", "cache", "exports" }) Directory.CreateDirectory(Path.Combine(DataDirectory, dir));
        // DPAPI uses the DB identity as entropy, so the saved secret survives the product rename.
        if (!File.Exists(ConfigPath) && File.Exists(Path.Combine(LegacyDataDirectory, "vpl.json")))
        {
            foreach (var pair in new[] { ("vpl.json", "atdigital-report.json"), ("db.secret", "db.secret"), ("window.json", "window.json") })
            {
                var source = Path.Combine(LegacyDataDirectory, pair.Item1);
                var target = Path.Combine(DataDirectory, pair.Item2);
                if (File.Exists(source) && !File.Exists(target)) File.Copy(source, target);
            }
        }
    }
    public static DatabaseSettings LoadDatabase() => Read<DatabaseSettings>(File.Exists(ConfigPath) ? ConfigPath : Path.Combine(AppContext.BaseDirectory, "atdigital-report.json")) ?? new();
    public static WindowSettings LoadWindow() => Read<WindowSettings>(Path.Combine(DataDirectory, "window.json")) ?? new();
    public static void SaveDatabase(DatabaseSettings value) => Save(ConfigPath, value);
    public static void UseSampleDatabase()
    {
        var path = Path.Combine(DataDirectory, "dev", "pgpass.conf");
        if (!File.Exists(path)) path = Path.Combine(LegacyDataDirectory, "dev", "pgpass.conf");
        if (!File.Exists(path)) throw new FileNotFoundException("Chạy build/initialize-atdigital-db.ps1 trước.");
        var values = File.ReadLines(path).Select(line => line.Split(':')).Single(v => v.Length == 5 && v[0] == "localhost" && v[2] == "MEAS" && v[3] == "vpl_reader");
        var settings = new DatabaseSettings { Host = values[0], Port = int.Parse(values[1]), Database = values[2], Username = values[3] };
        if (File.Exists(ConfigPath) && LoadDatabase().Identity != settings.Identity) throw new InvalidOperationException("Đã có kết nối khác; dùng Đổi kết nối để chọn DB mẫu, tránh ghi đè cấu hình đang dùng.");
        SavePassword(settings, values[4]); SaveDatabase(settings);
    }
    public static void SaveWindow(WindowSettings value) => Save(Path.Combine(DataDirectory, "window.json"), value);
    private static T? Read<T>(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOptions) : default; }
        catch (Exception e) { Log(e); return default; }
    }
    private static void Save<T>(string path, T value)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, JsonOptions));
        File.Move(temp, path, true);
    }
    public static void SavePassword(DatabaseSettings settings, string password)
    {
        var encrypted = ProtectedData.Protect(Encoding.UTF8.GetBytes(password), Encoding.UTF8.GetBytes(settings.Identity), DataProtectionScope.CurrentUser);
        File.WriteAllBytes(Path.Combine(DataDirectory, "db.secret"), encrypted);
    }
    public static string? LoadPassword(DatabaseSettings settings)
    {
        try
        {
            var path = Path.Combine(DataDirectory, "db.secret");
            return File.Exists(path) ? Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), Encoding.UTF8.GetBytes(settings.Identity), DataProtectionScope.CurrentUser)) : null;
        }
        catch (CryptographicException) { return null; }
    }
    public static void Log(Exception exception, string? connectionString = null)
    {
        var message = exception.ToString();
        if (connectionString is not null)
        {
            var secret = new NpgsqlConnectionStringBuilder(connectionString).Password;
            if (!string.IsNullOrEmpty(secret)) message = message.Replace(secret, "[redacted]", StringComparison.Ordinal);
        }
        File.AppendAllText(Path.Combine(DataDirectory, "logs", VplTime.Now.ToString("yyyyMMdd") + ".log"), $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
    }
}

internal static class VplTime
{
    public static DateTime Now => DateTime.SpecifyKind(DateTime.UtcNow.AddHours(7), DateTimeKind.Unspecified);
    public static long ToUtcTicks(DateTime local) => DateTime.SpecifyKind(local, DateTimeKind.Unspecified).AddHours(-7).Ticks;
    public static DateTime Local(DateTime date) => DateTime.SpecifyKind(date, DateTimeKind.Unspecified);
}
