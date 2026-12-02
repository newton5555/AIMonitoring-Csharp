namespace AIMonitoring.Tray;

internal enum HostState { Starting, Online, Offline, Error }

internal sealed class StellarIcons : IDisposable
{
    private readonly Dictionary<HostState, Icon> _states = new()
    {
        [HostState.Starting] = Load("stellar-starting"),
        [HostState.Online] = Load("stellar-online"),
        [HostState.Offline] = Load("stellar-offline"),
        [HostState.Error] = Load("stellar-error")
    };

    public Icon this[HostState state] => _states[state];

    private static Icon Load(string name)
    {
        using var stream = typeof(StellarIcons).Assembly.GetManifestResourceStream("Stellar.Icons." + name + ".ico")
            ?? throw new InvalidOperationException("Missing embedded icon: " + name);
        using var icon = new Icon(stream, SystemInformation.SmallIconSize);
        return (Icon)icon.Clone();
    }

    public void Dispose()
    {
        foreach (var icon in _states.Values) icon.Dispose();
    }
}

internal sealed class PairingDialog : Form
{
    public PairingDialog(string code)
    {
        Text = "STELLAR · 壁纸配对";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowIcon = false;
        ShowInTaskbar = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(340, 180);
        Font = new Font("Microsoft YaHei UI", 10f);
        Padding = new Padding(20);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        var heading = new Label { Text = "壁纸配对码", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter };
        var value = new TextBox
        {
            Text = code, ReadOnly = true, TabStop = false, BorderStyle = BorderStyle.None,
            Font = new Font("Consolas", 25f, FontStyle.Bold), TextAlign = HorizontalAlignment.Center,
            Dock = DockStyle.Fill, BackColor = SystemColors.Control
        };
        var hint = new Label
        {
            Text = "在壁纸中输入 · 2 分钟内有效 · 仅限一次", Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter, AutoSize = false
        };
        var close = new Button { Text = "完成", DialogResult = DialogResult.OK, Dock = DockStyle.Fill };
        layout.Controls.Add(heading, 0, 0);
        layout.Controls.Add(value, 0, 1);
        layout.Controls.Add(hint, 0, 2);
        layout.Controls.Add(close, 0, 3);
        Controls.Add(layout);
        AcceptButton = CancelButton = close;
        ActiveControl = close;
    }
}