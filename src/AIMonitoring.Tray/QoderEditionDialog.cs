using AIMonitoring.Configuration;

namespace AIMonitoring.Tray;

internal sealed class QoderEditionDialog : Form
{
    private readonly RadioButton _global;
    private readonly RadioButton _cn;
    private readonly Font _body = new("Microsoft YaHei UI", 10f);
    private readonly Font _heading = new("Microsoft YaHei UI", 12f, FontStyle.Bold);
    public string Edition => _cn.Checked ? QoderEditionPreference.China : QoderEditionPreference.Global;

    private readonly CheckBox _automatic = new() { Text = "每 3 分钟查询 AGY 额度（需验证时暂停，手动查询后恢复）", Dock = DockStyle.Fill };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 3000 };
    public bool EnableQoder { get; private set; }
    public bool ClaudeInstalled { get; private set; }
    public bool Automatic => _automatic.Checked;

    public QoderEditionDialog(string selected, bool automatic, Func<string?,Task<Dictionary<string,string>>> read, string state, bool explicitEdition)
    {
        Text = "STELLAR · Agent 监控设置";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowIcon = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(730, 563);
        Padding = new Padding(18);
        Font = _body;
        var palette = PopupPalette.Create();
        BackColor = palette.Background;
        ForeColor = palette.Text;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8 };
        foreach (var height in new[] { 32, 226, 36, 34, 32, 38, 64 })
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Label Title(string title) => new() { Text = title, Dock = DockStyle.Fill, Font = _heading, ForeColor = palette.Accent };
        layout.Controls.Add(Title("账号与额度"), 0, 0);
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 4 };
        foreach (var width in new[] { 104, 357, 114, 112 }) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width));
        var labels = new Dictionary<string,Label>();
        Button ActionButton(string text) => new() { Text = text, Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat,
            BackColor = palette.Hover, ForeColor = palette.Text, FlatAppearance = { BorderColor = palette.Border } };
        var save = new Button { Text = "保存并应用", Width = 120, Height = 32, DialogResult = DialogResult.OK };
        var enable = new CheckBox { Text = "启用 Qoder 监控", Width = 180, Visible = false };
        enable.CheckedChanged += (_, _) => { EnableQoder = enable.Checked; Refresh(); };
        bool busy = false, connected = false;
        async Task Reload(string? manual)
        {
            if (busy || IsDisposed) return;
            busy = true;
            try
            {
                var status = await read(manual);
                if (IsDisposed) return;
                connected = true;
                enable.Visible = !explicitEdition && !status.ContainsKey("qoder");
                foreach (var (key, label) in labels) label.Text = status.GetValueOrDefault(key, "未配置额度来源");
                if (manual != null) labels[manual].Text = "正在检查后台状态…";
            }
            catch (Exception)
            {
                if (!IsDisposed) foreach (var label in labels.Values) label.Text = connected ? "无法读取后台状态" : "等待后台启动…";
            }
            finally { busy = false; }
        }
        foreach (var (id, name) in new[] { ("codex", "Codex"), ("claude", "Claude"), ("antigravity", "AGY"), ("qoder", selected == "cn" ? "Qoder CN" : "Qoder 国际") })
        {
            int row = labels.Count;
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 25));
            Label Cell(string text) => new() { Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
            grid.Controls.Add(Cell(name), 0, row);
            labels[id] = Cell("读取中…");
            grid.Controls.Add(labels[id], 1, row);
            if (id == "codex") grid.Controls.Add(Cell("本地服务"), 2, row);
            else
            {
                var login = ActionButton(id == "qoder" ? "打开客户端" : "官方登录");
                login.Click += (_, _) => ProviderAccounts.SignIn(this, id, selected);
                grid.Controls.Add(login, 2, row);
            }
            if (id != "codex")
            {
                var action = ActionButton(id switch { "claude" => "诊断", "antigravity" => "查询额度", _ => "重新读取" });
                action.Click += async (_, _) =>
                {
                    action.Enabled = false;
                    try
                    {
                        if (id == "claude" && await ClaudeSetup.DiagnoseAsync(this, state))
                        {
                            ClaudeInstalled = true;
                            DialogResult = DialogResult.OK;
                            return;
                        }
                        await Reload(id);
                    }
                    finally { if (!action.IsDisposed) action.Enabled = true; }
                };
                grid.Controls.Add(action, 3, row);
            }
        }
        _timer.Tick += async (_, _) => await Reload(null);
        Shown += async (_, _) => { _timer.Start(); await Reload(null); };
        layout.Controls.Add(grid, 0, 1);
        _automatic.Checked = automatic;
        layout.Controls.Add(_automatic, 0, 2);
        layout.Controls.Add(new Label { Text = "登录与续期由官方客户端处理。Claude 需由状态栏提供订阅额度。", Dock = DockStyle.Fill, ForeColor = palette.Muted }, 0, 3);
        layout.Controls.Add(Title("Qoder 监控版本"), 0, 4);
        var editions = new FlowLayoutPanel { Dock = DockStyle.Fill };
        _global = new RadioButton { Text = "国际版（Global）", Checked = selected == QoderEditionPreference.Global, Width = 200 };
        _cn = new RadioButton { Text = "国内版（CN）", Checked = selected == QoderEditionPreference.China, Width = 180 };
        editions.Controls.AddRange([_global, _cn, enable]);
        layout.Controls.Add(editions, 0, 5);
        layout.Controls.Add(new Label { Text = "上方显示当前生效的版本。保存后重启后台，两个版本分别保留积分历史。账号验证请在官方客户端完成。", Dock = DockStyle.Fill, ForeColor = palette.Muted }, 0, 6);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        var cancel = new Button { Text = "取消", Width = 76, Height = 32, DialogResult = DialogResult.Cancel };
        save.Enabled = Edition != selected;
        void Refresh() => save.Enabled = EnableQoder || Edition != selected || Automatic != automatic;
        _automatic.CheckedChanged += (_, _) => Refresh();
        _global.CheckedChanged += (_, _) => Refresh();
        _cn.CheckedChanged += (_, _) => Refresh();
        foreach (var button in new[] { cancel, save })
        {
            button.FlatStyle = FlatStyle.Flat;
            button.BackColor = palette.Hover;
            button.ForeColor = palette.Text;
            button.UseVisualStyleBackColor = false;
            button.FlatAppearance.BorderColor = palette.Border;
        }
        actions.Controls.Add(cancel);
        actions.Controls.Add(save);
        layout.Controls.Add(actions, 0, 7);
        Controls.Add(layout);
        AcceptButton = save;
        CancelButton = cancel;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) { _timer.Dispose(); _body.Dispose(); _heading.Dispose(); }
    }
}
