using System.Drawing;
using System.Windows.Forms;
using DaevaKit.Kit;
using DpsMeter.App;
using SharpPcap;

namespace DaevaKit;

/// <summary>
/// A small always-on-top box with the round trip to the game server. The kit measures it anyway (the answer to the
/// client's ping every 10 s), so this module only shows it. Only meaningful live on the PC the game runs on.
/// </summary>
internal sealed class PingModule(KitSettings settings) : IKitModule
{
    private IKitHost? _host;
    private PingOverlay? _overlay;

    public string Id => "ping";

    public string Name => "Ping";

    public string Description => "A small box with your ping to the game server, always on top. Drag it with the mouse, lock it in place via ⋯.";

    public Image Icon { get; } = DrawIcon();

    public bool Running => _overlay is not null;

    public bool Busy => false;

    public string Status
    {
        get
        {
            if (_host is null || _overlay is null) return "off";
            if (!_host.Live) return "no ping in a replay";
            var ms = _host.PingMs;
            return double.IsNaN(ms) ? "waiting for the game" : $"{ms:0} ms";
        }
    }

    public IReadOnlyList<KitAction> Actions => _overlay is { } o
        ?
        [
            new(settings.PingLocked ? "Unlock" : "Lock in place", ToggleLock),
            new("Reset position", o.ResetPosition),
        ]
        : [];

    public void Start(IKitHost host)
    {
        if (_overlay is not null) return;
        _host = host;
        _overlay = new PingOverlay(host, settings);
        var o = _overlay;
        KitOverlays.Register(new KitOverlay { Id = "ping", Name = "Ping", Form = o, Home = o.Home, Save = o.SavePosition });
        _overlay.Show();
    }

    public void Stop()
    {
        var o = _overlay;
        _overlay = null;
        if (o is null) return;
        o.SavePosition();
        o.Close();
        o.Dispose();
    }

    public void OnPacket(RawCapture raw, string iface, string? desc)
    {
        // the kit measures the ping itself
    }

    public void FillMenu(ToolStripItemCollection items)
    {
        items.Clear();
        items.Add(new ToolStripMenuItem("Locked in place (click-through)", null,
            (_, _) => ToggleLock()) { Checked = settings.PingLocked });
        items.Add(new ToolStripMenuItem("Reset position", null, (_, _) =>
        {
            if (_overlay is { } o) o.ResetPosition();
            else
            {
                settings.PingX = settings.PingY = null;
                settings.Save();
            }
        }));
    }

    private void ToggleLock()
    {
        settings.PingLocked = !settings.PingLocked;
        settings.Save();
        _overlay?.ApplyLock();
    }

    private static Bitmap DrawIcon()
    {
        var b = new Bitmap(48, 48);
        using var g = Graphics.FromImage(b);
        Theme.Setup(g);
        using var back = new SolidBrush(Theme.Header);
        using (var path = Theme.Rounded(new RectangleF(1, 1, 46, 46), 10)) g.FillPath(back, path);
        // signal bars
        var heights = new[] { 10, 17, 24, 31 };
        for (var i = 0; i < heights.Length; i++)
        {
            using var brush = new SolidBrush(i < 3 ? Theme.Live : Theme.Faint);
            g.FillRectangle(brush, 9 + i * 8, 39 - heights[i], 6, heights[i]);
        }
        return b;
    }
}

/// <summary>The ping box: borderless, on top, never takes the focus away from the game.</summary>
internal sealed class PingOverlay : Form
{
    private readonly IKitHost _host;
    private readonly KitSettings _settings;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly Font _font = Theme.Ui(11f, FontStyle.Bold);
    private readonly Font _small = Theme.Ui(8f);

    public PingOverlay(IKitHost host, KitSettings settings)
    {
        _host = host;
        _settings = settings;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Back;
        Opacity = 0.9;
        DoubleBuffered = true;
        Size = new Size(112, 30);
        Location = Place();
        _timer = new System.Windows.Forms.Timer { Interval = 1000 };
        _timer.Tick += (_, _) => Invalidate();
        _timer.Start();
    }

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

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyLock();
    }

    public void ApplyLock()
    {
        if (IsHandleCreated) Theme.ClickThrough(Handle, _settings.PingLocked);
        Invalidate();
    }

    private Point Place()
    {
        var p = _settings.PingX is { } x && _settings.PingY is { } y ? new Point(x, y) : Home();
        // back on a screen if that one is gone
        return Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(new Rectangle(p, Size))) ? p : Home();
    }

    /// <summary>Top right of the main screen.</summary>
    public Point Home()
    {
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        return new Point(area.Right - Width - 24, area.Top + 24);
    }

    public void ResetPosition()
    {
        _settings.PingX = _settings.PingY = null;
        Location = Place();
        SavePosition();
    }

    public void SavePosition()
    {
        if (_settings.PingX == Left && _settings.PingY == Top) return;
        if (_settings.PingX is null && Location == Place()) return; // still the default place
        _settings.PingX = Left;
        _settings.PingY = Top;
        _settings.Save();
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == Theme.WM_NCHITTEST && (int)m.Result == Theme.HTCLIENT && !_settings.PingLocked)
            m.Result = Theme.HTCAPTION; // drag anywhere
    }

    protected override void OnMove(EventArgs e)
    {
        base.OnMove(e);
        Invalidate();
    }

    protected override void OnResizeEnd(EventArgs e)
    {
        base.OnResizeEnd(e);
        SavePosition();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Setup(g);
        var r = ClientRectangle;
        using (var pen = new Pen(_settings.PingLocked ? Theme.Line : Theme.Accent)) g.DrawRectangle(pen, 0, 0, r.Width - 1, r.Height - 1);
        var ms = _host.Live ? _host.PingMs : double.NaN;
        var color = double.IsNaN(ms) ? Theme.Faint : ms < 60 ? Theme.Live : ms < 120 ? Theme.Accent : Theme.Danger;
        using (var dot = new SolidBrush(color)) g.FillEllipse(dot, 9, r.Height / 2 - 4, 8, 8);
        Theme.Str(g, "Ping", _small, new Rectangle(22, 0, 34, r.Height), Theme.Dim, Theme.Left);
        Theme.Str(g, double.IsNaN(ms) ? "–" : $"{ms:0} ms", _font, new Rectangle(52, 0, r.Width - 58, r.Height), Theme.Text, Theme.Right);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _font.Dispose();
            _small.Dispose();
        }
        base.Dispose(disposing);
    }
}
