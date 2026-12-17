using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using DaevaKit.Kit;
using DpsMeter.App;

namespace DaevaKit;

/// <summary>
/// The kit window: connection state at the top, one card per module with a switch, its state and its most used
/// actions, the kit's options at the bottom. Closing it only hides it; the kit keeps running in the notification area.
/// </summary>
internal sealed class HubForm : Form
{
    private readonly KitApp _kit;
    private readonly IKitModule[] _modules;
    private readonly KitSettings _settings;
    private readonly HeaderPanel _header;
    private readonly Panel _body;
    private readonly FlowLayoutPanel _footer;
    private readonly List<ModuleCard> _cards = new();

    public HubForm(KitApp kit, IKitModule[] modules, KitSettings settings)
    {
        _kit = kit;
        _modules = modules;
        _settings = settings;
        Text = KitText.AppName;
        Icon = KitApp.AppIcon(32);
        BackColor = Theme.Back;
        ForeColor = Theme.Text;
        Font = Theme.Ui(9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(D(660), D(640));
        MinimumSize = new Size(D(560), D(420));
        DoubleBuffered = true;

        _header = new HeaderPanel(kit) { Dock = DockStyle.Top, Height = D(78) };
        _body = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(D(14), D(10), D(14), D(6)), BackColor = Theme.Back };
        _footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true,
            Padding = new Padding(D(12), D(8), D(12), D(10)), BackColor = Theme.Panel,
        };
        Controls.Add(_body);
        Controls.Add(_footer);
        Controls.Add(_header);
        _body.Resize += (_, _) => LayoutCards();
        Build();
        PlaceWindow();
    }

    /// <summary>Pixels at 96 dpi → pixels on this screen.</summary>
    private int D(int px) => (int)Math.Round(px * DeviceDpi / 96f);

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // tall enough for all cards (the switched-on ones are taller), but not taller than the screen
        RefreshCards();
        var width = _body.ClientSize.Width - _body.Padding.Horizontal;
        var cards = _cards.Sum(c => c.PreferredHeight(width) + D(10)) + _body.Padding.Vertical;
        var footer = _footer.GetPreferredSize(new Size(ClientSize.Width, 0)).Height;
        var area = Screen.FromPoint(Location).WorkingArea;
        var frame = Height - ClientSize.Height;
        ClientSize = new Size(ClientSize.Width, Math.Min(_header.Height + cards + footer, area.Height - frame - D(40)));
        PlaceWindow();
    }

    private void PlaceWindow()
    {
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        var center = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
        var p = _settings.HubX is { } x && _settings.HubY is { } y ? new Point(x, y) : center;
        Location = Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(new Rectangle(p, new Size(200, 100)))) ? p : center;
    }

    public void SaveBounds()
    {
        if (WindowState != FormWindowState.Normal) return;
        _settings.HubX = Left;
        _settings.HubY = Top;
    }

    /// <summary>(Re)creates the cards and the footer, e.g. after the language changed.</summary>
    private void Build()
    {
        _body.SuspendLayout();
        foreach (var c in _cards) c.Dispose();
        _cards.Clear();
        foreach (var m in _modules)
        {
            var card = new ModuleCard(m, _kit);
            _cards.Add(card);
            _body.Controls.Add(card);
        }
        LayoutCards();
        _body.ResumeLayout();
        BuildFooter();
        RefreshCards();
    }

    private void LayoutCards()
    {
        var y = _body.Padding.Top - _body.VerticalScroll.Value;
        var width = _body.ClientSize.Width - _body.Padding.Horizontal;
        foreach (var card in _cards)
        {
            card.SetBounds(_body.Padding.Left, y, width, card.PreferredHeight(width));
            y += card.Height + D(10);
        }
    }

    private void BuildFooter()
    {
        _footer.SuspendLayout();
        foreach (Control c in _footer.Controls.Cast<Control>().ToList()) c.Dispose();
        _footer.Controls.Clear();

        _footer.Controls.Add(Btn("Quick bar ▾", (b, _) =>
        {
            var menu = Theme.Menu();
            _kit.FillBarMenu(menu.Items);
            menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
            menu.Show((Control)b!, new Point(0, ((Control)b!).Height));
        }));
        _footer.Controls.Add(Btn("Overlays ▾", (b, _) =>
        {
            var menu = Theme.Menu();
            _kit.FillOverlayMenu(menu.Items);
            foreach (var item in menu.Items.OfType<ToolStripMenuItem>().Where(i => i.HasDropDownItems))
                item.DropDown.Renderer = menu.Renderer;
            menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
            menu.Show((Control)b!, new Point(0, ((Control)b!).Height));
        }));
        _footer.Controls.Add(Check("Start with Windows", _kit.Autostart, on => _kit.SetAutostart(on)));
        _footer.Controls.Add(Check("Show this window at start", _settings.ShowWindowAtStart, on =>
        {
            _settings.ShowWindowAtStart = on;
            _settings.Save();
        }));
        if (_kit.CanUpdate)
        {
            _footer.Controls.Add(Check("Automatic updates", _kit.AutoUpdate, _kit.SetAutoUpdate));
            _footer.Controls.Add(_update = Btn(_kit.UpdateText, (_, _) => _kit.UpdateClicked()));
        }
        _footer.Controls.Add(Btn("Folders ▾", (b, _) =>
        {
            var menu = Theme.Menu();
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            foreach (var (label, path) in new[]
                     {
                         ("DPS meter (fights, history, settings)", Path.Combine(appData, "DpsMeter")),
                         ("Raid announcer (fight logs, mods)", Path.Combine(appData, "RaidAnsager")),
                         ("Cube radar (recordings, sightings)", Path.Combine(local, "CubeRadar")),
                         ("Daeva Kit (settings, error log)", KitPaths.Root),
                     })
                menu.Items.Add(new ToolStripMenuItem(label, null, (_, _) =>
                {
                    Directory.CreateDirectory(path);
                    KitText.Open(path);
                }));
            menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
            menu.Show((Control)b!, new Point(0, ((Control)b!).Height));
        }));
        _footer.Controls.Add(Btn("Report a problem", (_, _) => _kit.ReportProblem(this)));
        var quit = Btn("Exit the kit", (_, _) => _kit.Exit());
        quit.ForeColor = KitStyle.RedText;
        _footer.Controls.Add(quit);
        _footer.ResumeLayout();
    }

    private static Button Btn(string text, EventHandler click)
    {
        var b = new Button
        {
            Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Theme.Header, ForeColor = Theme.Text,
            Margin = new Padding(0, 3, 8, 3), Padding = new Padding(6, 1, 6, 1), Cursor = Cursors.Hand, UseMnemonic = false,
        };
        b.FlatAppearance.BorderColor = Theme.Line;
        b.FlatAppearance.MouseOverBackColor = Theme.Hover;
        b.Click += click;
        return b;
    }

    private static CheckBox Check(string text, bool on, Action<bool> changed)
    {
        var c = new CheckBox
        {
            Text = text, Checked = on, AutoSize = true, FlatStyle = FlatStyle.Flat, ForeColor = Theme.Text, BackColor = Theme.Panel,
            Margin = new Padding(4, 8, 12, 3), Cursor = Cursors.Hand, UseMnemonic = false,
        };
        c.FlatAppearance.BorderColor = Theme.Dim;
        c.FlatAppearance.CheckedBackColor = Theme.Header;
        c.CheckedChanged += (_, _) => changed(c.Checked);
        return c;
    }

    /// <summary>Switch positions, states and action buttons of all cards.</summary>
    public void RefreshCards()
    {
        foreach (var c in _cards) c.RefreshState();
        LayoutCards();
        _header.Invalidate();
    }

    /// <summary>Once a second while the window is open.</summary>
    private Button? _update;

    public void RefreshStatus()
    {
        RefreshCards();
        // an update found in the background shows on the button
        if (_update is { } b && b.Text != _kit.UpdateText)
        {
            b.Text = _kit.UpdateText;
            b.ForeColor = _kit.UpdateText.StartsWith("Install", StringComparison.Ordinal) ? KitStyle.RedText : Theme.Text;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var on = 1;
        _ = DwmSetWindowAttribute(Handle, 20, ref on, sizeof(int)); // dark title bar
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        SaveBounds();
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true; // the kit keeps running in the notification area
            Hide();
            _settings.Save();
            return;
        }
        if (e.CloseReason == CloseReason.WindowsShutDown) _kit.Exit();
        base.OnFormClosing(e);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) _header.PlayIntro();
    }

    /// <summary>Icon, name, version and what the kit sees of the game. The logo plays the guild's animated logo once
    /// when the window opens, and again on a click on it.</summary>
    private sealed class HeaderPanel : Control
    {
        private readonly KitApp _kit;
        private readonly Font _title = Theme.Ui(15f, FontStyle.Bold);
        private readonly Font _text = Theme.Ui(9.5f);
        private readonly System.Windows.Forms.Timer _introTimer = new() { Interval = KitStyle.IntroFrameMs / 2 };
        private readonly System.Diagnostics.Stopwatch _introClock = new();
        private int _frame = -1; // frame of the animated logo; -1 = the still logo

        public HeaderPanel(KitApp kit)
        {
            _kit = kit;
            DoubleBuffered = true;
            BackColor = Theme.Header;
            _introTimer.Tick += (_, _) => NextFrame();
        }

        private int D(int px) => (int)Math.Round(px * DeviceDpi / 96f);

        private Rectangle LogoRect => new(D(10), (Height - D(60)) / 2, D(60), D(60));

        public void PlayIntro()
        {
            if (!SystemInformation.UIEffectsEnabled) return; // Windows animations switched off
            _introClock.Restart();
            _frame = 0;
            _introTimer.Start();
            Invalidate(LogoRect);
        }

        private void NextFrame()
        {
            var frame = (int)(_introClock.ElapsedMilliseconds / KitStyle.IntroFrameMs);
            if (frame >= KitStyle.IntroFrames)
            {
                _introTimer.Stop();
                frame = -1;
            }
            if (frame == _frame) return;
            _frame = frame;
            Invalidate(LogoRect);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button == MouseButtons.Left && LogoRect.Contains(e.Location)) PlayIntro();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Setup(g);
            if (_frame >= 0) KitStyle.DrawIntro(g, LogoRect, _frame);
            else KitStyle.DrawLogo(g, LogoRect);
            // two-tone title like the guild tag: "Errors" in red, "Daeva Kit" in white
            const TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                                          TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
            var first = TextRenderer.MeasureText(g, "Errors", _title, new Size(int.MaxValue, int.MaxValue), flags).Width;
            var space = TextRenderer.MeasureText(g, "Errors Daeva Kit", _title, new Size(int.MaxValue, int.MaxValue), flags).Width;
            var x = D(78);
            TextRenderer.DrawText(g, "Errors", _title, new Rectangle(x, D(12), first + D(4), D(30)), KitStyle.Red, flags);
            var second = space - first;
            TextRenderer.DrawText(g, " Daeva Kit", _title, new Rectangle(x + first, D(12), second + D(4), D(30)), Theme.Text, flags);
            Theme.Str(g, "v" + Program.Version, _text, new Rectangle(x + space + D(8), D(16), D(80), D(26)), Theme.Faint, Theme.Left);

            var color = _kit.CaptureProblem ? Theme.Danger : _kit.Connected || !_kit.Live ? Theme.Live : Theme.Accent;
            using (var dot = new SolidBrush(color)) g.FillEllipse(dot, D(78), D(50), D(9), D(9));
            var line = _kit.CaptureStatus;
            if (_kit.Live && !double.IsNaN(_kit.PingMs)) line += $" · Ping {_kit.PingMs:0} ms";
            Theme.Str(g, line, _text, new Rectangle(D(93), D(42), Width - D(105), D(24)), Theme.Dim, Theme.Left);
            KitStyle.Glow(g, new Rectangle(0, Height - D(2), Width, D(2)), 200);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _introTimer.Dispose();
                _title.Dispose();
                _text.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

/// <summary>One module: icon, name, description, state, switch; while on its action buttons and the ⋯ menu.</summary>
internal sealed class ModuleCard : Panel
{
    private readonly IKitModule _module;
    private readonly KitApp _kit;
    private readonly PictureBox _icon;
    private readonly Label _name, _description, _status;
    private readonly ToggleSwitch _switch;
    private readonly FlowLayoutPanel _actions;
    private readonly Button _more;
    private readonly ContextMenuStrip _menu = Theme.Menu();
    private string _actionKey = "";
    private readonly bool _ready; // WinForms lays out already while the constructor sets Padding

    public ModuleCard(IKitModule module, KitApp kit)
    {
        _module = module;
        _kit = kit;
        DoubleBuffered = true;
        BackColor = Theme.Panel;
        Padding = new Padding(D(14), D(12), D(14), D(12));
        _icon = new PictureBox { Image = module.Icon, SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(D(44), D(44)), BackColor = Color.Transparent };
        _name = new Label { Text = module.Name, Font = Theme.Ui(12f, FontStyle.Bold), ForeColor = Theme.Text, AutoSize = false, UseMnemonic = false };
        _description = new Label { Text = module.Description, ForeColor = Theme.Dim, AutoSize = false, UseMnemonic = false };
        _status = new Label { ForeColor = Theme.Faint, AutoSize = false, AutoEllipsis = true, UseMnemonic = false };
        _switch = new ToggleSwitch { Size = new Size(D(48), D(26)) };
        _switch.Toggled += on => _kit.SetEnabled(_module, on);
        _actions = new FlowLayoutPanel { AutoSize = false, WrapContents = true, BackColor = Theme.Panel, Margin = Padding.Empty };
        _more = new Button
        {
            Text = "⋯", FlatStyle = FlatStyle.Flat, BackColor = Theme.Header, ForeColor = Theme.Text, Size = new Size(D(36), D(28)),
            Cursor = Cursors.Hand, UseMnemonic = false,
        };
        _more.FlatAppearance.BorderColor = Theme.Line;
        _more.FlatAppearance.MouseOverBackColor = Theme.Hover;
        _more.Click += (_, _) =>
        {
            _module.FillMenu(_menu.Items);
            foreach (var item in _menu.Items.OfType<ToolStripMenuItem>().Where(i => i.HasDropDownItems))
                item.DropDown.Renderer = _menu.Renderer;
            if (_menu.Items.Count > 0) _menu.Show(_more, new Point(_more.Width - _menu.PreferredSize.Width, _more.Height));
        };
        Controls.AddRange([_icon, _name, _description, _status, _switch, _actions, _more]);
        _ready = true;
    }

    /// <summary>Pixels at 96 dpi → pixels on this screen.</summary>
    private int D(int px) => (int)Math.Round(px * DeviceDpi / 96f);

    private int TextLeft => Padding.Left + D(44) + D(14);

    private int DescriptionHeight(int width) =>
        TextRenderer.MeasureText(_description.Text, _description.Font, new Size(Math.Max(D(100), width), 0),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;

    /// <summary>The height the card needs at this width (the description wraps, the buttons may wrap).</summary>
    public int PreferredHeight(int width)
    {
        var text = width - Padding.Right - TextLeft;
        var h = Padding.Top + _name.Font.Height + D(4) + DescriptionHeight(text - D(60)) + D(4) + _status.Font.Height + D(3);
        if (_switch.Checked && _actions.Controls.Count > 0) h += D(8) + ActionsHeight(text);
        return Math.Max(h + Padding.Bottom, Padding.Vertical + D(52));
    }

    private int ActionsHeight(int width)
    {
        if (_actions.Controls.Count == 0) return 0;
        int x = 0, rows = 1, maxWidth = Math.Max(D(100), width);
        var row = 0;
        foreach (Control c in _actions.Controls)
        {
            var size = c.GetPreferredSize(Size.Empty);
            var w = size.Width + c.Margin.Horizontal;
            row = Math.Max(row, size.Height + c.Margin.Vertical);
            if (x > 0 && x + w > maxWidth)
            {
                rows++;
                x = 0;
            }
            x += w;
        }
        return rows * row - D(6);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (!_ready) return;
        var left = TextLeft;
        var right = Width - Padding.Right;
        _icon.Location = new Point(Padding.Left, Padding.Top + D(2));
        _switch.Location = new Point(right - _switch.Width, Padding.Top + D(2));
        // the settings (⋯) next to the switch, also while the module is off
        _more.Location = new Point(_switch.Left - _more.Width - D(10), Padding.Top + D(1));
        _name.SetBounds(left, Padding.Top, _more.Left - left - D(10), _name.Font.Height + D(4));
        var text = right - D(60) - left;
        _description.SetBounds(left, _name.Bottom, text, DescriptionHeight(text));
        _status.SetBounds(left, _description.Bottom + D(4), right - left, _status.Font.Height + D(3));
        var on = _switch.Checked && _actions.Controls.Count > 0;
        _actions.Visible = on;
        if (on) _actions.SetBounds(left, _status.Bottom + D(8), right - left, ActionsHeight(right - left));
    }

    public void RefreshState()
    {
        var on = _kit.IsRunning(_module);
        if (_switch.Checked != on)
        {
            _switch.SetChecked(on);
            PerformLayout();
        }
        var status = _module.Status;
        if (_status.Text != status) _status.Text = status;
        _status.ForeColor = on ? (_module.Busy ? KitStyle.RedText : Theme.Text) : Theme.Faint;

        var actions = on ? _module.Actions : [];
        var key = string.Join("|", actions.Select(a => a.Label));
        if (key == _actionKey) return;
        _actionKey = key;
        _actions.SuspendLayout();
        foreach (Control c in _actions.Controls.Cast<Control>().ToList()) c.Dispose();
        _actions.Controls.Clear();
        foreach (var a in actions)
        {
            var b = new Button
            {
                Text = a.Label, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Theme.Header, ForeColor = Theme.Text,
                Margin = new Padding(0, 0, D(8), D(6)), Padding = new Padding(D(4), 0, D(4), 0), MinimumSize = new Size(0, D(28)),
                Cursor = Cursors.Hand, UseMnemonic = false,
            };
            b.FlatAppearance.BorderColor = Theme.Line;
            b.FlatAppearance.MouseOverBackColor = Theme.Hover;
            b.Click += (_, _) =>
            {
                try
                {
                    a.Run();
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    KitLog.Write("action " + _module.Id, ex);
                }
                _kit.RefreshHub();
            };
            _actions.Controls.Add(b);
        }
        _actions.ResumeLayout();
        PerformLayout();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (!_ready) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Back);
        using var path = Theme.Rounded(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 10);
        using var fill = new SolidBrush(Theme.Panel);
        using var pen = new Pen(_switch.Checked ? Theme.Alpha(KitStyle.Red, 120) : Theme.Line);
        g.FillPath(fill, path);
        g.DrawPath(pen, path);
        if (_switch.Checked)
        {
            // a red edge on the left, like a lit switch
            using var edge = new SolidBrush(KitStyle.Red);
            g.FillRectangle(edge, 0, D(14), D(3), Height - D(28));
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _menu.Dispose();
            _name.Font.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>An on/off switch like on a phone.</summary>
internal sealed class ToggleSwitch : Control
{
    public ToggleSwitch()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.SupportsTransparentBackColor, true);
        Size = new Size(48, 26);
        Cursor = Cursors.Hand;
        BackColor = Color.Transparent;
        TabStop = true;
    }

    public bool Checked { get; private set; }

    /// <summary>Raised when the user flips the switch (not by <see cref="SetChecked"/>).</summary>
    public event Action<bool>? Toggled;

    public void SetChecked(bool on)
    {
        if (Checked == on) return;
        Checked = on;
        Invalidate();
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        Toggled?.Invoke(!Checked);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Space or Keys.Enter) Toggled?.Invoke(!Checked);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(1, 1, Width - 3, Height - 3);
        using (var track = Theme.Rounded(r, r.Height / 2))
        using (var fill = new SolidBrush(Checked ? KitStyle.Red : Theme.Line))
            g.FillPath(fill, track);
        var d = r.Height - 6;
        var x = Checked ? r.Right - d - 3 : r.Left + 3;
        using var knob = new SolidBrush(Checked ? Color.White : Theme.Dim);
        g.FillEllipse(knob, x, r.Top + 3, d, d);
        if (Focused && ShowFocusCues) // only after the keyboard was used, not for the first switch at start
        {
            using var pen = new Pen(Theme.Alpha(KitStyle.RedText, 160));
            using var outline = Theme.Rounded(r, r.Height / 2);
            g.DrawPath(pen, outline);
        }
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }
}
