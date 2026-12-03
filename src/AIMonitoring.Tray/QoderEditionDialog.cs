using AIMonitoring.Configuration;

namespace AIMonitoring.Tray;

internal sealed class QoderEditionDialog : Form
{
    private readonly RadioButton _global;
    private readonly RadioButton _cn;
    private readonly Font _body = new("Microsoft YaHei UI", 10f);
    private readonly Font _heading = new("Microsoft YaHei UI", 12f, FontStyle.Bold);
    public string Edition => _cn.Checked ? QoderEditionPreference.China : QoderEditionPreference.Global;

    public QoderEditionDialog(string selected)
    {
        Text = "STELLAR · Agent 监控设置";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowIcon = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(420, 300);
        Padding = new Padding(18);
        Font = _body;
        var palette = PopupPalette.Create();
        BackColor = palette.Background;
        ForeColor = palette.Text;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7 };
        foreach (var height in new[] { 30, 32, 25, 32, 25, 64 })
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(new Label { Text = "Qoder 监控版本", Dock = DockStyle.Fill, Font = _heading, ForeColor = palette.Accent }, 0, 0);
        _global = new RadioButton { Text = "国际版（Global）", Checked = selected == QoderEditionPreference.Global, Dock = DockStyle.Fill };
        _cn = new RadioButton { Text = "国内版（CN）", Checked = selected == QoderEditionPreference.China, Dock = DockStyle.Fill };
        layout.Controls.Add(_global, 0, 1);
        layout.Controls.Add(new Label { Text = "qoder · .qoder", Dock = DockStyle.Fill, Padding = new Padding(20,0,0,0), ForeColor = palette.Muted }, 0, 2);
        layout.Controls.Add(_cn, 0, 3);
        layout.Controls.Add(new Label { Text = "qodercn · .qoder-cn", Dock = DockStyle.Fill, Padding = new Padding(20,0,0,0), ForeColor = palette.Muted }, 0, 4);
        layout.Controls.Add(new Label { Text = "同一时间仅监控一个版本，历史积分分别保留。保存后重启后台监控；登录仍由你在 CLI 手动完成。",
            Dock = DockStyle.Fill, ForeColor = palette.Muted }, 0, 5);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        var cancel = new Button { Text = "取消", Width = 76, Height = 32, DialogResult = DialogResult.Cancel };
        var save = new Button { Text = "保存并应用", Width = 120, Height = 32, DialogResult = DialogResult.OK };
        save.Enabled = Edition != selected;
        void Refresh() => save.Enabled = Edition != selected;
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
        layout.Controls.Add(actions, 0, 6);
        Controls.Add(layout);
        AcceptButton = save;
        CancelButton = cancel;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) { _body.Dispose(); _heading.Dispose(); }
    }
}
