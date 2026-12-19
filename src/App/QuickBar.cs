using System.Drawing;
using System.Windows.Forms;
using DaevaKit.Kit;
using DpsMeter.App;

namespace DaevaKit;

/// <summary>
/// The quick bar: a slim, see-through bar at the top edge of the screen with the logo and one switch per module, like
/// the one in the Shugo app. A click switches a module on or off, the logo opens the kit window, a right-click opens the
/// module's menu. It never takes the focus from the game and can be dragged anywhere. By default it shows only while
/// Aion 2 (or a window of the kit) is in front.
/// </summary>
/// <summary>What the quick bar needs from the kit (the kit itself; a stand-in for the bar's picture).</summary>
internal interface IBarHost
{
    bool Live { get; }
    bool IsRunning(IKitModule m);
    void SetEnabled(IKitModule m, bool on);
    void ShowHub();
    void Exit();
    void ReportProblem(IWin32Window? owner = null);
    void FillBarMenu(ToolStripItemCollection items);
    void FillUpdateMenu(ToolStripItemCollection items);
}

internal sealed class QuickBar : Form
{
    public const string ModeGame = "game", ModeAlways = "always", ModeOff = "off";

    private static readonly Dictionary<string, string> Labels = new()
    {
        ["meter"] = "DPS", ["ansager"] = "Announcer", ["radar"] = "Radar", ["ping"] = "Ping", ["chars"] = "Chars",
        ["party"] = "Party", ["combat"] = "Numbers", ["ambush"] = "Buffs",
        ["cooldowns"] = "CDs",
    };

    private readonly IBarHost _kit;
    private readonly IKitModule[] _modules;
    private readonly KitSettings _settings;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly Font _font;
    private readonly ContextMenuStrip _menu = Theme.Menu();
    /// <summary>Icons only: the module's name while the mouse is on it.</summary>
    private readonly ToolTip _tip = new() { ShowAlways = true, InitialDelay = 250 };
    private readonly List<(Rectangle Bounds, IKitModule? Module)> _cells = new();
    private Rectangle _logoCell;
    private int _hover = -2; // -1 = logo, 0.. = modules
    private Point? _press;
    private Point _grab;
    private bool _dragging;

    public QuickBar(IBarHost kit, IKitModule[] modules, KitSettings settings)
    {
        _kit = kit;
        _modules = modules;
        _settings = settings;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Back;
        Opacity = 0.9;
        DoubleBuffered = true;
        Text = "Errors Daeva Kit – quick bar";
        _font = Theme.Ui(9.5f, FontStyle.Bold);
        Relayout();
        Location = Place();
        _timer = new System.Windows.Forms.Timer { Interval = 300 };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    private int D(int px) => (int)Math.Round(px * DeviceDpi / 96f);

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Theme.WS_EX_TOOLWINDOW | Theme.WS_EX_NOACTIVATE | Theme.WS_EX_TOPMOST;
            return cp;
        }
    }

    // ----- layout and drawing -----------------------------------------------------------------------------------------

    private bool Vertical => _settings.BarVertical;

    /// <summary>Cells from left to right (upright: from top to bottom): logo, one per module (the ping has its own box: the
    /// ping module).</summary>
    private void Relayout()
    {
        _cells.Clear();
        // icons only: a square cell per module; else the icon and the name
        int CellWidth(IKitModule m) => _settings.BarIconsOnly
            ? D(40)
            : D(10) + D(18) + D(7) + TextRenderer.MeasureText(ShortName(m), _font, Size.Empty, TextFormatFlags.NoPadding).Width + D(12);
        if (Vertical)
        {
            // one below the other, all as wide as the widest
            var w = Math.Max(D(44), _modules.Select(CellWidth).DefaultIfEmpty(0).Max());
            var rowH = D(36);
            _logoCell = new Rectangle(0, 0, w, D(42));
            var y = _logoCell.Bottom + D(4);
            foreach (var m in _modules)
            {
                _cells.Add((new Rectangle(0, y, w, rowH), m));
                y += rowH;
            }
            Size = new Size(w, y + D(4));
        }
        else
        {
            var h = D(38);
            var x = 0;
            _logoCell = new Rectangle(x, 0, D(44), h);
            x = _logoCell.Right + D(4);
            foreach (var m in _modules)
            {
                var w = CellWidth(m);
                _cells.Add((new Rectangle(x, 0, w, h), m));
                x += w;
            }
            Size = new Size(x + D(4), h);
        }
        using var path = Theme.Rounded(new RectangleF(0, 0, Width, Height), D(9));
        Region = new Region(path);
    }

    private static string ShortName(IKitModule m) => Labels.TryGetValue(m.Id, out var l) ? l : m.Name;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Setup(g);
        var r = ClientRectangle;
        using (var pen = new Pen(Theme.Line))
        using (var path = Theme.Rounded(new RectangleF(0.5f, 0.5f, r.Width - 1.5f, r.Height - 1.5f), D(9)))
            g.DrawPath(pen, path);

        // logo
        if (_hover == -1) Fill(g, _logoCell);
        var logo = D(30);
        KitStyle.DrawLogo(g, new Rectangle(_logoCell.Left + (_logoCell.Width - logo) / 2 + (Vertical ? 0 : D(2)),
            _logoCell.Top + (_logoCell.Height - logo) / 2, logo, logo));
        using (var sep = new Pen(Theme.Line))
        {
            if (Vertical) g.DrawLine(sep, D(9), _logoCell.Bottom + D(2), r.Width - D(9), _logoCell.Bottom + D(2));
            else g.DrawLine(sep, _logoCell.Right + D(2), D(9), _logoCell.Right + D(2), r.Height - D(9));
        }

        // one switch per module
        for (var i = 0; i < _cells.Count; i++)
        {
            var (cell, m) = _cells[i];
            var on = _kit.IsRunning(m!);
            if (_hover == i) Fill(g, cell);
            var size = _settings.BarIconsOnly ? D(22) : D(18);
            var top = cell.Top + (cell.Height - size) / 2;
            var icon = _settings.BarIconsOnly
                ? new Rectangle(cell.Left + (cell.Width - size) / 2, top, size, size)
                : new Rectangle(cell.Left + D(10), top, size, size);
            if (on) g.DrawImage(m!.Icon, icon);
            else KitStyle.DrawDimmed(g, m!.Icon, icon);
            if (!_settings.BarIconsOnly)
            {
                var text = new Rectangle(icon.Right + D(7), cell.Top, cell.Right - icon.Right - D(7), cell.Height);
                Theme.Str(g, ShortName(m), _font, text, on ? Theme.Text : Theme.Faint, Theme.Left);
            }
            // on: a red line under it (upright: at its left)
            if (on && Vertical) KitStyle.Glow(g, new Rectangle(D(1), cell.Top + D(6), D(2), cell.Height - D(12)), vertical: true);
            else if (on) KitStyle.Glow(g, new Rectangle(cell.Left + D(6), r.Height - D(3), cell.Width - D(12), D(2)));
            if (on && m.Busy)
                using (var dot = new SolidBrush(KitStyle.Red))
                    g.FillEllipse(dot, icon.Right - D(4), icon.Top - D(2), D(6), D(6));
        }
    }

    private void Fill(Graphics g, Rectangle cell)
    {
        using var brush = new SolidBrush(Theme.Hover);
        if (Vertical) g.FillRectangle(brush, D(4), cell.Top + D(2), cell.Width - D(8), cell.Height - D(4));
        else g.FillRectangle(brush, cell.Left + D(2), D(4), cell.Width - D(4), Height - D(8));
    }

    // ----- mouse ------------------------------------------------------------------------------------------------------

    private int HitTest(Point p)
    {
        if (_logoCell.Contains(p)) return -1;
        for (var i = 0; i < _cells.Count; i++)
            if (_cells[i].Bounds.Contains(p)) return i;
        return -2;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_press is { } start && e.Button == MouseButtons.Left)
        {
            if (!_dragging && (Math.Abs(e.X - start.X) > D(4) || Math.Abs(e.Y - start.Y) > D(4))) _dragging = true;
            if (_dragging) Location = new Point(Cursor.Position.X - _grab.X, Cursor.Position.Y - _grab.Y);
            return;
        }
        var hover = HitTest(e.Location);
        if (hover == _hover) return;
        _hover = hover;
        Cursor = hover >= -1 ? Cursors.Hand : Cursors.Default;
        Invalidate();
        // icons only: the name under the icon
        // the name under the icon (upright: beside it)
        Point TipAt(Rectangle cell) => Vertical ? new Point(Width + D(4), cell.Top + D(6)) : new Point(cell.Left, Height + D(4));
        if (_settings.BarIconsOnly && hover >= 0 && _cells[hover].Module is { } m)
            _tip.Show(m.Name + (_kit.IsRunning(m) ? "" : " (off)"), this, TipAt(_cells[hover].Bounds), 2500);
        else if (_settings.BarIconsOnly && hover == -1) _tip.Show("Errors Daeva Kit", this, TipAt(_logoCell), 2500);
        else _tip.Hide(this);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -2;
        _tip.Hide(this);
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        _press = e.Location;
        _grab = e.Location;
        _dragging = false;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var dragged = _dragging;
        _press = null;
        _dragging = false;
        if (dragged)
        {
            SavePosition();
            return;
        }
        var hit = HitTest(e.Location);
        if (e.Button == MouseButtons.Left)
        {
            if (hit == -1) _kit.ShowHub();
            else if (hit >= 0 && _cells[hit].Module is { } m) _kit.SetEnabled(m, !_kit.IsRunning(m));
        }
        else if (e.Button == MouseButtons.Right)
        {
            _menu.Items.Clear();
            if (hit >= 0 && _cells[hit].Module is { } m)
            {
                var on = _kit.IsRunning(m);
                _menu.Items.Add(new ToolStripMenuItem(m.Name) { Enabled = false });
                _menu.Items.Add(new ToolStripMenuItem(on ? "Switch off" : "Switch on", null, (_, _) => _kit.SetEnabled(m, !on)));
                // the module's settings, also while it is off
                var items = new ToolStripMenuItem().DropDownItems;
                m.FillMenu(items);
                if (items.Count > 0) _menu.Items.Add(new ToolStripSeparator());
                foreach (var item in items.Cast<ToolStripItem>().ToList()) _menu.Items.Add(item);
            }
            else
            {
                _menu.Items.Add(new ToolStripMenuItem("Open the Daeva Kit", null, (_, _) => _kit.ShowHub()));
                _menu.Items.Add(new ToolStripSeparator());
                _kit.FillBarMenu(_menu.Items);
                _menu.Items.Add(new ToolStripSeparator());
                _kit.FillUpdateMenu(_menu.Items);
                _menu.Items.Add(new ToolStripMenuItem("Report a problem …", null, (_, _) => _kit.ReportProblem()));
                _menu.Items.Add(new ToolStripSeparator());
                _menu.Items.Add(new ToolStripMenuItem("Exit the kit", null, (_, _) => _kit.Exit()));
            }
            foreach (var item in _menu.Items.OfType<ToolStripMenuItem>().Where(i => i.HasDropDownItems))
                item.DropDown.Renderer = _menu.Renderer;
            _menu.Show(this, e.Location);
        }
        Invalidate();
    }

    // ----- place and visibility ---------------------------------------------------------------------------------------

    /// <summary>The saved place, else the middle of the top edge of the main screen (upright: of the left edge).</summary>
    private Point Place()
    {
        var home = Home();
        if (_settings.BarX is not { } x || _settings.BarY is not { } y) return home;
        var p = new Point(x, y);
        return Screen.AllScreens.Any(s => s.Bounds.IntersectsWith(new Rectangle(p, Size))) ? p : home;
    }

    public void ResetPosition()
    {
        _settings.BarX = _settings.BarY = null;
        _settings.Save();
        Location = Place();
    }

    /// <summary>Top middle of the main screen (upright: middle of its left edge).</summary>
    public Point Home()
    {
        var screen = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        return Vertical
            ? new Point(screen.Left, screen.Top + (screen.Height - Height) / 2)
            : new Point(screen.Left + (screen.Width - Width) / 2, screen.Top);
    }

    public void SavePosition()
    {
        _settings.BarX = Left;
        _settings.BarY = Top;
        _settings.Save();
    }

    /// <summary>Show or hide by the mode; called every 300 ms.</summary>
    private void Tick()
    {
        var mode = _kit.Live ? _settings.Bar : ModeAlways; // a replay has no game window
        var show = mode switch
        {
            ModeOff => false,
            ModeAlways => true,
            _ => GameFront.GameOrKitInFront() || _menu.Visible || _dragging,
        };
        if (KitOverlays.Hidden && !_menu.Visible && !_dragging) show = false; // a game menu is open
        if (show && !Visible) Show();
        else if (!show && Visible) Hide();
        if (Visible) Invalidate();
    }

    /// <summary>Icons only or with names: new width, the bar stays where it is (in the middle when it has no place of its
    /// own).</summary>
    public void ApplyLayout(bool turned = false)
    {
        var middle = Left + Width / 2;
        Relayout();
        // turned upright or back: to its home place, unless it has a place of its own on a screen
        if (turned) Location = Place();
        else if (_settings.BarX is null && !Vertical) Location = new Point(middle - Width / 2, Top);
        else if (_settings.BarX is null) Location = Home();
        Invalidate();
    }

    /// <summary>Module states changed: redraw at once.</summary>
    public void UpdateState(bool layout)
    {
        if (layout) Relayout();
        Invalidate();
    }

    /// <summary>The bar as a picture without showing it (development: <c>DaevaKit bar-preview &lt;png&gt; [--upright]
    /// [--icons]</c>), every other module on.</summary>
    public static int Picture(string png, bool upright, bool icons)
    {
        var settings = new KitSettings { BarVertical = upright, BarIconsOnly = icons };
        var modules = KitApp.PreviewModules(settings);
        var host = new PictureHost(modules.Where((_, i) => i % 2 == 0).ToHashSet());
        using var bar = new QuickBar(host, modules, settings);
        _ = bar.Handle;
        using var bmp = new Bitmap(bar.Width, bar.Height);
        bar.DrawToBitmap(bmp, new Rectangle(Point.Empty, bar.Size));
        bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
        Console.WriteLine($"picture: {png} ({bar.Width}x{bar.Height})");
        return 0;
    }

    private sealed class PictureHost(HashSet<IKitModule> on) : IBarHost
    {
        public bool Live => false;
        public bool IsRunning(IKitModule m) => on.Contains(m);
        public void SetEnabled(IKitModule m, bool value) { }
        public void ShowHub() { }
        public void Exit() { }
        public void ReportProblem(IWin32Window? owner = null) { }
        public void FillBarMenu(ToolStripItemCollection items) { }
        public void FillUpdateMenu(ToolStripItemCollection items) { }
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Relayout();
    }


    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _font.Dispose();
            _menu.Dispose();
            _tip.Dispose();
        }
        base.Dispose(disposing);
    }
}
