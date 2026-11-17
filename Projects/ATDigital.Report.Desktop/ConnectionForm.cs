using Npgsql;

namespace ATDigital.Desktop;

internal sealed class ConnectionForm : Form
{
    private readonly TextBox _host = new(), _database = new(), _username = new(), _password = new() { UseSystemPasswordChar = true };
    private readonly NumericUpDown _port = new() { Minimum = 1, Maximum = 65535 };
    private readonly Label _status = new() { AutoSize = true, MaximumSize = new Size(440, 0) };
    private readonly Button _test = new() { Text = "Kiểm tra kết nối", AutoSize = true }, _save = new() { Text = "Lưu", AutoSize = true };
    public DatabaseSettings Settings => new() { Host = _host.Text, Port = (int)_port.Value, Database = _database.Text, Username = _username.Text };
    public string Password => _password.Text;

    public ConnectionForm(DatabaseSettings settings, string? password)
    {
        Text = "Đổi kết nối — ATDigital Report"; Width = 540; Height = 410; StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
        _host.Text = settings.Host; _port.Value = settings.Port; _database.Text = settings.Database; _username.Text = settings.Username; _password.Text = password ?? "";
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), ColumnCount = 2, AutoSize = true };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 125)); layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var labels = new[] { "Máy chủ", "Cổng", "Cơ sở dữ liệu", "Tài khoản", "Mật khẩu" };
        Control[] controls = [_host, _port, _database, _username, _password];
        for (var i = 0; i < controls.Length; i++) { layout.Controls.Add(new Label { Text = labels[i], AutoSize = true, Margin = new Padding(0, 7, 0, 7) }, 0, i); controls[i].Dock = DockStyle.Top; layout.Controls.Add(controls[i], 1, i); }
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.AddRange([_test, _save, new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, AutoSize = true }]);
        layout.Controls.Add(buttons, 0, 5); layout.SetColumnSpan(buttons, 2); layout.Controls.Add(_status, 0, 6); layout.SetColumnSpan(_status, 2);
        layout.Controls.Add(new Label { Text = "Mật khẩu được mã hoá theo tài khoản Windows hiện tại. Kết nối chỉ đọc.", AutoSize = true, MaximumSize = new Size(440, 0) }, 0, 7);
        layout.SetColumnSpan(layout.GetControlFromPosition(0, 7)!, 2); Controls.Add(layout);
        _test.Click += async (_, _) => await TestAsync(false);
        _save.Click += async (_, _) => await TestAsync(true);
        AcceptButton = _save;
    }
    private async Task TestAsync(bool save)
    {
        _test.Enabled = _save.Enabled = false;
        try
        {
            var settings = Settings;
            await using var connection = new NpgsqlConnection(settings.ConnectionString(Password));
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand("SELECT 1 FROM public.\"Meas_132\" LIMIT 1", connection);
            await command.ExecuteScalarAsync();
            _status.ForeColor = Color.DarkGreen; _status.Text = "Kết nối thành công (chỉ đọc).";
            if (save)
            {
                AppSettings.SavePassword(settings, Password); AppSettings.SaveDatabase(settings);
                DialogResult = DialogResult.OK; Close();
            }
        }
        catch (Exception e) { _status.ForeColor = Color.Firebrick; _status.Text = $"Không kết nối được DB MEAS tại {_host.Text}:{_port.Value}\n{e.Message}"; AppSettings.Log(e); }
        finally { _test.Enabled = _save.Enabled = true; }
    }
}
