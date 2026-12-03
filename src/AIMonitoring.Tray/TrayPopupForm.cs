using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace AIMonitoring.Tray;

// A transient, keyboard-accessible WinForms panel. NotifyIcon remains the only persistent UI.
internal sealed class TrayPopupForm : Form
{
    private readonly Label _brand = new() { Text = "STELLAR", AutoSize = false };
    private readonly StatusRow _status = new();
    private readonly List<Panel> _lines = [];
    private readonly List<PopupButton> _buttons = [];
    private readonly PopupButton _drawer;
    private readonly PopupButton _pair;
    private readonly PopupButton _startup;
    private readonly Font _brandFont = new("Segoe UI", 14f, FontStyle.Bold);
    private readonly Font _textFont = new("Microsoft YaHei UI", 10f, FontStyle.Regular);
    private readonly Font _statusFont = new("Microsoft YaHei UI", 9f);
    private PopupPalette _palette = PopupPalette.Create();
    private Region? _shape;

    public TrayPopupForm(Action open, Action drawer, Action pair, Action agentSettings, Action restart, Action startup, Action logs, Action updates, Action exit)
    {
        Text = "STELLAR";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        KeyPreview = true;
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw, true);
        _brand.Font = _brandFont;
        _brand.TextAlign = ContentAlignment.MiddleLeft;
        _status.Font = _statusFont;
        Controls.Add(_brand);
        Controls.Add(_status);
        AddLine();
        AddAction("打开壁纸", open);
        _drawer = AddAction("显示壁纸设置", drawer);
        _drawer.Enabled = false;
        _pair = AddAction("连接设置", pair);
        AddAction("Agent 监控设置", agentSettings);
        AddAction("重启监控", restart);
        AddLine();
        _startup = AddAction("开机启动", startup, keepOpen: true);
        AddAction("查看日志", logs);
        AddAction("检查更新", updates);
        AddLine();
        AddAction("退出", exit);
        ApplyTheme();
        LayoutPanel();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW: no Alt-Tab entry.
            p.ClassStyle |= 0x00020000; // CS_DROPSHADOW (where supported).
            return p;
        }
    }

    private int S(int logical) => (int)Math.Round(logical * DeviceDpi / 96d);

    private void AddLine()
    {
        var line = new Panel { TabStop = false };
        _lines.Add(line);
        Controls.Add(line);
    }

    private PopupButton AddAction(string text, Action action, bool keepOpen = false)
    {
        var button = new PopupButton
        {
            Text = text, AccessibleName = text, Font = _textFont, TabIndex = _buttons.Count,
            Cursor = Cursors.Hand
        };
        button.Click += (_, _) =>
        {
            if (!keepOpen) Hide();
            action();
        };
        _buttons.Add(button);
        Controls.Add(button);
        return button;
    }

    private void LayoutPanel()
    {
        SuspendLayout();
        // Original prototype aspect ratio; compact enough for a desktop corner.
        ClientSize = new Size(S(300), S(420));
        _brand.SetBounds(S(10), S(10), S(280), S(27));
        _status.SetBounds(S(10), S(38), S(280), S(22));
        int[] lineY = [72, 253, 370];
        for (var i = 0; i < _lines.Count; i++)
            _lines[i].SetBounds(S(10), S(lineY[i]), S(280), Math.Max(1, S(1)));
        int[] buttonY = [81, 113, 145, 177, 209, 262, 294, 326, 379];
        for (var i = 0; i < _buttons.Count; i++)
            _buttons[i].SetBounds(S(7), S(buttonY[i]), S(286), S(32));
        UpdateShape();
        ResumeLayout();
    }

    private static GraphicsPath Rounded(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        var d = radius * 2;
        path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private void UpdateShape()
    {
        if (ClientSize.Width < 2 || ClientSize.Height < 2) return;
        using var path = Rounded(ClientRectangle, S(7));
        var previous = _shape;
        _shape = new Region(path);
        Region = _shape;
        previous?.Dispose();
    }

    private void ApplyTheme()
    {
        _palette = PopupPalette.Create();
        BackColor = _palette.Background;
        _brand.BackColor = BackColor;
        _brand.ForeColor = _palette.Accent;
        _status.Palette = _palette;
        _status.BackColor = BackColor;
        foreach (var line in _lines) line.BackColor = _palette.Border;
        foreach (var button in _buttons)
        {
            button.Palette = _palette;
            button.BackColor = BackColor;
            button.Invalidate();
        }
        _status.Invalidate();
        Invalidate();
    }

    public void SetStatus(HostState state, string message)
    {
        _status.State = state;
        _status.Text = message;
        _status.AccessibleName = message;
        _status.Invalidate();
    }

    public void SetStartup(bool enabled)
    {
        _startup.Checked = enabled;
        _startup.AccessibleName = enabled ? "开机启动，已开启" : "开机启动，未开启";
        _startup.Invalidate();
    }

    public void SetPairEnabled(bool enabled) => _pair.Enabled = enabled;

    public void SetSettingsPanelState(bool visible, bool enabled)
    {
        _drawer.Text = visible ? "隐藏壁纸设置" : "显示壁纸设置";
        _drawer.AccessibleName = _drawer.Text;
        _drawer.Enabled = enabled;
        _drawer.Invalidate();
    }

    public void ShowNear(Point anchor)
    {
        if (Visible) { Hide(); return; }
        ApplyTheme();
        var screen = Screen.FromPoint(anchor);
        var work = screen.WorkingArea;
        var bounds = screen.Bounds;
        // Move the hidden window onto the target monitor before querying its DPI.
        Location = new Point(work.Left + 1, work.Top + 1);
        _ = Handle;
        LayoutPanel();
        var gap = S(8);
        var x = anchor.X - Width;
        var y = work.Bottom - Height - gap;
        if (anchor.Y < work.Top || work.Top > bounds.Top && anchor.Y <= work.Top + S(24))
            y = work.Top + gap;
        else if (anchor.X < work.Left)
        {
            x = work.Left + gap;
            y = anchor.Y - Height / 2;
        }
        else if (anchor.X >= work.Right)
        {
            x = work.Right - Width - gap;
            y = anchor.Y - Height / 2;
        }
        x = Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - Width));
        y = Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - Height));
        Location = new Point(x, y);
        Show();
        Activate();
        ActiveControl = null;
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        LayoutPanel();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        Hide();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Hide(); return true; }
        if (keyData is Keys.Up or Keys.Down)
        {
            SelectNextControl(ActiveControl, keyData == Keys.Down, true, true, true);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Rounded(new Rectangle(0, 0, Width - 1, Height - 1), S(7));
        using var pen = new Pen(_palette.Border);
        e.Graphics.DrawPath(pen, path);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Region = null;
            _shape?.Dispose();
            _brandFont.Dispose();
            _textFont.Dispose();
            _statusFont.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class StatusRow : Control
    {
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public PopupPalette Palette { get; set; } = PopupPalette.Create();
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public HostState State { get; set; }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var size = Math.Max(10, (int)Math.Round(11 * DeviceDpi / 96d));
            var y = (Height - size) / 2;
            var color = Palette.Status(State);
            using var pen = new Pen(color, Math.Max(1, DeviceDpi / 96f));
            e.Graphics.DrawEllipse(pen, 2, y, size, size);
            if (State == HostState.Online)
                e.Graphics.DrawLines(pen, new PointF[] { new(2 + size * .22f, y + size * .5f),
                    new(2 + size * .44f, y + size * .7f), new(2 + size * .78f, y + size * .3f) });
            else
            {
                using var brush = new SolidBrush(color);
                var dot = Math.Max(2, size / 3);
                e.Graphics.FillEllipse(brush, 2 + (size - dot) / 2, y + (size - dot) / 2, dot, dot);
            }
            TextRenderer.DrawText(e.Graphics, Text, Font,
                new Rectangle(size + 9, 0, Math.Max(0, Width - size - 9), Height),
                Palette.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }
    }

    private sealed class PopupButton : Button
    {
        private bool _hover;
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public PopupPalette Palette { get; set; } = PopupPalette.Create();
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Checked { get; set; }
        public PopupButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Palette.Background);
            var scale = DeviceDpi / 96f;
            if (Enabled && (_hover || Focused))
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var path = Rounded(new Rectangle(0, 0, Width - 1, Height - 1), Math.Max(2, (int)(4 * scale)));
                using var brush = new SolidBrush(Palette.Hover);
                e.Graphics.FillPath(brush, path);
                if (Focused && ShowFocusCues)
                {
                    using var pen = new Pen(Palette.Accent);
                    e.Graphics.DrawPath(pen, path);
                }
            }
            var left = (int)Math.Round(6 * scale);
            if (Checked)
            {
                using var pen = new Pen(Palette.Accent, Math.Max(1.4f, scale * 1.6f))
                { StartCap = LineCap.Round, EndCap = LineCap.Round };
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                var cy = Height / 2f;
                e.Graphics.DrawLines(pen, new PointF[] { new(left, cy), new(left + 4 * scale, cy + 3 * scale),
                    new(left + 10 * scale, cy - 5 * scale) });
                left += (int)Math.Round(19 * scale);
            }
            TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(left, 0, Width - left, Height),
                Enabled ? Palette.Text : Palette.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}

internal sealed record PopupPalette(Color Background, Color Text, Color Muted, Color Accent, Color Border, Color Hover,
    Color Online, Color Starting, Color Offline, Color Error)
{
    public Color Status(HostState state) => state switch
    {
        HostState.Online => Online, HostState.Starting => Starting, HostState.Offline => Offline, _ => Error
    };

    public static PopupPalette Create()
    {
        if (SystemInformation.HighContrast)
            return new(SystemColors.Window, SystemColors.WindowText, SystemColors.GrayText, SystemColors.HotTrack,
                SystemColors.WindowText, SystemColors.Control, SystemColors.WindowText, SystemColors.WindowText,
                SystemColors.GrayText, SystemColors.WindowText);
        bool dark = false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            dark = key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch (Exception) { }
        return dark
            ? new(Color.FromArgb(28,31,40), Color.FromArgb(237,239,245), Color.FromArgb(167,174,188),
                Color.FromArgb(255,179,83), Color.FromArgb(62,68,80), Color.FromArgb(49,54,67),
                Color.FromArgb(145,185,161), Color.FromArgb(111,184,235), Color.FromArgb(155,163,178), Color.FromArgb(245,125,125))
            : new(Color.FromArgb(248,250,251), Color.FromArgb(32,37,47), Color.FromArgb(92,102,118),
                Color.FromArgb(155,79,8), Color.FromArgb(219,224,232), Color.FromArgb(235,239,245),
                Color.FromArgb(81,133,105), Color.FromArgb(39,116,175), Color.FromArgb(100,110,125), Color.FromArgb(180,47,53));
    }
}