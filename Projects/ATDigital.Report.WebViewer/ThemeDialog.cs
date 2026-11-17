using System.Diagnostics;

namespace ATDigital.WebViewer;

internal sealed class ThemeDialog : Form
{
    private readonly ThemeStylesheet _theme;
    private readonly TextBox _headerColor = ColorField("Màu thanh đầu trang");
    private readonly TextBox _buttonColor = ColorField("Màu nút chính");
    private readonly NumericUpDown _fontSize = new()
    {
        Minimum = 12, Maximum = 28, Width = 80, AccessibleName = "Cỡ chữ"
    };
    private readonly Label _logoStatus = new() { AutoSize = true, Anchor = AnchorStyles.Left };
    private string? _logoFile;
    private string? _newLogoPath;

    public ThemeDialog(ThemeStylesheet theme)
    {
        _theme = theme;
        var options = theme.ReadOptions();
        _headerColor.Text = options.HeaderColor ?? "";
        _buttonColor.Text = options.ButtonColor ?? "";
        _fontSize.Value = options.FontSize;
        _logoFile = options.LogoFile;
        UpdateLogoStatus();

        Text = "Giao diện ATDigital";
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Font;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ShowInTaskbar = false;
        MinimizeBox = MaximizeBox = false;
        Padding = new Padding(16);

        var fields = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 2 };
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        AddField(fields, 0, "Màu thanh đầu trang", Row(_headerColor, Button("Chọn màu…", () => PickColor(_headerColor, "#0c376b"))));
        AddField(fields, 1, "Màu nút chính", Row(_buttonColor, Button("Chọn màu…", () => PickColor(_buttonColor, "#337ab7"))));
        AddField(fields, 2, "Cỡ chữ (px)", _fontSize);
        AddField(fields, 3, "Logo", Row(Button("Chọn ảnh…", ChooseLogo), Button("Dùng logo mặc định", ClearLogo)));
        fields.Controls.Add(_logoStatus, 1, 4);

        var cssActions = Row(Button("Mở file CSS", OpenCss), Button("Tải lại CSS", () => DialogResult = DialogResult.OK));
        fields.Controls.Add(cssActions, 0, 5);
        fields.SetColumnSpan(cssActions, 2);

        var save = Button("Lưu", Save);
        var cancel = new Button { Text = "Hủy", AutoSize = true, DialogResult = DialogResult.Cancel };
        var actions = Row(save, cancel, Button("Khôi phục mặc định", Reset));
        fields.Controls.Add(actions, 0, 6);
        fields.SetColumnSpan(actions, 2);
        Controls.Add(fields);
        AcceptButton = save;
        CancelButton = cancel;
    }

    private static TextBox ColorField(string name) => new()
    {
        AccessibleName = name, PlaceholderText = "Mặc định", MaxLength = 7, Width = 100,
        Anchor = AnchorStyles.Left
    };

    private static Button Button(string text, Action onClick)
    {
        var button = new Button { Text = text, AutoSize = true };
        button.Click += (_, _) => onClick();
        return button;
    }

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var panel = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Anchor = AnchorStyles.Left };
        panel.Controls.AddRange(controls);
        return panel;
    }

    private static void AddField(TableLayoutPanel fields, int row, string label, Control field)
    {
        fields.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
        fields.Controls.Add(field, 1, row);
    }

    private void PickColor(TextBox field, string fallback)
    {
        using var picker = new ColorDialog
        {
            FullOpen = true,
            Color = ColorTranslator.FromHtml(ThemeStylesheet.IsColor(field.Text) ? field.Text : fallback)
        };
        if (picker.ShowDialog(this) == DialogResult.OK)
        {
            field.Text = $"#{picker.Color.R:X2}{picker.Color.G:X2}{picker.Color.B:X2}";
        }
    }

    private void ChooseLogo()
    {
        using var picker = new OpenFileDialog
        {
            Title = "Chọn logo",
            Filter = "Ảnh PNG và JPEG (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg"
        };
        if (picker.ShowDialog(this) == DialogResult.OK)
        {
            _newLogoPath = picker.FileName;
            UpdateLogoStatus();
        }
    }

    private void ClearLogo()
    {
        _logoFile = _newLogoPath = null;
        UpdateLogoStatus();
    }

    private void UpdateLogoStatus()
    {
        _logoStatus.Text = _newLogoPath is not null || _logoFile is not null ? "Đã chọn logo riêng" : "Logo mặc định";
    }

    private void Save() => Run(() =>
    {
        _theme.Save(new ThemeOptions(ReadColor(_headerColor), ReadColor(_buttonColor), (int)_fontSize.Value, _logoFile),
            _newLogoPath);
        DialogResult = DialogResult.OK;
    });

    private static string? ReadColor(TextBox field)
    {
        string value = field.Text.Trim();
        if (value.Length == 0) return null;
        if (ThemeStylesheet.IsColor(value)) return value;
        field.Focus();
        throw new InvalidDataException($"{field.AccessibleName} cần có dạng #RRGGBB.");
    }

    private void Reset() => Run(() =>
    {
        _theme.Reset();
        DialogResult = DialogResult.OK;
    });

    private void OpenCss() => Run(() =>
    {
        _theme.EnsureFileExists();
        var start = new ProcessStartInfo("notepad.exe") { UseShellExecute = true };
        start.ArgumentList.Add(_theme.FilePath);
        using var process = Process.Start(start);
    });

    private void Run(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
