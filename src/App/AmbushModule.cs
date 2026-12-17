using System.Drawing;
using System.Drawing.Drawing2D;
using System.Media;
using System.Windows.Forms;
using CubeRadar.Core.Audio;
using DaevaKit.Kit;
using DpsMeter.App;
using DpsMeter.Meter;
using SharpPcap;

namespace DaevaKit;

/// <summary>
/// The Assassin's Ambush helper: Bloodlust stacks with the time left, the Insignia stacks, and a short sound before
/// Bloodlust runs out. It only shows and warns; the user presses Ambush. The kit reads the own casts and buffs the
/// whole time (<see cref="AmbushTracker"/>), so the box is right when it is switched on.
/// </summary>
internal sealed class AmbushModule(KitSettings settings, AmbushTracker tracker) : IKitModule
{
    private IKitHost? _host;
    private AmbushOverlay? _overlay;

    public string Id => "ambush";

    public string Name => "Ambush helper";

    public string Description =>
        "For Assassins: your Bloodlust stacks with the time left, your Insignia stacks, and a short sound just before " +
        "Bloodlust runs out. It only shows and warns – you press Ambush yourself.";

    public Image Icon { get; } = DrawIcon();

    public bool Running => _overlay is not null;

    public bool Busy => false;

    public string Status
    {
        get
        {
            if (_host is null || _overlay is null) return "off";
            if (_host.Character is { Class: > 0 and not AmbushTracker.Assassin }) return "only for Assassins";
            var v = tracker.View(_host.Now());
            if (!v.Known) return "waiting for your first Ambush";
            return v.Stacks > 0 ? $"Bloodlust {v.Stacks}/{v.MaxStacks} · {AmbushPainter.Sec(v.RemainMs)} s" : "no Bloodlust up";
        }
    }

    public IReadOnlyList<KitAction> Actions => _overlay is { } o
        ?
        [
            new("Show a test", o.Demo),
            new(settings.AmbushLocked ? "Unlock" : "Lock in place", ToggleLock),
        ]
        : [];

    public void Start(IKitHost host)
    {
        if (_overlay is not null) return;
        _host = host;
        _overlay = new AmbushOverlay(host, tracker, settings, FillMenu);
        var o = _overlay;
        KitOverlays.Register(new KitOverlay
        {
            Id = "ambush", Name = "Ambush helper", Form = o, Home = o.Home, Save = o.SavePosition, HidesItself = true,
        });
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
        // the kit reads the own casts and buffs itself (AmbushTracker), also while the helper is off
    }

    public void FillMenu(ToolStripItemCollection items)
    {
        items.Clear();
        items.Add(new ToolStripMenuItem("Sound before Bloodlust runs out", null, (_, _) =>
        {
            settings.AmbushSound = !settings.AmbushSound;
            settings.Save();
        }) { Checked = settings.AmbushSound });
        var lead = new ToolStripMenuItem("How early") { Enabled = settings.AmbushSound };
        foreach (var ms in new[] { 1000, 1500, 2000, 2500, 3000 })
            lead.DropDownItems.Add(new ToolStripMenuItem($"{AmbushPainter.Sec(ms)} s before", null, (_, _) =>
            {
                settings.AmbushLeadMs = ms;
                settings.Save();
                _overlay?.Invalidate();
            }) { Checked = settings.AmbushLeadMs == ms });
        items.Add(lead);
        var volume = new ToolStripMenuItem("Volume") { Enabled = settings.AmbushSound };
        foreach (var pct in new[] { 30, 60, 100 })
            volume.DropDownItems.Add(new ToolStripMenuItem($"{pct} %", null, (_, _) =>
            {
                settings.AmbushVolume = pct;
                settings.Save();
                AmbushSound.Play(settings);
            }) { Checked = settings.AmbushVolume == pct });
        items.Add(volume);
        var style = new ToolStripMenuItem("Sound") { Enabled = settings.AmbushSound || settings.AmbushInsigniaSound };
        var current = KitSounds.Known(settings.AmbushSoundStyle, AmbushSound.DefaultStyle);
        foreach (var st in KitSounds.Styles)
            style.DropDownItems.Add(new ToolStripMenuItem(st.Name, null, (_, _) =>
            {
                settings.AmbushSoundStyle = st.Id;
                settings.Save();
                AmbushSound.Play(settings);
            }) { Checked = current == st.Id });
        items.Add(style);
        items.Add(new ToolStripMenuItem("Lower sound at 5 Insignia", null, (_, _) =>
        {
            settings.AmbushInsigniaSound = !settings.AmbushInsigniaSound;
            settings.Save();
            if (settings.AmbushInsigniaSound) AmbushSound.PlayInsignia(settings);
        }) { Checked = settings.AmbushInsigniaSound });
        items.Add(new ToolStripMenuItem("Only in fights (and 30 s after)", null, (_, _) =>
        {
            settings.AmbushOnlyFights = !settings.AmbushOnlyFights;
            settings.Save();
        }) { Checked = settings.AmbushOnlyFights });
        items.Add(new ToolStripSeparator());
        if (_overlay is { } o) items.Add(new ToolStripMenuItem("Show a test", null, (_, _) => o.Demo()));
        items.Add(new ToolStripMenuItem("Locked in place (click-through)", null, (_, _) => ToggleLock()) { Checked = settings.AmbushLocked });
        items.Add(new ToolStripMenuItem("Reset position", null, (_, _) =>
        {
            if (_overlay is { } ov) ov.ResetPosition();
            else
            {
                settings.AmbushX = settings.AmbushY = null;
                settings.Save();
            }
        }));
    }

    private void ToggleLock()
    {
        settings.AmbushLocked = !settings.AmbushLocked;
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
        // three stacks, two of them up
        for (var i = 0; i < 3; i++)
        {
            var cx = 12 + i * 12;
            PointF[] d = [new(cx, 15), new(cx + 5.5f, 24), new(cx, 33), new(cx - 5.5f, 24)];
            using var fill = new SolidBrush(i < 2 ? KitStyle.Red : Theme.Line);
            g.FillPolygon(fill, d);
        }
        using var bar = new SolidBrush(Theme.Accent);
        g.FillRectangle(bar, 7, 38, 22, 3);
        return b;
    }
}

/// <summary>The sounds (see KitSounds): a short rising double note before Bloodlust runs out, and a single lower note at
/// five Insignia, in the style the user picked.</summary>
internal static class AmbushSound
{
    /// <summary>A soft wooden knock: heard in a fight, not piercing like the old beeps (still there as "beep").</summary>
    public const string DefaultStyle = "marimba";

    private static readonly object Gate = new();
    private static readonly Dictionary<(KitSounds.Cue Cue, string Style, int Volume), SoundPlayer> Players = new();

    public static void Play(KitSettings s) => Play(KitSounds.Cue.Warn, s);

    public static void PlayInsignia(KitSettings s) => Play(KitSounds.Cue.Low, s);

    private static void Play(KitSounds.Cue cue, KitSettings s)
    {
        var style = KitSounds.Known(s.AmbushSoundStyle, DefaultStyle);
        try
        {
            lock (Gate)
            {
                if (!Players.TryGetValue((cue, style, s.AmbushVolume), out var player))
                {
                    player = new SoundPlayer(new MemoryStream(KitSounds.Wav(style, cue, s.AmbushVolume)));
                    player.Load();
                    Players[(cue, style, s.AmbushVolume)] = player;
                }
                player.Play();
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException)
        {
            // no sound device: the box still turns red
        }
    }
}

/// <summary>The helper's box: borderless, on top, never takes the focus from the game. Right click: its menu.</summary>
internal sealed class AmbushOverlay : Form
{
    private const long FightMs = 30_000;
    private const long DemoMs = 9_000;

    private readonly IKitHost _host;
    private readonly AmbushTracker _tracker;
    private readonly KitSettings _settings;
    private readonly Action<ToolStripItemCollection> _fillMenu;
    private readonly AmbushPainter _paint;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly ContextMenuStrip _menu = Theme.Menu();
    /// <summary>When "Show a test" was clicked (null: never). Not long.MinValue: now minus that overflows to a negative
    /// number, and the test then ran from the start of the kit for good (1.0.29 and 1.0.30 showed only made-up stacks).</summary>
    private long? _demoStart;
    private bool _demoWarned;
    private Point? _press;
    private Point _grab;
    private bool _dragging;

    public AmbushOverlay(IKitHost host, AmbushTracker tracker, KitSettings settings, Action<ToolStripItemCollection> fillMenu)
    {
        _host = host;
        _tracker = tracker;
        _settings = settings;
        _fillMenu = fillMenu;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Back;
        Opacity = 0.92;
        DoubleBuffered = true;
        Text = "Errors Daeva Kit – Ambush helper";
        _paint = new AmbushPainter(DeviceDpi / 96f);
        Size = _paint.Size;
        using (var path = Theme.Rounded(new RectangleF(0, 0, Width, Height), _paint.D(7))) Region = new Region(path);
        Location = Place();
        _timer = new System.Windows.Forms.Timer { Interval = 50 };
        _timer.Tick += (_, _) => Tick();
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
        if (IsHandleCreated) Theme.ClickThrough(Handle, _settings.AmbushLocked);
        Invalidate();
    }

    /// <summary>Nine seconds of made-up stacks (3 Bloodlust stacks running out, with the sound; Insignia filling up), to
    /// place the box and hear the sound without the game.</summary>
    public void Demo()
    {
        _demoStart = Environment.TickCount64;
        _demoWarned = false;
        Tick();
    }

    private bool InDemo => DemoElapsed() is < DemoMs;

    private long? DemoElapsed() => _demoStart is { } start ? Environment.TickCount64 - start : null;

    private AmbushView Current()
    {
        if (!InDemo) return _tracker.View(_host.Now());
        var t = DemoElapsed() ?? 0;
        const long duration = 7_000;
        var remain = Math.Max(0, duration - (t % (duration + 1_500)));
        return new AmbushView(true, remain > 0 ? 3 : 0, AmbushTracker.MaxStacks, remain, duration, (int)Math.Min(5, t / 1_200),
            AmbushTracker.MaxInsignia, _host.Now());
    }

    private void Tick()
    {
        var now = _host.Now();
        var v = Current();
        var lead = _settings.AmbushLeadMs;
        if (InDemo)
        {
            if (!_demoWarned && v.Stacks > 0 && v.RemainMs <= lead)
            {
                _demoWarned = true;
                if (_settings.AmbushSound) AmbushSound.Play(_settings);
            }
        }
        else
        {
            if (_tracker.TakeWarning(now, lead) && _settings.AmbushSound) AmbushSound.Play(_settings);
            if (_tracker.TakeInsigniaFull(now) && _settings.AmbushInsigniaSound) AmbushSound.PlayInsignia(_settings);
        }

        var c = _host.Character;
        var assassin = c is { Class: AmbushTracker.Assassin } || (c is null || c.Class == 0) && v.Known;
        var fight = !_settings.AmbushOnlyFights || v.Stacks > 0 || v.LastCastMs > 0 && now - v.LastCastMs < FightMs;
        var overGame = !_host.Live || GameFront.GameOrKitInFront() && !KitOverlays.Hidden;
        var show = assassin && fight && overGame || InDemo || _menu.Visible || _dragging;
        if (show && !Visible) Show();
        else if (!show && Visible) Hide();
        if (Visible) Invalidate();
    }

    /// <summary>Right of the middle of the main screen, a bit below it (near where the eyes are in a fight).</summary>
    public Point Home()
    {
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        return new Point(area.X + area.Width / 2 + _paint.D(160), area.Y + area.Height * 3 / 5);
    }

    private Point Place()
    {
        var p = _settings.AmbushX is { } x && _settings.AmbushY is { } y ? new Point(x, y) : Home();
        return Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(new Rectangle(p, Size))) ? p : Home();
    }

    public void ResetPosition()
    {
        _settings.AmbushX = _settings.AmbushY = null;
        Location = Place();
        _settings.Save();
    }

    public void SavePosition()
    {
        if (_settings.AmbushX == Left && _settings.AmbushY == Top) return;
        if (_settings.AmbushX is null && Location == Home()) return; // still the default place
        _settings.AmbushX = Left;
        _settings.AmbushY = Top;
        _settings.Save();
    }

    protected override void OnPaint(PaintEventArgs e) =>
        _paint.Paint(e.Graphics, Current(), _settings.AmbushLeadMs, _settings.AmbushLocked, Environment.TickCount64);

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
        if (_press is not { } start || e.Button != MouseButtons.Left || _settings.AmbushLocked) return;
        if (!_dragging && (Math.Abs(e.X - start.X) > _paint.D(3) || Math.Abs(e.Y - start.Y) > _paint.D(3))) _dragging = true;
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
            _timer.Dispose();
            _menu.Dispose();
            _paint.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>Draws the helper's box (also for pictures without a window, see <c>ambush-preview</c>).</summary>
internal sealed class AmbushPainter(float scale) : IDisposable
{
    private readonly Font _label = Theme.Ui(7.5f, FontStyle.Bold);
    private readonly Font _value = Theme.Ui(10f, FontStyle.Bold);
    private readonly Font _small = Theme.Ui(8f);

    public int D(float px) => (int)Math.Round(px * scale);

    /// <summary>Seconds with one decimal, always with a point (the kit is English).</summary>
    public static string Sec(long ms) => (ms / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

    public Size Size => new(D(224), D(70));

    public void Paint(Graphics g, AmbushView v, long leadMs, bool locked, long tick)
    {
        Theme.Setup(g);
        g.Clear(Theme.Back);
        var w = Size.Width;
        var h = Size.Height;
        var warn = v.Stacks > 0 && v.RemainMs <= leadMs;
        var pulse = warn ? (Math.Sin(tick / 90.0) + 1) / 2 : 0;
        var frame = warn ? Theme.Mix(KitStyle.RedDeep, KitStyle.Red, pulse) : locked ? Theme.Line : Theme.Accent;
        using (var pen = new Pen(frame, warn ? D(2) : 1))
        using (var path = Theme.Rounded(new RectangleF(0.5f, 0.5f, w - 1.5f, h - 1.5f), D(7)))
            g.DrawPath(pen, path);

        // Bloodlust: name, stacks, bar with the time left
        var pad = D(9);
        Theme.Str(g, "BLOODLUST", _label, new Rectangle(pad, D(6), D(120), D(16)), Theme.Dim, Theme.Left);
        var pip = D(11);
        for (var i = 0; i < v.MaxStacks; i++)
        {
            var cx = w - pad - pip / 2f - (v.MaxStacks - 1 - i) * (pip + D(4));
            var cy = D(14);
            PointF[] d = [new(cx, cy - pip / 2f), new(cx + pip / 2f, cy), new(cx, cy + pip / 2f), new(cx - pip / 2f, cy)];
            if (i < v.Stacks)
            {
                using var fill = new SolidBrush(warn ? Theme.Mix(KitStyle.Red, Color.White, pulse * 0.35) : KitStyle.Red);
                g.FillPolygon(fill, d);
            }
            else
            {
                using var empty = new Pen(Theme.Line, D(1.5f));
                g.DrawPolygon(empty, d);
            }
        }

        var barY = D(25);
        var barH = D(9);
        var timeW = D(44);
        var bar = new Rectangle(pad, barY, w - 2 * pad - timeW, barH);
        using (var back = new SolidBrush(Theme.Panel))
        using (var path = Theme.Rounded(bar, D(3)))
            g.FillPath(back, path);
        if (!v.Known)
            Theme.Str(g, "press Ambush once", _small, new Rectangle(bar.X, barY - D(3), bar.Width + timeW, barH + D(6)), Theme.Faint,
                Theme.Left);
        else if (v.Stacks > 0 && v.DurationMs > 0)
        {
            var part = Math.Clamp(v.RemainMs / (double)v.DurationMs, 0, 1);
            var color = v.RemainMs > 2 * leadMs ? Theme.Live : v.RemainMs > leadMs ? Theme.Accent : KitStyle.Red;
            var fillW = Math.Max(D(3), (int)(bar.Width * part));
            using var fill = new SolidBrush(color);
            using var path = Theme.Rounded(new Rectangle(bar.X, bar.Y, fillW, bar.Height), D(3));
            g.FillPath(fill, path);
            // where the sound comes
            var markX = bar.X + (int)(bar.Width * Math.Clamp(leadMs / (double)v.DurationMs, 0, 1));
            using var mark = new Pen(Theme.Alpha(Theme.Text, 140), 1);
            g.DrawLine(mark, markX, bar.Y - D(2), markX, bar.Bottom + D(1));
            Theme.Str(g, $"{AmbushPainter.Sec(v.RemainMs)} s", _value, new Rectangle(bar.Right, barY - D(5), timeW, barH + D(10)),
                warn ? KitStyle.RedText : Theme.Text, Theme.Right);
        }
        else
            Theme.Str(g, "–", _value, new Rectangle(bar.Right, barY - D(5), timeW, barH + D(10)), Theme.Faint, Theme.Right);

        // Insignia: five stacks, all of them up = time for Insignia Explosion
        var rowY = D(44);
        var full = v.Insignia >= v.MaxInsignia;
        Theme.Str(g, "INSIGNIA", _label, new Rectangle(pad, rowY, D(60), D(20)), Theme.Dim, Theme.Left);
        var gem = D(9);
        for (var i = 0; i < v.MaxInsignia; i++)
        {
            var cx = pad + D(62) + i * (gem + D(5));
            var cy = rowY + D(10);
            PointF[] d = [new(cx, cy - gem / 2f), new(cx + gem / 2f, cy), new(cx, cy + gem / 2f), new(cx - gem / 2f, cy)];
            if (i < v.Insignia)
            {
                using var fill = new SolidBrush(Theme.Accent);
                g.FillPolygon(fill, d);
            }
            else
            {
                using var empty = new Pen(Theme.Line, D(1.5f));
                g.DrawPolygon(empty, d);
            }
        }
        Theme.Str(g, full ? "full" : $"{v.Insignia}/{v.MaxInsignia}", full ? _value : _small,
            new Rectangle(w / 2, rowY, w / 2 - pad, D(20)), full ? Theme.Accent : Theme.Dim, Theme.Right);
    }

    public void Dispose()
    {
        _label.Dispose();
        _value.Dispose();
        _small.Dispose();
    }
}

/// <summary><c>DaevaKit ambush-preview &lt;png&gt; [--stacks N] [--remain ms] [--insignia N] [--unknown] [--scale %]</c>
/// (development): the helper's box as a picture, without a window.</summary>
internal static class AmbushPreview
{
    public static int Run(string[] args)
    {
        if (args.Length < 1) return 2;
        long Arg(string name, long fallback) =>
            Array.IndexOf(args, name) is var i and >= 0 && long.TryParse(args.ElementAtOrDefault(i + 1), out var v) ? v : fallback;
        var view = new AmbushView(!args.Contains("--unknown"), (int)Arg("--stacks", 3), AmbushTracker.MaxStacks,
            Arg("--remain", 4_200), 7_000, (int)Arg("--insignia", 3), AmbushTracker.MaxInsignia, 1);
        using var paint = new AmbushPainter(Arg("--scale", 100) / 100f);
        using var bmp = new Bitmap(paint.Size.Width, paint.Size.Height);
        using (var g = Graphics.FromImage(bmp)) paint.Paint(g, view, Arg("--lead", 1_500), locked: true, tick: 0);
        bmp.Save(args[0], System.Drawing.Imaging.ImageFormat.Png);
        return 0;
    }
}
