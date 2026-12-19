using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Media;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using CubeRadar.Core.Audio;
using DaevaKit.Kit;
using DpsMeter.App;
using DpsMeter.Meter;
using SharpPcap;

namespace DaevaKit;

/// <summary>A skill the user picked for a cooldown icon (saved per class in the kit's settings).</summary>
internal sealed class CooldownWatch
{
    /// <summary>The skill family (Ambush 13060000).</summary>
    public uint Family { get; set; }
    public string Name { get; set; } = "";
    /// <summary>A sound when the skill is usable again (its style, volume and how early: the module's menu).</summary>
    public bool Sound { get; set; }
    /// <summary>The icon's place on the screen (null: in the row the kit lays out).</summary>
    public int? X { get; set; }
    public int? Y { get; set; }

    public CooldownWatch Copy() => (CooldownWatch)MemberwiseClone();
}

/// <summary>
/// Skill cooldowns: one icon per skill the user picked for the class played, each its own small overlay to place
/// anywhere, with the time until the skill is back (a dark sweep and a countdown) and its uses left for skills with
/// several ("consecutive uses", Ambush 3), and a sound when a skill is usable again if the user wants one. The game sends
/// the cooldown and the uses with every cast (<see cref="CooldownTracker"/>), so the times are the game's own, with the
/// character's cooldown reduction. It only shows: the user presses the skills.
/// </summary>
internal sealed class CooldownsModule(KitSettings settings, CooldownTracker tracker) : IKitModule
{
    private IKitHost? _host;
    private CooldownBoard? _board;
    private CooldownsForm? _form;

    public string Id => "cooldowns";

    public string Name => "Skill cooldowns";

    public string Description =>
        "An icon for every skill you pick, each placed where you like, with the time until it is back and the uses left " +
        "(Ambush 3), as the game sends them. A sound when a skill is ready again, if you like.";

    public Image Icon { get; } = DrawIcon();

    public bool Running => _board is not null;

    public bool Busy => false;

    /// <summary>The class played: from the character record, else from the own skills.</summary>
    private int Class => _host?.Character is { Class: > 0 } c ? c.Class : tracker.Class;

    public string Status
    {
        get
        {
            if (_host is null || _board is null) return "off";
            var cls = Class;
            if (cls == 0) return "waiting for your character";
            var watches = Watches(cls);
            if (watches.Count == 0) return $"no skills picked for {BuffAlertsForm.ClassName(cls)} · Skills to track …";
            var now = _host.Now();
            var cooling = watches.Select(w => (w, v: tracker.View(w.Family, now))).Where(x => !x.v.Full).ToList();
            if (cooling.Count == 0) return $"{watches.Count} skill{(watches.Count == 1 ? "" : "s")} · all ready";
            var (first, v) = cooling.MinBy(x => x.v.RemainMs);
            return $"{watches.Count} skills · {first.Name} {(v.Uses > 1 ? $"{v.Charges}/{v.Uses} " : "")}" +
                   $"· {CooldownPainter.Countdown(v.RemainMs)} s";
        }
    }

    public IReadOnlyList<KitAction> Actions => _board is { } b
        ?
        [
            new("Skills to track …", OpenForm),
            new("Show a test", b.Demo),
            new(settings.CooldownLocked ? "Unlock" : "Lock in place", ToggleLock),
        ]
        : [];

    /// <summary>The skills with an icon for a class (what the user picked; none until then).</summary>
    public List<CooldownWatch> Watches(int cls) =>
        settings.CooldownWatches is { } all && all.TryGetValue(cls, out var list) ? list : [];

    public void Start(IKitHost host)
    {
        if (_board is not null) return;
        _host = host;
        _board = new CooldownBoard(host, settings, tracker, () => Class, Watches, FillMenu);
    }

    public void Stop()
    {
        _form?.Close();
        var b = _board;
        _board = null;
        b?.Dispose();
        if (_host?.Live == true && tracker.TakeSeenChanged()) tracker.SaveSeen(KitPaths.CooldownsSeen);
    }

    public void OnPacket(RawCapture raw, string iface, string? desc)
    {
        // the kit reads the own presses itself (CooldownTracker), also while the icons are off
    }

    private void OpenForm()
    {
        if (_form is { IsDisposed: false })
        {
            _form.Activate();
            return;
        }
        _form = new CooldownsForm(settings, tracker, Class, () => _board?.Changed());
        _form.FormClosed += (_, _) => _form = null;
        _form.Show();
    }

    public void FillMenu(ToolStripItemCollection items)
    {
        items.Clear();
        items.Add(new ToolStripMenuItem("Skills to track …", null, (_, _) => OpenForm()));
        items.Add(new ToolStripSeparator());
        var size = new ToolStripMenuItem("Icon size");
        foreach (var (label, px) in new[] { ("Small", 40), ("Medium", 52), ("Large", 64), ("Huge", 80) })
            size.DropDownItems.Add(new ToolStripMenuItem($"{label} ({px} px)", null, (_, _) =>
            {
                settings.CooldownSize = px;
                settings.Save();
                _board?.Changed();
            }) { Checked = settings.CooldownSize == px });
        items.Add(size);
        items.Add(new ToolStripMenuItem("Only in fights (and 30 s after)", null, (_, _) =>
        {
            settings.CooldownOnlyFights = !settings.CooldownOnlyFights;
            settings.Save();
        }) { Checked = settings.CooldownOnlyFights });
        items.Add(new ToolStripMenuItem("Hide an icon while its skill is ready", null, (_, _) =>
        {
            settings.CooldownHideReady = !settings.CooldownHideReady;
            settings.Save();
        }) { Checked = settings.CooldownHideReady });
        items.Add(new ToolStripSeparator());
        // the sound when a skill is usable again: which skills, in the list; here how it sounds and how early
        var style = new ToolStripMenuItem("Ready sound") { ToolTipText = "Which skills sound: Skills to track …" };
        var current = KitSounds.Known(settings.CooldownSoundStyle, CooldownSound.DefaultStyle);
        foreach (var st in KitSounds.Styles)
            style.DropDownItems.Add(new ToolStripMenuItem(st.Name, null, (_, _) =>
            {
                settings.CooldownSoundStyle = st.Id;
                settings.Save();
                CooldownSound.Play(settings);
            }) { Checked = current == st.Id });
        style.DropDownItems.Add(new ToolStripSeparator());
        foreach (var pct in new[] { 30, 60, 100 })
            style.DropDownItems.Add(new ToolStripMenuItem($"Volume {pct} %", null, (_, _) =>
            {
                settings.CooldownVolume = pct;
                settings.Save();
                CooldownSound.Play(settings);
            }) { Checked = settings.CooldownVolume == pct });
        style.DropDownItems.Add(new ToolStripSeparator());
        foreach (var (label, ms) in new[] { ("When the skill is back", 0), ("0.5 s before", 500), ("1 s before", 1_000), ("2 s before", 2_000) })
            style.DropDownItems.Add(new ToolStripMenuItem(label, null, (_, _) =>
            {
                settings.CooldownSoundLeadMs = ms;
                settings.Save();
            }) { Checked = settings.CooldownSoundLeadMs == ms });
        items.Add(style);
        items.Add(new ToolStripSeparator());
        if (_board is { } b) items.Add(new ToolStripMenuItem("Show a test", null, (_, _) => b.Demo()));
        items.Add(new ToolStripMenuItem("Locked in place (click-through)", null, (_, _) => ToggleLock()) { Checked = settings.CooldownLocked });
        items.Add(new ToolStripMenuItem("Put the icons back in a row", null, (_, _) =>
        {
            foreach (var w in settings.CooldownWatches?.Values.SelectMany(l => l) ?? []) w.X = w.Y = null;
            settings.Save();
            _board?.Changed();
        }));
    }

    private void ToggleLock()
    {
        settings.CooldownLocked = !settings.CooldownLocked;
        settings.Save();
        _board?.Changed();
    }

    private static Bitmap DrawIcon()
    {
        var b = new Bitmap(48, 48);
        using var g = Graphics.FromImage(b);
        Theme.Setup(g);
        using var back = new SolidBrush(Theme.Header);
        using (var path = Theme.Rounded(new RectangleF(1, 1, 46, 46), 10)) g.FillPath(back, path);
        // a skill tile with the cooldown sweep and a charge
        var tile = new RectangleF(9, 9, 30, 30);
        using (var face = new SolidBrush(Theme.Line))
        using (var path = Theme.Rounded(tile, 5))
            g.FillPath(face, path);
        using (var clip = Theme.Rounded(tile, 5))
        {
            g.SetClip(clip);
            using var dark = new SolidBrush(Color.FromArgb(200, 10, 12, 16));
            g.FillPie(dark, -2, -2, 52, 52, -90, 250);
            g.ResetClip();
        }
        using var ring = new Pen(KitStyle.Red, 2.5f);
        g.DrawArc(ring, 7, 7, 34, 34, -90 + 250, 110);
        using var dot = new SolidBrush(Theme.Accent);
        g.FillEllipse(dot, 31, 31, 11, 11);
        return b;
    }
}

/// <summary>The icons of the class played: one window per picked skill, kept in step with the settings and the class.
/// One timer for all of them (UI thread).</summary>
internal sealed class CooldownBoard : IDisposable
{
    private const long FightMs = 30_000;
    private const long DemoMs = 12_000;
    private const long FlashMs = 600;

    private readonly IKitHost _host;
    private readonly KitSettings _settings;
    private readonly CooldownTracker _tracker;
    private readonly Func<int> _class;
    private readonly Func<int, List<CooldownWatch>> _watches;
    private readonly Action<ToolStripItemCollection> _fillMenu;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly SkillIcons _icons = new(enabled: true);
    private readonly Dictionary<uint, CooldownIcon> _shown = new();
    private readonly Dictionary<uint, (bool Ready, long Since)> _flash = new();
    /// <summary>Skills whose last use is gone: the ready sound is still to come.</summary>
    private readonly HashSet<uint> _armed = new();
    private CooldownPainter _paint;
    private int _cls = -1;
    private bool _dirty = true;
    private long? _demoStart;
    private int _saveTicks;

    public CooldownBoard(IKitHost host, KitSettings settings, CooldownTracker tracker, Func<int> cls,
        Func<int, List<CooldownWatch>> watches, Action<ToolStripItemCollection> fillMenu)
    {
        _host = host;
        _settings = settings;
        _tracker = tracker;
        _class = cls;
        _watches = watches;
        _fillMenu = fillMenu;
        _paint = new CooldownPainter(Size());
        _icons.IconReady += () => _dirty = true;
        _timer = new System.Windows.Forms.Timer { Interval = 50 };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    private static float Dpi => (Screen.PrimaryScreen is null ? 96 : DpiOf()) / 96f;

    private static int DpiOf()
    {
        using var g = Graphics.FromHwnd(IntPtr.Zero);
        return (int)g.DpiX;
    }

    private int Size() => (int)Math.Round(Math.Clamp(_settings.CooldownSize, 32, 128) * Dpi);

    /// <summary>The settings changed (skills, uses, cooldowns, size, lock): build again on the next tick.</summary>
    public void Changed() => _dirty = true;

    /// <summary>Twelve seconds of made-up cooldowns on the icons picked: to place them without the game.</summary>
    public void Demo()
    {
        _demoStart = Environment.TickCount64;
        _dirty = true;
    }

    private long? DemoElapsed() => _demoStart is { } s && Environment.TickCount64 - s is var e && e < DemoMs ? e : null;

    private void Sync()
    {
        var cls = _class();
        var watches = cls == 0 ? [] : _watches(cls);
        if (_paint.Size != Size())
        {
            _paint.Dispose();
            _paint = new CooldownPainter(Size());
            foreach (var icon in _shown.Values) icon.SetIconSize(_paint.Window);
        }
        foreach (var family in _shown.Keys.Where(f => watches.All(w => w.Family != f)).ToList())
        {
            _shown[family].Close();
            _shown[family].Dispose();
            _shown.Remove(family);
        }
        for (var i = 0; i < watches.Count; i++)
        {
            var w = watches[i];
            var index = i;
            if (!_shown.TryGetValue(w.Family, out var icon))
            {
                icon = new CooldownIcon(_settings, w, _paint.Window, () => HomeOf(index, watches.Count), _fillMenu);
                _shown[w.Family] = icon;
                KitOverlays.Register(new KitOverlay
                {
                    Id = $"cd-{w.Family}", Name = $"Cooldown: {w.Name}", Form = icon, Home = () => HomeOf(index, watches.Count),
                    Save = icon.SavePosition, HidesItself = true,
                });
            }
            icon.Watch = w;
            icon.Home = () => HomeOf(index, watches.Count);
            icon.PutInPlace();
            icon.ApplyLock();
        }
        _cls = cls;
        _dirty = false;
    }

    /// <summary>The row the kit lays out: in the middle, a bit below the character (over the skill bar).</summary>
    private Point HomeOf(int index, int count)
    {
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        var step = _paint.Window.Width + (int)(4 * Dpi);
        var left = area.X + area.Width / 2 - step * count / 2;
        return new Point(left + index * step, area.Y + area.Height * 7 / 10);
    }

    private void Tick()
    {
        if (_dirty || _class() != _cls) Sync();
        var now = _host.Now();
        var demo = DemoElapsed();
        var unlocked = !_settings.CooldownLocked;
        var overGame = !_host.Live || GameFront.GameOrKitInFront() && !KitOverlays.Hidden;
        var states = _shown.ToDictionary(kv => kv.Key, kv => demo is { } t
            ? DemoState(kv.Value.Watch, _tracker.View(kv.Key, now).Uses, t)
            : _tracker.View(kv.Key, now));
        var last = _tracker.LastCastMs;
        var fight = !_settings.CooldownOnlyFights || last > 0 && now - last < FightMs || states.Values.Any(v => !v.Full);
        foreach (var (family, icon) in _shown)
        {
            var v = states[family];
            // a short glow when a use comes back
            var ready = v.Charges > 0;
            var tick = Environment.TickCount64;
            if (!_flash.TryGetValue(family, out var f) || f.Ready != ready) _flash[family] = f = (ready, ready && v.Known ? tick : 0);
            Sound(family, icon.Watch, v, demo is not null);
            var flash = f.Since > 0 && tick - f.Since < FlashMs ? 1 - (tick - f.Since) / (double)FlashMs : 0;
            var show = demo is not null || icon.Busy ||
                       overGame && (unlocked || fight && !(_settings.CooldownHideReady && v.Full && flash == 0));
            if (!show)
            {
                if (icon.Visible) icon.Hide();
                continue;
            }
            if (!icon.Visible) icon.Show();
            icon.Draw(_paint, _icons.Get(_tracker.CodeOf(family) is > 0 and var code ? code : family), v, unlocked, flash);
        }
        // the cooldowns learned, now and then into their file (also when the kit is killed)
        if (++_saveTicks >= 1_200)
        {
            _saveTicks = 0;
            if (_host.Live && _tracker.TakeSeenChanged()) _tracker.SaveSeen(KitPaths.CooldownsSeen);
        }
    }

    /// <summary>The ready sound: once when the last use is gone and one comes back (or the time picked before that).
    /// Not for the test, and not for a skill the kit has not seen used.</summary>
    private void Sound(uint family, CooldownWatch w, CooldownState v, bool demo)
    {
        if (!v.Known || demo || !w.Sound)
        {
            _armed.Remove(family);
            return;
        }
        var lead = Math.Clamp(_settings.CooldownSoundLeadMs, 0, 5_000);
        if (v.Charges == 0 && v.RemainMs > lead)
        {
            _armed.Add(family);
            return;
        }
        if (_armed.Remove(family)) CooldownSound.Play(_settings);
    }

    /// <summary>The test: every icon runs a made-up cooldown of 4 to 10 s, skills with several uses lose two.</summary>
    private static CooldownState DemoState(CooldownWatch w, int uses, long t)
    {
        var cd = 4_000 + (long)(w.Family / 10_000 % 7) * 1_000;
        var remain = Math.Max(0, cd - t % (cd + 1_500));
        var charges = remain > 0 ? Math.Max(0, uses - 2) : uses;
        return new CooldownState(charges, uses, remain, cd, true);
    }

    public void Dispose()
    {
        _timer.Dispose();
        foreach (var icon in _shown.Values)
        {
            icon.SavePosition();
            icon.Close();
            icon.Dispose();
        }
        _shown.Clear();
        _icons.Dispose();
        _paint.Dispose();
    }
}

/// <summary>One skill's icon: borderless, on top, never takes the focus, drawn with per-pixel alpha (round corners, a soft
/// shadow). Drag it while unlocked; right click: the module's menu.</summary>
internal sealed class CooldownIcon : Form
{
    private readonly KitSettings _settings;
    private readonly Action<ToolStripItemCollection> _fillMenu;
    private readonly ContextMenuStrip _menu = Theme.Menu();
    private Bitmap? _bmp;
    private Point? _press;
    private Point _grab;
    private bool _dragging;

    public CooldownIcon(KitSettings settings, CooldownWatch watch, Size size, Func<Point> home, Action<ToolStripItemCollection> fillMenu)
    {
        _settings = settings;
        _fillMenu = fillMenu;
        Watch = watch;
        Home = home;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Text = "Errors Daeva Kit – cooldown " + watch.Name;
        Size = size;
        Location = Place();
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public CooldownWatch Watch { get; set; }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<Point> Home { get; set; }

    /// <summary>Being dragged or its menu is open: stays visible.</summary>
    public bool Busy => _dragging || _menu.Visible;

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Theme.WS_EX_LAYERED | Theme.WS_EX_TOOLWINDOW | Theme.WS_EX_NOACTIVATE | Theme.WS_EX_TOPMOST;
            if (_settings?.CooldownLocked == true) cp.ExStyle |= Theme.WS_EX_TRANSPARENT;
            return cp;
        }
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        // the picture comes with UpdateLayeredWindow
    }

    protected override void OnPaint(PaintEventArgs e)
    {
    }

    public void ApplyLock()
    {
        if (IsHandleCreated) Theme.ClickThrough(Handle, _settings.CooldownLocked);
    }

    public void SetIconSize(Size size)
    {
        Size = size;
        _bmp?.Dispose();
        _bmp = null;
    }

    private Point Place()
    {
        var p = Watch.X is { } x && Watch.Y is { } y ? new Point(x, y) : Home();
        return Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(new Rectangle(p, Size))) ? p : Home();
    }

    /// <summary>Where the settings say (or the kit's row), unless it is being dragged.</summary>
    public void PutInPlace()
    {
        if (!_dragging) Location = Place();
    }

    public void SavePosition()
    {
        if (Watch.X == Left && Watch.Y == Top) return;
        if (Watch.X is null && Location == Home()) return; // still in the kit's row
        Watch.X = Left;
        Watch.Y = Top;
        _settings.Save();
    }

    public void Draw(CooldownPainter paint, Image? icon, CooldownState v, bool unlocked, double flash)
    {
        if (!IsHandleCreated) return;
        var size = paint.Window;
        if (_bmp is null || _bmp.Size != size)
        {
            _bmp?.Dispose();
            _bmp = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
        }
        using (var g = Graphics.FromImage(_bmp))
        {
            g.Clear(Color.Transparent);
            paint.Paint(g, icon, Watch.Name, v, unlocked, flash);
        }
        Layered.Push(this, _bmp);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        _press = e.Location;
        _grab = e.Location;
        _dragging = false;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_press is not { } start || e.Button != MouseButtons.Left || _settings.CooldownLocked) return;
        if (!_dragging && (Math.Abs(e.X - start.X) > 3 || Math.Abs(e.Y - start.Y) > 3)) _dragging = true;
        if (_dragging) Location = new Point(Cursor.Position.X - _grab.X, Cursor.Position.Y - _grab.Y);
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
        if (e.Button != MouseButtons.Right) return;
        _menu.Items.Clear();
        _fillMenu(_menu.Items);
        _menu.Show(Cursor.Position);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _menu.Dispose();
            _bmp?.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>Hands a picture with per-pixel alpha to a layered window (UpdateLayeredWindow).</summary>
internal static class Layered
{
    public static void Push(Form form, Bitmap bmp)
    {
        var screen = GetDC(IntPtr.Zero);
        var memory = CreateCompatibleDC(screen);
        var hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
        var old = SelectObject(memory, hBitmap);
        try
        {
            var size = new SIZE { cx = bmp.Width, cy = bmp.Height };
            var source = new POINT();
            var top = new POINT { x = form.Left, y = form.Top };
            var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            UpdateLayeredWindow(form.Handle, screen, ref top, ref size, memory, ref source, 0, ref blend, 2);
        }
        finally
        {
            SelectObject(memory, old);
            DeleteObject(hBitmap);
            DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int x, y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx, cy;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct BLENDFUNCTION
    {
        public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc,
        ref POINT pprSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
}

/// <summary>Draws one cooldown icon (also for pictures without a window, see <c>cooldowns-preview</c>): the skill's icon, a dark
/// sweep for the time left with the countdown in the middle, the uses left in the corner, a glow when a use comes back.</summary>
internal sealed class CooldownPainter : IDisposable
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly FontFamily _family = new("Segoe UI");
    private readonly Font _initials;

    public CooldownPainter(int size)
    {
        Size = size;
        Margin = Math.Max(3, size / 14);
        _initials = new Font("Segoe UI", size * 0.26f, FontStyle.Bold, GraphicsUnit.Pixel);
    }

    /// <summary>The icon's side in pixels.</summary>
    public int Size { get; }

    /// <summary>Room around the icon for the shadow and the glow.</summary>
    public int Margin { get; }

    public Size Window => new(Size + 2 * Margin, Size + 2 * Margin);

    /// <summary>The countdown: whole seconds from 10 s on, tenths below (the kit is English: a point).</summary>
    public static string Countdown(long ms) => ms switch
    {
        >= 99_500 => $"{(ms + 59_999) / 60_000}m",
        >= 9_950 => ((ms + 999) / 1000).ToString(Inv),
        _ => (ms / 1000.0).ToString("0.0", Inv),
    };

    public void Paint(Graphics g, Image? icon, string name, CooldownState v, bool unlocked, double flash)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        var r = new RectangleF(Margin, Margin, Size, Size);
        var radius = Size * 0.16f;

        // a soft shadow under the tile
        for (var i = Margin; i >= 1; i--)
        {
            using var sh = Theme.Rounded(RectangleF.Inflate(r, i, i), radius + i);
            using var b = new SolidBrush(Color.FromArgb(Math.Max(4, 26 - i * 4), 0, 0, 0));
            g.FillPath(b, sh);
        }

        using var tile = Theme.Rounded(r, radius);
        g.SetClip(tile);
        if (icon is not null) g.DrawImage(icon, r);
        else
        {
            using var back = new SolidBrush(Theme.Header);
            g.FillPath(back, tile);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using var ink = new SolidBrush(Theme.Dim);
            g.DrawString(Initials(name), _initials, ink, r, sf);
        }

        var cooling = !v.Full;
        if (cooling && v.CooldownMs > 0)
        {
            var part = (float)Math.Clamp(v.RemainMs / (double)Math.Max(v.CooldownMs, v.RemainMs), 0, 1);
            // nothing left: a bit darker all over; the sweep shows the time left, clockwise from the top
            using var dim = new SolidBrush(Color.FromArgb(v.Charges == 0 ? 90 : 0, 8, 10, 14));
            g.FillRectangle(dim, r);
            using var sweep = new SolidBrush(Color.FromArgb(v.Charges == 0 ? 165 : 110, 8, 10, 14));
            var big = RectangleF.Inflate(r, Size * 0.3f, Size * 0.3f);
            if (part > 0) g.FillPie(sweep, big.X, big.Y, big.Width, big.Height, -90 + 360 * (1 - part), 360 * part);
            // the edge of the sweep
            if (part is > 0 and < 1)
            {
                var a = (-90 + 360 * (1 - part)) * Math.PI / 180;
                var c = new PointF(r.X + r.Width / 2, r.Y + r.Height / 2);
                using var edge = new Pen(Color.FromArgb(150, 255, 230, 170), Math.Max(1, Size / 40f));
                g.DrawLine(edge, c, new PointF(c.X + (float)Math.Cos(a) * Size, c.Y + (float)Math.Sin(a) * Size));
            }
        }
        g.ResetClip();

        // the frame: dark, accent while unlocked (to be dragged), a glow when a use comes back
        using (var frame = new Pen(unlocked ? Theme.Accent : Color.FromArgb(170, 0, 0, 0), unlocked ? Math.Max(1.5f, Size / 30f) : 1f))
        {
            if (unlocked) frame.DashStyle = DashStyle.Dash;
            g.DrawPath(frame, tile);
        }
        if (flash > 0)
            for (var i = 0; i < 3; i++)
            {
                using var glow = Theme.Rounded(RectangleF.Inflate(r, i + 0.5f, i + 0.5f), radius + i);
                using var pen = new Pen(Color.FromArgb((int)(flash * (200 - i * 60)), 255, 236, 190), 1.5f);
                g.DrawPath(pen, glow);
            }

        // the countdown
        if (cooling && v.RemainMs > 0)
            Outlined(g, Countdown(v.RemainMs), v.Charges == 0 ? Size * 0.36f : Size * 0.27f, r, StringAlignment.Center,
                StringAlignment.Center, v.Charges == 0 ? Color.White : Color.FromArgb(225, 235, 238, 245));

        // the uses left, bottom right
        if (v.Uses > 1)
        {
            var corner = new RectangleF(r.X, r.Y, r.Width - Size * 0.06f, r.Height - Size * 0.02f);
            Outlined(g, v.Charges.ToString(Inv), Size * 0.3f, corner, StringAlignment.Far, StringAlignment.Far,
                v.Charges == 0 ? Color.FromArgb(255, 120, 110) : Theme.Accent);
        }
    }

    /// <summary>Text with a dark outline: readable on any icon.</summary>
    private void Outlined(Graphics g, string text, float px, RectangleF r, StringAlignment h, StringAlignment vAlign, Color color)
    {
        using var path = new GraphicsPath();
        using var sf = new StringFormat { Alignment = h, LineAlignment = vAlign, FormatFlags = StringFormatFlags.NoWrap };
        path.AddString(text, _family, (int)FontStyle.Bold, px, r, sf);
        using var outline = new Pen(Color.FromArgb(230, 0, 0, 0), Math.Max(2.5f, px / 6f)) { LineJoin = LineJoin.Round };
        g.DrawPath(outline, path);
        using var fill = new SolidBrush(color);
        g.FillPath(fill, path);
    }

    private static string Initials(string name) =>
        string.Concat(name.Split(' ', '\'', '-').Where(p => p.Length > 0 && char.IsLetter(p[0])).Take(2).Select(p => char.ToUpperInvariant(p[0])));

    public void Dispose()
    {
        _family.Dispose();
        _initials.Dispose();
    }
}

/// <summary><c>DaevaKit cooldowns-preview &lt;png&gt; [--size 52] [--pcap rec.pcapng --at s] [--skills 13060000,13300000]
/// [--unlocked]</c> (development): the icons as a picture, without a window: made-up states (every kind once), or the
/// skills of a recording at a moment as the kit would show them (the skills given, else the ones with the longest
/// cooldowns).</summary>
internal static class CooldownsPreview
{
    public static int Run(string[] args)
    {
        if (args.Length < 1) return 2;
        string? Arg(string name) => Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        var size = int.TryParse(Arg("--size"), out var s) ? s : 52;
        L.Lang = "en"; // as in the kit
        var data = GameData.Load();
        var items = new List<(uint Code, string Name, CooldownState State)>();
        var picked = (Arg("--skills") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => uint.TryParse(p, out var f) ? f : 0).Where(f => f != 0).ToList();
        if (Arg("--pcap") is { } pcap)
        {
            var tracker = new CooldownTracker();
            var at = double.TryParse(Arg("--at"), NumberStyles.Float, CultureInfo.InvariantCulture, out var a) ? a : double.MaxValue;
            var now = Learn(tracker, pcap, at);
            var families = picked.Count > 0
                ? picked
                : tracker.Seen().Where(x => x.CooldownMs >= 5_000).OrderByDescending(x => x.CooldownMs).Select(x => x.Family).Distinct().Take(6).ToList();
            foreach (var f in families)
            {
                var v = tracker.View(f, now);
                var code = tracker.CodeOf(f) is > 0 and var c ? c : f;
                Console.WriteLine($"{data.SkillName(f)}: {v.Charges}/{v.Uses}, {v.RemainMs} ms left of {v.CooldownMs}{(v.Known ? "" : " (not seen)")}");
                items.Add((code, data.SkillName(f) ?? $"Skill {f}", v));
            }
        }
        else
        {
            items.Add((13060150, "Ambush", new CooldownState(2, 3, 6_400, 11_050, true)));
            items.Add((13300040, "Triniel's Dagger", new CooldownState(0, 1, 14_200, 25_100, true)));
            items.Add((13310040, "Illusive Clone", new CooldownState(0, 1, 3_400, 50_250, true)));
            items.Add((13270040, "Savage Fang", new CooldownState(1, 1, 0, 50_250, true)));
            items.Add((13060150, "Ambush", new CooldownState(0, 3, 2_100, 12_550, true)));
            items.Add((13352450, "Heart Gore", new CooldownState(4, 5, 2_900, 4_150, true)));
        }
        using var icons = new SkillIcons(enabled: true);
        icons.FetchAsync(items.Select(i => i.Code)).Wait(TimeSpan.FromSeconds(20));
        using var paint = new CooldownPainter(size);
        var gap = 6;
        using var bmp = new Bitmap(16 + items.Count * (paint.Window.Width + gap), paint.Window.Height + 16, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(60, 64, 72));
            for (var i = 0; i < items.Count; i++)
            {
                var state = g.Save();
                g.TranslateTransform(8 + i * (paint.Window.Width + gap), 8);
                paint.Paint(g, icons.Get(items[i].Code), items[i].Name, items[i].State, args.Contains("--unlocked"), 0);
                g.Restore(state);
            }
        }
        bmp.Save(args[0], ImageFormat.Png);
        return 0;
    }

    /// <summary>The own casts and cooldown frames of a recording up to <paramref name="untilS"/> seconds in (returns the
    /// time there).</summary>
    public static long Learn(CooldownTracker tracker, string pcap, double untilS = double.MaxValue)
    {
        long t0 = -1, last = 0;
        var events = new List<DpsMeter.Protocol.GameEvent>();
        using var session = new CubeRadar.Core.Dump.DumpSession(CubeRadar.Core.Protocol.OpcodeBook.Empty,
            new CubeRadar.Core.Dump.DumpOptions { WriteHeartbeats = false }, jsonlPath: null);
        session.Tap = (CubeRadar.Core.Capture.GameFlow flow, in CubeRadar.Core.Protocol.FrameMeta meta, ReadOnlySpan<byte> body) =>
        {
            if (t0 < 0) t0 = flow.TimeMs;
            if ((flow.TimeMs - t0) / 1000.0 > untilS) return;
            last = flow.TimeMs;
            var kind = CubeRadar.Core.Protocol.Op.KindOf(meta.Opcode);
            if (kind == CubeRadar.Core.Protocol.Frame.Cooldowns && Cooldowns.TryRead(body, out var list))
            {
                tracker.OnCooldowns(list, flow.TimeMs);
                return;
            }
            if (kind == CubeRadar.Core.Protocol.Frame.Charges && Charges.TryRead(body, out var charges))
            {
                tracker.OnCharges(charges, flow.TimeMs);
                return;
            }
            if (!CooldownTracker.Wants(kind)) return;
            events.Clear();
            DpsMeter.Protocol.CombatDecoder.Decode(meta.Opcode, body, flow.TimeMs, events);
            foreach (var e in events) tracker.OnEvent(e);
        };
        CubeRadar.Core.Capture.CaptureFileSource.ReadAll(pcap, raw => session.OnPacket(raw, "replay"));
        return last;
    }
}

/// <summary>The ready sound of the cooldown icons (see KitSounds): the "found" cue of the style the user picked, the same
/// as a new cube on the radar.</summary>
internal static class CooldownSound
{
    public const string DefaultStyle = "chime";

    private static readonly object Gate = new();
    private static readonly Dictionary<(string Style, int Volume), SoundPlayer> Players = new();

    public static void Play(KitSettings s)
    {
        var style = KitSounds.Known(s.CooldownSoundStyle, DefaultStyle);
        try
        {
            lock (Gate)
            {
                if (!Players.TryGetValue((style, s.CooldownVolume), out var player))
                {
                    player = new SoundPlayer(new MemoryStream(KitSounds.Wav(style, KitSounds.Cue.Found, s.CooldownVolume)));
                    player.Load();
                    Players[(style, s.CooldownVolume)] = player;
                }
                player.Play();
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException)
        {
            // no sound device: the icon still glows
        }
    }
}
