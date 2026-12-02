namespace AIMonitoring.Tray;

/// <summary>Same per-user opt-in marker that the Service reads on every wallpaper request.</summary>
internal static class WallpaperConnectionSettings
{
    public static bool IsAutomatic(string stateDirectory)
    {
        var path = Path.Combine(stateDirectory, "allow-local-wallpaper");
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                throw new IOException("Invalid wallpaper connection marker.");
            return true;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    public static void SetAutomatic(string stateDirectory, bool automatic)
    {
        if (IsAutomatic(stateDirectory) == automatic) return;
        var path = Path.Combine(stateDirectory, "allow-local-wallpaper");
        if (automatic)
        {
            Directory.CreateDirectory(stateDirectory);
            using var marker = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        }
        else File.Delete(path);
    }
}

internal sealed class ConnectionSettingsDialog : Form
{
    private readonly RadioButton _automatic;
    private readonly RadioButton _secure;
    private readonly Button _save;
    private readonly Button _pair;
    private readonly Font _body = new("Microsoft YaHei UI", 10f);
    private readonly Font _heading = new("Microsoft YaHei UI", 12f, FontStyle.Bold);
    private readonly bool _original;

    internal bool Automatic => _automatic.Checked;

    public ConnectionSettingsDialog(bool automatic, bool hostAvailable)
    {
        _original = automatic;
        Text = "STELLAR · 连接设置";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowIcon = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(380, 265);
        Padding = new Padding(18);
        Font = _body;
        var palette = PopupPalette.Create();
        BackColor = palette.Background;
        ForeColor = palette.Text;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7 };
        foreach (var height in new[] { 28, 24, 28, 38, 28, 38 })
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(new Label { Text = "壁纸连接", Font = _heading, Dock = DockStyle.Fill, ForeColor = palette.Accent }, 0, 0);
        layout.Controls.Add(new Label { Text = hostAvailable ? "本地服务正常" : "后台未就绪", Dock = DockStyle.Fill,
            ForeColor = hostAvailable ? palette.Online : palette.Muted }, 0, 1);
        _automatic = new RadioButton { Text = "自动连接", Dock = DockStyle.Fill, Checked = automatic };
        _secure = new RadioButton { Text = "安全配对", Dock = DockStyle.Fill, Checked = !automatic };
        layout.Controls.Add(_automatic, 0, 2);
        layout.Controls.Add(new Label { Text = "无需配对；其他本机程序也可能读取监控数据。", Dock = DockStyle.Fill,
            ForeColor = palette.Muted, Padding = new Padding(20, 0, 0, 0) }, 0, 3);
        layout.Controls.Add(_secure, 0, 4);
        layout.Controls.Add(new Label { Text = "首次连接需要配对码，之后自动恢复。", Dock = DockStyle.Fill,
            ForeColor = palette.Muted, Padding = new Padding(20, 0, 0, 0) }, 0, 5);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        var close = MakeButton("关闭", palette);
        close.DialogResult = DialogResult.Cancel;
        _save = MakeButton("保存", palette);
        _pair = MakeButton("获取配对码", palette);
        _pair.Width = 112;
        _pair.Click += (_, _) => { DialogResult = DialogResult.Retry; Close(); };
        _save.Click += (_, _) =>
        {
            if (Automatic && !_original && MessageBox.Show(this,
                    "开启后，本机其他程序也可能读取监控数据。确定开启？", "STELLAR",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            DialogResult = DialogResult.OK;
            Close();
        };
        actions.Controls.Add(close);
        actions.Controls.Add(_save);
        actions.Controls.Add(_pair);
        layout.Controls.Add(actions, 0, 6);
        Controls.Add(layout);
        CancelButton = close;
        void RefreshActions()
        {
            _save.Enabled = Automatic != _original;
            _pair.Enabled = hostAvailable && !_original && !_automatic.Checked;
        }
        _automatic.CheckedChanged += (_, _) => RefreshActions();
        _secure.CheckedChanged += (_, _) => RefreshActions();
        RefreshActions();
        ActiveControl = close;
    }

    private static Button MakeButton(string text, PopupPalette palette)
    {
        var button = new Button { Text = text, Width = 72, Height = 30, FlatStyle = FlatStyle.Flat,
            BackColor = palette.Hover, ForeColor = palette.Text, UseVisualStyleBackColor = false };
        button.FlatAppearance.BorderColor = palette.Border;
        return button;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) { _body.Dispose(); _heading.Dispose(); }
    }
}