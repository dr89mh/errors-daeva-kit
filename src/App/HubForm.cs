using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using DaevaKit.Kit;
using DpsMeter.App;

namespace DaevaKit;

/// <summary>What the kit window needs of the kit: the kit itself, or a stand-in for pictures.</summary>
internal interface IHubHost : IBarHost
{
    bool Connected { get; }
    bool CaptureProblem { get; }
    string CaptureStatus { get; }
    double PingMs { get; }
    bool Autostart { get; }
    void SetAutostart(bool on);
    bool CanUpdate { get; }
    bool AutoUpdate { get; }
    void SetAutoUpdate(bool on);
    string UpdateText { get; }
    void UpdateClicked();
    void RefreshHub();
    void FillOverlayMenu(ToolStripItemCollection items);

    /// <summary>The state line of a module's card.</summary>
    string StatusOf(IKitModule m) => m.Status;

    /// <summary>The buttons on a module's card (only asked while it runs).</summary>
    IReadOnlyList<KitAction> ActionsOf(IKitModule m) => m.Actions;
}

/// <summary>
/// The kit window: connection state at the top, one card per module with a switch, its state and its most used
/// actions, the kit's options at the bottom. The cards stand side by side, as many as fit (two in the default width).
/// Closing it only hides it; the kit keeps running in the notification area.
/// </summary>
internal sealed class HubForm : Form
{
    /// <summary>The narrowest card (96 dpi); a narrower window has one card per row.</summary>
    private const int MinCardWidth = 380;
    private const int Gap = 10;

    private readonly IHubHost _kit;
    private readonly IKitModule[] _modules;
    private readonly KitSettings _settings;
    private readonly HeaderPanel _header;
    private readonly Panel _body;
    private readonly FlowLayoutPanel _footer;
    private readonly List<ModuleCard> _cards = new();

    /// <summary>For pictures: the window stays where it is put (off every screen) and does not play the logo.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool OffScreen { get; init; }

    public HubForm(IHubHost kit, IKitModule[] modules, KitSettings settings)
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
        ClientSize = new Size(D(860), D(640));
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
        var cards = Rows(width, out _).Sum(r => r.Height + D(Gap)) + _body.Padding.Vertical;
        var footer = _footer.GetPreferredSize(new Size(ClientSize.Width, 0)).Height;
        var area = Screen.FromPoint(Location).WorkingArea;
        var frame = Height - ClientSize.Height;
        ClientSize = new Size(ClientSize.Width, Math.Min(_header.Height + cards + footer, area.Height - frame - D(40)));
        PlaceWindow();
    }

    private void PlaceWindow()
    {
        if (OffScreen) return;
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        var center = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
        var p = _settings.HubX is { } x && _settings.HubY is { } y ? new Point(x, y) : center;
        if (Screen.AllScreens.FirstOrDefault(s => s.WorkingArea.IntersectsWith(new Rectangle(p, new Size(200, 100)))) is not { } screen)
        {
            Location = center;
            return;
        }
        // the whole window on that screen (it got wider with the cards side by side)
        var a = screen.WorkingArea;
        Location = new Point(Math.Max(a.Left, Math.Min(p.X, a.Right - Width)), Math.Max(a.Top, Math.Min(p.Y, a.Bottom - Height)));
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

    /// <summary>The cards in rows of as many as fit in <paramref name="width"/>; a row is as high as its highest card.</summary>
    private List<(List<ModuleCard> Cards, int Height)> Rows(int width, out int cardWidth)
    {
        var columns = Math.Clamp((width + D(Gap)) / (D(MinCardWidth) + D(Gap)), 1, Math.Max(1, _cards.Count));
        cardWidth = (width - (columns - 1) * D(Gap)) / columns;
        var rows = new List<(List<ModuleCard>, int)>();
        for (var i = 0; i < _cards.Count; i += columns)
        {
            var row = _cards.Skip(i).Take(columns).ToList();
            var w = cardWidth;
            rows.Add((row, row.Max(c => c.PreferredHeight(w))));
        }
        return rows;
    }

    private void LayoutCards()
    {
        var y = _body.Padding.Top - _body.VerticalScroll.Value;
        var width = _body.ClientSize.Width - _body.Padding.Horizontal;
        foreach (var (row, height) in Rows(width, out var cardWidth))
        {
            var x = _body.Padding.Left;
            foreach (var card in row)
            {
                card.SetBounds(x, y, cardWidth, height);
                x += cardWidth + D(Gap);
            }
            y += height + D(Gap);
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
        if (Visible && !OffScreen) _header.PlayIntro();
    }

    /// <summary><c>DaevaKit hub-preview &lt;png&gt; [--width 860] [--on meter,ansager,…|all|none]</c>: the kit window
    /// as a picture, with made-up states (off every screen; nothing is switched or saved).</summary>
    public static int Picture(string png, string[] args)
    {
        string? Arg(string name) => Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        var settings = new KitSettings();
        var modules = KitApp.PreviewModules(settings);
        var ids = (Arg("--on") ?? "meter,ansager,chars,party,ambush") switch
        {
            "all" => modules.Select(m => m.Id).ToHashSet(),
            "none" => [],
            var list => list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(),
        };
        var host = new PictureHost(modules.Where(m => ids.Contains(m.Id)).ToHashSet());
        using var hub = new HubForm(host, modules, settings) { OffScreen = true, ShowInTaskbar = false, Location = new Point(-5000, 0) };
        if (int.TryParse(Arg("--width"), out var width)) hub.ClientSize = new Size(hub.D(width), hub.ClientSize.Height);
        hub.Show();
        Application.DoEvents();
        hub.RefreshCards();
        Application.DoEvents();
        using var bmp = new Bitmap(hub.Width, hub.Height);
        hub.DrawToBitmap(bmp, new Rectangle(Point.Empty, hub.Size));
        bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
        Console.WriteLine($"picture: {png} ({hub.Width}x{hub.Height}, client {hub.ClientSize.Width}x{hub.ClientSize.Height})");
        hub.Hide();
        return 0;
    }

    /// <summary>The kit as the picture shows it: made-up, anonymous states, buttons as the modules have them.</summary>
    private sealed class PictureHost(HashSet<IKitModule> on) : IHubHost
    {
        public bool Live => true;
        public bool Connected => true;
        public bool CaptureProblem => false;
        public string CaptureStatus => "connected (Ethernet)";
        public double PingMs => 38;
        public bool Autostart => false;
        public bool CanUpdate => true;
        public bool AutoUpdate => true;
        public string UpdateText => "Check for updates";
        public bool IsRunning(IKitModule m) => on.Contains(m);
        public void SetEnabled(IKitModule m, bool value) { }
        public void SetAutostart(bool value) { }
        public void SetAutoUpdate(bool value) { }
        public void UpdateClicked() { }
        public void RefreshHub() { }
        public void ShowHub() { }
        public void Exit() { }
        public void ReportProblem(IWin32Window? owner = null) { }
        public void FillBarMenu(ToolStripItemCollection items) { }
        public void FillUpdateMenu(ToolStripItemCollection items) { }
        public void FillOverlayMenu(ToolStripItemCollection items) { }

        public string StatusOf(IKitModule m) => !on.Contains(m) ? m.Status : m.Id switch
        {
            "meter" => "Last fight: 4:12 · 8 players · 41.2k DPS",
            "ansager" => "ready",
            "radar" => "2 cubes in sight · 5 listed · 0 enemies",
            "ping" => "38 ms",
            "chars" => "4 characters · 1 about to go to waste · weekly reset in 2d 14h",
            "party" => "party of 4",
            "combat" => "on",
            "ambush" => "Bloodlust 3/3 · 5.2 s (+1)",
            _ => "on",
        };

        public IReadOnlyList<KitAction> ActionsOf(IKitModule m)
        {
            static KitAction A(string label) => new(label, () => { });
            return m.Id switch
            {
                "meter" => [A("Hide meter"), A("Raid analysis"), A("History & bests")],
                "ansager" => [A("Test callout"), A("Move overlay"), A("Mute")],
                "radar" => [A("Settings"), A("Overlay on/off"), A("Hide nearest cube")],
                "ping" => [A("Lock in place"), A("Reset position")],
                "chars" => [A("Open the checklist"), A("Hide the overlay")],
                "party" => [A("Lock in place"), A("Reset position")],
                "combat" => [A("Lock in place"), A("Show a test")],
                "ambush" => [A("Buffs to watch …"), A("Show a test"), A("Lock in place")],
                _ => [],
            };
        }
    }

    /// <summary>Icon, name, version and what the kit sees of the game. The logo plays the guild's animated logo once
    /// when the window opens, and again on a click on it.</summary>
    private sealed class HeaderPanel : Control
    {
        private readonly IHubHost _kit;
        private readonly Font _title = Theme.Ui(15f, FontStyle.Bold);
        private readonly Font _text = Theme.Ui(9.5f);
        private readonly System.Windows.Forms.Timer _introTimer = new() { Interval = KitStyle.IntroFrameMs / 2 };
        private readonly System.Diagnostics.Stopwatch _introClock = new();
        private int _frame = -1; // frame of the animated logo; -1 = the still logo

        public HeaderPanel(IHubHost kit)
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

/// <summary>One module: icon, name, switch and the ⋯ menu in a row, a short description (all of it on the mouse),
/// the state; while on its action buttons.</summary>
internal sealed class ModuleCard : Panel
{
    /// <summary>The description is cut after this many lines; the whole text is in the tooltip.</summary>
    private const int DescriptionLines = 2;

    private readonly IKitModule _module;
    private readonly IHubHost _kit;
    private readonly PictureBox _icon;
    private readonly Label _name, _description, _status;
    private readonly ToggleSwitch _switch;
    private readonly FlowLayoutPanel _actions;
    private readonly Button _more;
    private readonly ContextMenuStrip _menu = Theme.Menu();
    private readonly ToolTip _tip = new() { InitialDelay = 400, AutoPopDelay = 30_000 };
    private (int Width, string Text) _cut = (-1, "");
    private string _actionKey = "";
    private readonly bool _ready; // WinForms lays out already while the constructor sets Padding

    public ModuleCard(IKitModule module, IHubHost kit)
    {
        _module = module;
        _kit = kit;
        DoubleBuffered = true;
        BackColor = Theme.Panel;
        Padding = new Padding(D(12), D(10), D(12), D(10));
        _icon = new PictureBox { Image = module.Icon, SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(D(36), D(36)), BackColor = Color.Transparent };
        _name = new Label { Text = module.Name, Font = Theme.Ui(11f, FontStyle.Bold), ForeColor = Theme.Text, AutoSize = false, UseMnemonic = false };
        _description = new Label { ForeColor = Theme.Dim, AutoSize = false, UseMnemonic = false };
        _status = new Label { ForeColor = Theme.Faint, AutoSize = false, AutoEllipsis = true, UseMnemonic = false };
        _switch = new ToggleSwitch { Size = new Size(D(46), D(24)) };
        _switch.Toggled += on => _kit.SetEnabled(_module, on);
        _actions = new FlowLayoutPanel { AutoSize = false, WrapContents = true, BackColor = Theme.Panel, Margin = Padding.Empty };
        _more = new Button
        {
            Text = "⋯", FlatStyle = FlatStyle.Flat, BackColor = Theme.Header, ForeColor = Theme.Text, Size = new Size(D(34), D(26)),
            Cursor = Cursors.Hand, UseMnemonic = false,
        };
        foreach (Control c in new Control[] { _icon, _name, _description }) _tip.SetToolTip(c, module.Description);
        _description.FontChanged += (_, _) => _cut = (-1, "");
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

    private int TextLeft => Padding.Left + D(36) + D(12);

    /// <summary>Top of the description: below the name and below the switch, so it can use the whole width.</summary>
    private int DescriptionTop => Padding.Top + Math.Max(_name.Font.Height + D(4), D(2) + _switch.Height + D(4));

    private const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;

    /// <summary>The description as it fits in <see cref="DescriptionLines"/> lines of this width, cut with "…".</summary>
    private string DescriptionText(int width)
    {
        width = Math.Max(D(100), width);
        if (_cut.Width == width) return _cut.Text;
        var font = _description.Font;
        int Height(string s) => TextRenderer.MeasureText(s, font, new Size(width, 0), Wrap).Height;
        var full = _module.Description;
        var max = Height(string.Join("\n", Enumerable.Repeat("X", DescriptionLines)));
        var text = full;
        if (Height(full) > max)
        {
            // the most words that fit together with the "…"
            var words = full.Split(' ');
            int lo = 0, hi = words.Length - 1;
            while (lo < hi)
            {
                var mid = (lo + hi + 1) / 2;
                if (Height(Cut(words, mid)) <= max) lo = mid;
                else hi = mid - 1;
            }
            text = Cut(words, lo);
        }
        _cut = (width, text);
        return text;

        static string Cut(string[] words, int count) => string.Join(' ', words.Take(count)).TrimEnd(' ', ',', ';', ':', '–', '-', '.') + " …";
    }

    private int DescriptionHeight(int width) => TextRenderer.MeasureText(DescriptionText(width), _description.Font,
        new Size(Math.Max(D(100), width), 0), Wrap).Height;

    /// <summary>The height the card needs at this width (the description wraps up to two lines, the buttons may wrap).</summary>
    public int PreferredHeight(int width)
    {
        var text = width - Padding.Right - TextLeft;
        var h = DescriptionTop + DescriptionHeight(text) + D(2) + _status.Font.Height + D(3);
        if (_switch.Checked && _actions.Controls.Count > 0) h += D(6) + ActionsHeight(text);
        return Math.Max(h + Padding.Bottom, Padding.Vertical + D(44));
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
        _more.Location = new Point(_switch.Left - _more.Width - D(8), Padding.Top + D(1));
        _name.SetBounds(left, Padding.Top + D(2), _more.Left - left - D(8), _name.Font.Height + D(4));
        var text = right - left;
        var description = DescriptionText(text);
        if (_description.Text != description) _description.Text = description;
        _description.SetBounds(left, DescriptionTop, text, DescriptionHeight(text));
        _status.SetBounds(left, _description.Bottom + D(2), right - left, _status.Font.Height + D(3));
        var on = _switch.Checked && _actions.Controls.Count > 0;
        _actions.Visible = on;
        if (on) _actions.SetBounds(left, _status.Bottom + D(6), right - left, ActionsHeight(right - left));
    }

    public void RefreshState()
    {
        var on = _kit.IsRunning(_module);
        if (_switch.Checked != on)
        {
            _switch.SetChecked(on);
            PerformLayout();
        }
        var status = _kit.StatusOf(_module);
        if (_status.Text != status) _status.Text = status;
        _status.ForeColor = on ? (_module.Busy ? KitStyle.RedText : Theme.Text) : Theme.Faint;

        var actions = on ? _kit.ActionsOf(_module) : [];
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
                Margin = new Padding(0, 0, D(6), D(6)), Padding = new Padding(D(3), 0, D(3), 0), MinimumSize = new Size(0, D(26)),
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
            _tip.Dispose();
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
