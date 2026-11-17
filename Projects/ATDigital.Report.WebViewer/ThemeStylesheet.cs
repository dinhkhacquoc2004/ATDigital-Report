using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ATDigital.WebViewer;

internal sealed record ThemeOptions(
    string? HeaderColor = null, string? ButtonColor = null, int FontSize = 16, string? LogoFile = null);

internal sealed class ThemeStylesheet(string dataDirectory)
{
    private const string EndMarker = "/* ATDigital: end */";
    private const int MaxLogoBytes = 1024 * 1024;
    private static readonly Regex ManagedSection = new(
        @"^/\* ATDigital: (?<options>[^\r\n]*) \*/\r?\n.*?^/\* ATDigital: end \*/\r?\n?",
        RegexOptions.Multiline | RegexOptions.Singleline);

    public string FilePath { get; } = Path.Combine(dataDirectory, "theme.css");
    private string LogoDirectory { get; } = Path.Combine(dataDirectory, "Logos");

    public string Read()
    {
        try
        {
            return File.ReadAllText(FilePath);
        }
        catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return "";
        }
    }

    public ThemeOptions ReadOptions()
    {
        var match = ManagedSection.Match(Read());
        if (match.Success)
        {
            try
            {
                var options = JsonSerializer.Deserialize<ThemeOptions>(match.Groups["options"].Value);
                if (options is not null)
                {
                    return options with
                    {
                        HeaderColor = IsColor(options.HeaderColor) ? options.HeaderColor : null,
                        ButtonColor = IsColor(options.ButtonColor) ? options.ButtonColor : null,
                        FontSize = Math.Clamp(options.FontSize, 12, 28),
                        LogoFile = IsLogoFile(options.LogoFile) ? options.LogoFile : null
                    };
                }
            }
            catch (JsonException)
            {
                // The file is editable. Treat unreadable settings as defaults.
            }
        }
        return new ThemeOptions();
    }

    public static bool IsColor(string? value) =>
        value is not null && Regex.IsMatch(value, @"\A#[0-9a-fA-F]{6}\z");

    private static bool IsLogoFile(string? value) =>
        value is not null && Regex.IsMatch(value, @"\A[0-9A-F]{64}\.(png|jpg)\z");

    public void Save(ThemeOptions options, string? newLogoPath)
    {
        if (newLogoPath is not null) options = options with { LogoFile = ImportLogo(newLogoPath) };

        var css = new StringBuilder().AppendLine($"/* ATDigital: {JsonSerializer.Serialize(options)} */");
        if (options.HeaderColor is { } header)
        {
            css.AppendLine($"#bar_top {{ background-color: {header} !important; }}");
            css.AppendLine($"#bar_top :is(.navbar-brand, .nav-link, .navbar-toggler) {{ color: {TextColor(header)} !important; }}");
        }
        if (options.ButtonColor is { } button)
        {
            css.AppendLine("html .btn.btn-primary, #login-modal #login-modal-submit {");
            css.AppendLine($"    background-color: {button} !important;");
            css.AppendLine($"    border-color: {button} !important;");
            css.AppendLine($"    color: {TextColor(button)} !important;");
            css.AppendLine("}");
        }
        if (options.FontSize != 16)
        {
            css.AppendLine($"html {{ font-size: {options.FontSize}px !important; }}");
        }
        if (options.LogoFile is { } logo)
        {
            var (bytes, format) = ReadLogo(Path.Combine(LogoDirectory, logo));
            css.AppendLine("img.atdigital-logo, #bar_top .navbar-brand > img {");
            css.AppendLine($"    content: url(\"data:image/{format};base64,{Convert.ToBase64String(bytes)}\") !important;");
            css.AppendLine("    object-fit: contain;");
            css.AppendLine("}");
        }
        css.AppendLine(EndMarker);
        css.Append(ManagedSection.Replace(Read(), "", 1));
        WriteAtomically(FilePath, Encoding.UTF8.GetBytes(css.ToString()));
    }

    public void Reset() => File.Delete(FilePath);

    public void EnsureFileExists()
    {
        if (File.Exists(FilePath)) return;
        Directory.CreateDirectory(dataDirectory);
        using var stream = new FileStream(FilePath, FileMode.Append);
        if (stream.Length == 0)
        {
            stream.Write(Encoding.UTF8.GetBytes("/* Viết CSS của bạn tại đây, bên dưới khối ATDigital nếu có. */\r\n"));
        }
    }

    private string ImportLogo(string path)
    {
        var (bytes, format) = ReadLogo(path);
        string extension = format == "png" ? ".png" : ".jpg";
        string fileName = Convert.ToHexString(SHA256.HashData(bytes)) + extension;
        WriteAtomically(Path.Combine(LogoDirectory, fileName), bytes);
        return fileName;
    }

    private static (byte[] Bytes, string Format) ReadLogo(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > MaxLogoBytes)
        {
            throw new InvalidDataException("Logo phải nhỏ hơn hoặc bằng 1 MB.");
        }
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        try
        {
            using var buffer = new MemoryStream(bytes);
            using var image = Image.FromStream(buffer, useEmbeddedColorManagement: false, validateImageData: true);
            if (image.RawFormat.Guid == ImageFormat.Png.Guid) return (bytes, "png");
            if (image.RawFormat.Guid == ImageFormat.Jpeg.Guid) return (bytes, "jpeg");
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException("Logo cần là ảnh PNG hoặc JPEG hợp lệ.", ex);
        }
        throw new InvalidDataException("Logo cần là ảnh PNG hoặc JPEG.");
    }

    private static void WriteAtomically(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static string TextColor(string hex)
    {
        static double Linear(byte channel)
        {
            double value = channel / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        var color = ColorTranslator.FromHtml(hex);
        double luminance = 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
        return luminance > 0.179 ? "#000" : "#fff";
    }
}
