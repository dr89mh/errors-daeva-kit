using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using CubeRadar.Core.Capture;
using DaevaKit.Kit;
using DpsMeter.App;

namespace DaevaKit;

/// <summary>
/// The quick bar: a slim, see-through bar at the top edge of the screen with the logo and one switch per module, like
/// the one in the Shugo app. A click switches a module on or off, the logo opens the kit window, a right-click opens the
/// module's menu. It never takes the focus from the game and can be dragged anywhere. By default it shows only while
/// Aion 2 (or a window of the kit) is in front.
/// </summary>
internal sealed class QuickBar : Form
{
    public const string ModeGame = "game", ModeAlways = "always", ModeOff = "off";

    private static readonly Dictionary<string, string> Labels = new()
    {
        ["meter"] = "DPS", ["ansager"] = "Announcer", ["radar"] = "Radar", ["ping"] = "Ping", ["chars"] = "Chars",
    };

    private readonly KitApp _kit;
    private readonly IKitModule[] _modules;
    private readonly KitSettings _settings;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly Font _font;
    private readonly Font _small;
    private readonly ContextMenuStrip _menu = Theme.Menu();
    private readonly List<(Rectangle Bounds, IKitModule? Module)> _cells = new();
    private Rectangle _logoCell, _pingCell;
    private int _hover = -2; // -1 = logo, 0.. = modules
    private Point? _press;
    private Point _grab;
    private bool _dragging;
    private int _lastPid = -1;
    private bool _lastPidIsGame;

    public QuickBar(KitApp kit, IKitModule[] modules, KitSettings settings)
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
        _small = Theme.Ui(8.5f);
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

    /// <summary>Cells from left to right: logo, one per module, ping.</summary>
    private void Relayout()
    {
        _cells.Clear();
        var h = D(38);
        var x = 0;
        _logoCell = new Rectangle(x, 0, D(44), h);
        x = _logoCell.Right + D(4);
        foreach (var m in _modules)
        {
            var text = TextRenderer.MeasureText(ShortName(m), _font, Size.Empty, TextFormatFlags.NoPadding).Width;
            var w = D(10) + D(18) + D(7) + text + D(12);
            _cells.Add((new Rectangle(x, 0, w, h), m));
            x += w;
        }
        x += D(4);
        _pingCell = new Rectangle(x, 0, D(78), h);
        x = _pingCell.Right + D(4);
        Size = new Size(x, h);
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
        KitStyle.DrawLogo(g, new Rectangle(_logoCell.Left + (_logoCell.Width - logo) / 2 + D(2), (r.Height - logo) / 2, logo, logo));
        using (var sep = new Pen(Theme.Line))
        {
            g.DrawLine(sep, _logoCell.Right + D(2), D(9), _logoCell.Right + D(2), r.Height - D(9));
            g.DrawLine(sep, _pingCell.Left - D(2), D(9), _pingCell.Left - D(2), r.Height - D(9));
        }

        // one switch per module
        for (var i = 0; i < _cells.Count; i++)
        {
            var (cell, m) = _cells[i];
            var on = _kit.IsRunning(m!);
            if (_hover == i) Fill(g, cell);
            var icon = new Rectangle(cell.Left + D(10), (r.Height - D(18)) / 2, D(18), D(18));
            if (on) g.DrawImage(m!.Icon, icon);
            else KitStyle.DrawDimmed(g, m!.Icon, icon);
            var text = new Rectangle(icon.Right + D(7), 0, cell.Right - icon.Right - D(7), r.Height);
            Theme.Str(g, ShortName(m), _font, text, on ? Theme.Text : Theme.Faint, Theme.Left);
            if (on) KitStyle.Glow(g, new Rectangle(cell.Left + D(6), r.Height - D(3), cell.Width - D(12), D(2)));
            if (on && m.Busy)
                using (var dot = new SolidBrush(KitStyle.Red))
                    g.FillEllipse(dot, icon.Right - D(4), icon.Top - D(2), D(6), D(6));
        }

        // ping
        var ms = _kit.Live ? _kit.PingMs : double.NaN;
        var color = !_kit.Connected && _kit.Live ? Theme.Faint
            : double.IsNaN(ms) ? Theme.Dim : ms < 60 ? Theme.Live : ms < 120 ? Theme.Accent : Theme.Danger;
        using (var dot = new SolidBrush(color)) g.FillEllipse(dot, _pingCell.Left + D(10), r.Height / 2 - D(4), D(8), D(8));
        var label = !_kit.Live ? "replay" : !_kit.Connected ? "offline" : double.IsNaN(ms) ? "– ms" : $"{ms:0} ms";
        Theme.Str(g, label, _small, new Rectangle(_pingCell.Left + D(24), 0, _pingCell.Width - D(26), r.Height), Theme.Dim, Theme.Left);
    }

    private void Fill(Graphics g, Rectangle cell)
    {
        using var brush = new SolidBrush(Theme.Hover);
        g.FillRectangle(brush, cell.Left + D(2), D(4), cell.Width - D(4), Height - D(8));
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
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -2;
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
            _settings.BarX = Left;
            _settings.BarY = Top;
            _settings.Save();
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
                if (on)
                {
                    var items = new ToolStripMenuItem().DropDownItems;
                    m.FillMenu(items);
                    if (items.Count > 0) _menu.Items.Add(new ToolStripSeparator());
                    foreach (var item in items.Cast<ToolStripItem>().ToList()) _menu.Items.Add(item);
                }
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

    /// <summary>The saved place, else the middle of the top edge of the main screen.</summary>
    private Point Place()
    {
        var screen = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        var top = new Point(screen.Left + (screen.Width - Width) / 2, screen.Top);
        if (_settings.BarX is not { } x || _settings.BarY is not { } y) return top;
        var p = new Point(x, y);
        return Screen.AllScreens.Any(s => s.Bounds.IntersectsWith(new Rectangle(p, Size))) ? p : top;
    }

    public void ResetPosition()
    {
        _settings.BarX = _settings.BarY = null;
        _settings.Save();
        Location = Place();
    }

    /// <summary>Show or hide by the mode; called every 300 ms.</summary>
    private void Tick()
    {
        var mode = _kit.Live ? _settings.Bar : ModeAlways; // a replay has no game window
        var show = mode switch
        {
            ModeOff => false,
            ModeAlways => true,
            _ => GameOrKitInFront() || _menu.Visible || _dragging,
        };
        if (show && !Visible) Show();
        else if (!show && Visible) Hide();
        if (Visible) Invalidate();
    }

    private bool GameOrKitInFront()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
        if (pid == 0) return false;
        if (pid == Environment.ProcessId) return true;
        if (pid != _lastPid)
        {
            _lastPid = (int)pid;
            try
            {
                using var p = Process.GetProcessById((int)pid);
                _lastPidIsGame = GameProcessLocator.ProcessNames.Contains(p.ProcessName, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                _lastPidIsGame = false;
            }
        }
        return _lastPidIsGame;
    }

    /// <summary>Module states changed: redraw at once.</summary>
    public void UpdateState(bool layout)
    {
        if (layout) Relayout();
        Invalidate();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Relayout();
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _font.Dispose();
            _small.Dispose();
            _menu.Dispose();
        }
        base.Dispose(disposing);
    }
}
