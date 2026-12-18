using System.Drawing;
using System.Media;
using System.Windows.Forms;
using CubeRadar.Core.Audio;
using DaevaKit.Kit;
using DpsMeter.App;
using DpsMeter.Meter;
using SharpPcap;

namespace DaevaKit;

/// <summary>
/// Buff alerts (until 18.12.26 the Assassin's "Ambush helper"): the own buffs and stacks the user picked for the class
/// played, with the time left, and a short sound before one runs out. Bloodlust for Assassins and one buff for a few
/// other classes are picked from the start; any other own buff the kit has seen can be picked in "Buffs to watch". It
/// only shows and warns: the user presses the skills. The kit reads the own buffs the whole time
/// (<see cref="BuffTracker"/>), so the box is right when it is switched on. The module id stays "ambush" (settings).
/// </summary>
internal sealed class BuffAlertsModule(KitSettings settings, BuffTracker tracker) : IKitModule
{
    private IKitHost? _host;
    private BuffAlertsOverlay? _overlay;
    private BuffAlertsForm? _form;

    public string Id => "ambush";

    public string Name => "Buff alerts";

    public string Description =>
        "Your own buffs and stacks – Bloodlust for Assassins, Judgment for Templars, or whatever you pick – with the time left, " +
        "and a short sound just before one runs out. It only shows and warns – you press the skills yourself.";

    public Image Icon { get; } = DrawIcon();

    public bool Running => _overlay is not null;

    public bool Busy => false;

    /// <summary>The class played: from the character record, else from the own skills.</summary>
    private int Class => _host?.Character is { Class: > 0 } c ? c.Class : tracker.Class;

    public string Status
    {
        get
        {
            if (_host is null || _overlay is null) return "off";
            var cls = Class;
            if (cls == 0) return "waiting for your character";
            var watches = Watches(cls);
            if (watches.Count == 0) return $"no buffs picked for {BuffAlertsForm.ClassName(cls)} · right-click the box";
            var first = watches[0];
            var v = tracker.View(first.Buff, _host.Now(), first.MaxStacks);
            var more = watches.Count > 1 ? $" (+{watches.Count - 1})" : "";
            return v.Stacks > 0
                ? $"{first.Name} {(first.MaxStacks > 1 ? $"{v.Stacks}/{first.MaxStacks} " : "")}· {BuffAlertsPainter.Sec(v.RemainMs)} s{more}"
                : $"{first.Name}: not up{more}";
        }
    }

    public IReadOnlyList<KitAction> Actions => _overlay is { } o
        ?
        [
            new("Buffs to watch …", OpenForm),
            new("Show a test", o.Demo),
            new(settings.AmbushLocked ? "Unlock" : "Lock in place", ToggleLock),
        ]
        : [];

    /// <summary>The buffs in the box for a class, with their names.</summary>
    public List<WatchedBuff> Watches(int cls) =>
        BuffPresets.WatchesFor(cls, settings.BuffWatches, settings.AmbushLeadMs).Where(w => w.Buff != 0).ToList();

    public void Start(IKitHost host)
    {
        if (_overlay is not null) return;
        _host = host;
        _overlay = new BuffAlertsOverlay(host, tracker, settings, () => Class, Watches, FillMenu);
        var o = _overlay;
        KitOverlays.Register(new KitOverlay
        {
            Id = "ambush", Name = "Buff alerts", Form = o, Home = o.Home, Save = o.SavePosition, HidesItself = true,
        });
    }

    public void Stop()
    {
        _form?.Close();
        var o = _overlay;
        _overlay = null;
        if (o is null) return;
        o.SavePosition();
        o.Close();
        o.Dispose();
        if (_host?.Live == true && tracker.TakeSeenChanged()) tracker.SaveSeen(KitPaths.BuffsSeen);
    }

    public void OnPacket(RawCapture raw, string iface, string? desc)
    {
        // the kit reads the own buffs itself (BuffTracker), also while the alerts are off
    }

    private void OpenForm()
    {
        if (_form is { IsDisposed: false })
        {
            _form.Activate();
            return;
        }
        _form = new BuffAlertsForm(settings, tracker, Class, () => _overlay?.Invalidate());
        _form.FormClosed += (_, _) => _form = null;
        _form.Show();
    }

    public void FillMenu(ToolStripItemCollection items)
    {
        items.Clear();
        items.Add(new ToolStripMenuItem("Buffs to watch …", null, (_, _) => OpenForm()));
        items.Add(new ToolStripSeparator());
        items.Add(new ToolStripMenuItem("Sound before a buff runs out", null, (_, _) =>
        {
            settings.AmbushSound = !settings.AmbushSound;
            settings.Save();
        }) { Checked = settings.AmbushSound, ToolTipText = "How early, and for which buffs: Buffs to watch" });
        var volume = new ToolStripMenuItem("Volume") { Enabled = settings.AmbushSound };
        foreach (var pct in new[] { 30, 60, 100 })
            volume.DropDownItems.Add(new ToolStripMenuItem($"{pct} %", null, (_, _) =>
            {
                settings.AmbushVolume = pct;
                settings.Save();
                AmbushSound.Play(settings);
            }) { Checked = settings.AmbushVolume == pct });
        items.Add(volume);
        var style = new ToolStripMenuItem("Sound") { Enabled = settings.AmbushSound };
        var current = KitSounds.Known(settings.AmbushSoundStyle, AmbushSound.DefaultStyle);
        foreach (var st in KitSounds.Styles)
            style.DropDownItems.Add(new ToolStripMenuItem(st.Name, null, (_, _) =>
            {
                settings.AmbushSoundStyle = st.Id;
                settings.Save();
                AmbushSound.Play(settings);
            }) { Checked = current == st.Id });
        items.Add(style);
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

/// <summary>The sound (see KitSounds): a short rising double note before a buff runs out, in the style the user picked.
/// The name stays from the Ambush helper (the settings point at its default).</summary>
internal static class AmbushSound
{
    /// <summary>A soft wooden knock: heard in a fight, not piercing like the old beeps (still there as "beep").</summary>
    public const string DefaultStyle = "marimba";

    private static readonly object Gate = new();
    private static readonly Dictionary<(string Style, int Volume), SoundPlayer> Players = new();

    public static void Play(KitSettings s)
    {
        var style = KitSounds.Known(s.AmbushSoundStyle, DefaultStyle);
        try
        {
            lock (Gate)
            {
                if (!Players.TryGetValue((style, s.AmbushVolume), out var player))
                {
                    player = new SoundPlayer(new MemoryStream(KitSounds.Wav(style, KitSounds.Cue.Warn, s.AmbushVolume)));
                    player.Load();
                    Players[(style, s.AmbushVolume)] = player;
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

/// <summary>One line of the box: a buff with its stacks and time left.</summary>
/// <param name="Seen">The kit has seen the buff on this class (until then: "not seen yet").</param>
internal readonly record struct AlertRow(string Name, int MaxStacks, BuffState State, long LeadMs, bool Seen);

/// <summary>The box: borderless, on top, never takes the focus from the game. Right click: its menu.</summary>
internal sealed class BuffAlertsOverlay : Form
{
    private const long FightMs = 30_000;
    private const long DemoMs = 9_000;

    private readonly IKitHost _host;
    private readonly BuffTracker _tracker;
    private readonly KitSettings _settings;
    private readonly Func<int> _class;
    private readonly Func<int, List<WatchedBuff>> _watches;
    private readonly Action<ToolStripItemCollection> _fillMenu;
    private readonly BuffAlertsPainter _paint;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly ContextMenuStrip _menu = Theme.Menu();
    /// <summary>When "Show a test" was clicked (null: never). Not long.MinValue: now minus that overflows to a negative
    /// number, and the test then ran from the start of the kit for good (1.0.29 and 1.0.30 showed only made-up stacks).</summary>
    private long? _demoStart;
    private bool _demoWarned;
    private Point? _press;
    private Point _grab;
    private bool _dragging;
    private int _saveTicks;
    private IReadOnlyList<AlertRow> _rows = [];

    public BuffAlertsOverlay(IKitHost host, BuffTracker tracker, KitSettings settings, Func<int> cls,
        Func<int, List<WatchedBuff>> watches, Action<ToolStripItemCollection> fillMenu)
    {
        _host = host;
        _tracker = tracker;
        _settings = settings;
        _class = cls;
        _watches = watches;
        _fillMenu = fillMenu;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Back;
        Opacity = 0.92;
        DoubleBuffered = true;
        Text = "Errors Daeva Kit – Buff alerts";
        _paint = new BuffAlertsPainter(DeviceDpi / 96f);
        Fit(1);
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

    /// <summary>The box as high as its lines (the top-left corner stays).</summary>
    private void Fit(int lines)
    {
        var size = _paint.SizeFor(lines);
        if (Size == size) return;
        Size = size;
        using var path = Theme.Rounded(new RectangleF(0, 0, Width, Height), _paint.D(7));
        Region = new Region(path);
    }

    /// <summary>Nine seconds of made-up stacks of the buffs picked (Bloodlust when none), running out, with the sound: to
    /// place the box and hear the sound without the game.</summary>
    public void Demo()
    {
        _demoStart = Environment.TickCount64;
        _demoWarned = false;
        Tick();
    }

    private bool InDemo => DemoElapsed() is < DemoMs;

    private long? DemoElapsed() => _demoStart is { } start ? Environment.TickCount64 - start : null;

    private List<WatchedBuff> Picked() => _watches(_class());

    private IReadOnlyList<AlertRow> Current(List<WatchedBuff> picked)
    {
        var now = _host.Now();
        if (InDemo)
        {
            if (picked.Count == 0) picked = BuffPresets.WatchesFor(13, null, _settings.AmbushLeadMs);
            var t = DemoElapsed() ?? 0;
            return picked.Select((w, i) =>
            {
                const long duration = 7_000;
                var remain = Math.Max(0, duration - i * 1_200 - t % (duration + 1_500));
                var stacks = remain > 0 ? Math.Max(1, w.MaxStacks) : 0;
                return new AlertRow(w.Name, w.MaxStacks, new BuffState(stacks, remain, duration), _settings.AmbushLeadMs, true);
            }).ToList();
        }
        var cls = _class();
        return picked.Select(w => new AlertRow(w.Name, w.MaxStacks, _tracker.View(w.Buff, now, w.MaxStacks), w.LeadMs,
            _tracker.HasSeen(cls, w.Buff))).ToList();
    }

    private void Tick()
    {
        var now = _host.Now();
        var picked = Picked();
        if (InDemo)
        {
            var rows = Current(picked);
            if (!_demoWarned && rows.Any(r => r.State.Stacks > 0 && r.State.RemainMs <= _settings.AmbushLeadMs))
            {
                _demoWarned = true;
                if (_settings.AmbushSound) AmbushSound.Play(_settings);
            }
            _rows = rows;
        }
        else
        {
            var sound = false;
            foreach (var w in picked)
                if (_tracker.TakeWarning(w.Buff, now, w.LeadMs) && w.Sound) sound = true;
            if (sound && _settings.AmbushSound) AmbushSound.Play(_settings);
            _rows = Current(picked);
        }

        // the buffs seen, now and then into their file (also when the kit is killed)
        if (++_saveTicks >= 1_200)
        {
            _saveTicks = 0;
            if (_host.Live && _tracker.TakeSeenChanged()) _tracker.SaveSeen(KitPaths.BuffsSeen);
        }

        var cls = _class();
        var last = _tracker.LastCastMs;
        var up = _rows.Any(r => r.State.Stacks > 0);
        var fight = !_settings.AmbushOnlyFights || up || last > 0 && now - last < FightMs;
        // a class without buffs picked: the box says how to pick some (only in fights, so it is not in the way)
        var wanted = cls != 0 && (picked.Count > 0 || last > 0 && now - last < FightMs);
        var overGame = !_host.Live || GameFront.GameOrKitInFront() && !KitOverlays.Hidden;
        var show = wanted && fight && overGame || InDemo || _menu.Visible || _dragging;
        if (show)
        {
            Fit(Math.Max(1, _rows.Count));
            if (!Visible) Show();
        }
        else if (Visible) Hide();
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
        _paint.Paint(e.Graphics, _rows, _settings.AmbushLocked, Environment.TickCount64);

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

/// <summary>Draws the box: one line per buff (also for pictures without a window, see <c>ambush-preview</c>).</summary>
internal sealed class BuffAlertsPainter(float scale) : IDisposable
{
    private const int LineH = 36;
    private readonly Font _label = Theme.Ui(7.5f, FontStyle.Bold);
    private readonly Font _value = Theme.Ui(10f, FontStyle.Bold);
    private readonly Font _small = Theme.Ui(8f);

    public int D(float px) => (int)Math.Round(px * scale);

    /// <summary>Seconds with one decimal, always with a point (the kit is English).</summary>
    public static string Sec(long ms) => (ms / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>One line: 224 × 44 (the Ambush helper's box); every further line 36 more.</summary>
    public Size SizeFor(int lines) => new(D(224), D(8 + LineH * Math.Max(1, lines)));

    public void Paint(Graphics g, IReadOnlyList<AlertRow> rows, bool locked, long tick)
    {
        Theme.Setup(g);
        g.Clear(Theme.Back);
        var size = SizeFor(rows.Count);
        var warnAny = rows.Any(r => Warn(r));
        var pulse = warnAny ? (Math.Sin(tick / 90.0) + 1) / 2 : 0;
        var frame = warnAny ? Theme.Mix(KitStyle.RedDeep, KitStyle.Red, pulse) : locked ? Theme.Line : Theme.Accent;
        using (var pen = new Pen(frame, warnAny ? D(2) : 1))
        using (var path = Theme.Rounded(new RectangleF(0.5f, 0.5f, size.Width - 1.5f, size.Height - 1.5f), D(7)))
            g.DrawPath(pen, path);
        if (rows.Count == 0)
        {
            Theme.Str(g, "No buffs picked for this class", _label, new Rectangle(D(9), D(6), size.Width - D(18), D(16)), Theme.Dim, Theme.Left);
            Theme.Str(g, "right-click ▸ Buffs to watch", _small, new Rectangle(D(9), D(22), size.Width - D(18), D(16)), Theme.Faint,
                Theme.Left);
            return;
        }
        for (var i = 0; i < rows.Count; i++) PaintRow(g, rows[i], D(LineH * i), size.Width, pulse);
    }

    private static bool Warn(AlertRow r) => r.State.Stacks > 0 && r.State.RemainMs <= r.LeadMs;

    private void PaintRow(Graphics g, AlertRow r, int top, int w, double pulse)
    {
        var v = r.State;
        var warn = Warn(r);
        var pad = D(9);
        // the stacks on the right: big diamonds up to five, small ones up to ten, else a number
        var stacksW = 0;
        if (r.MaxStacks is > 1 and <= 10)
        {
            var pip = r.MaxStacks <= 5 ? D(11) : D(7);
            var gap = r.MaxStacks <= 5 ? D(4) : D(2.5f);
            stacksW = r.MaxStacks * pip + (r.MaxStacks - 1) * gap;
            for (var i = 0; i < r.MaxStacks; i++)
            {
                var cx = w - pad - pip / 2f - (r.MaxStacks - 1 - i) * (pip + gap);
                var cy = top + D(14);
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
        }
        else if (v.Stacks > 1)
        {
            stacksW = D(36);
            Theme.Str(g, $"×{v.Stacks}", _label, new Rectangle(w - pad - stacksW, top + D(6), stacksW, D(16)), KitStyle.RedText, Theme.Right);
        }
        Theme.Str(g, r.Name.ToUpperInvariant(), _label, new Rectangle(pad, top + D(6), w - 2 * pad - stacksW - D(6), D(16)), Theme.Dim,
            Theme.Left | TextFormatFlags.EndEllipsis);

        var barY = top + D(25);
        var barH = D(9);
        var timeW = D(44);
        var bar = new Rectangle(pad, barY, w - 2 * pad - timeW, barH);
        using (var back = new SolidBrush(Theme.Panel))
        using (var path = Theme.Rounded(bar, D(3)))
            g.FillPath(back, path);
        if (!r.Seen && v.Stacks == 0)
            Theme.Str(g, "not seen yet – use the skill once", _small, new Rectangle(bar.X, barY - D(3), bar.Width + timeW, barH + D(6)),
                Theme.Faint, Theme.Left);
        else if (v.Stacks > 0 && v.DurationMs > 0)
        {
            var part = Math.Clamp(v.RemainMs / (double)v.DurationMs, 0, 1);
            var color = v.RemainMs > 2 * r.LeadMs ? Theme.Live : v.RemainMs > r.LeadMs ? Theme.Accent : KitStyle.Red;
            var fillW = Math.Max(D(3), (int)(bar.Width * part));
            using var fill = new SolidBrush(color);
            using var path = Theme.Rounded(new Rectangle(bar.X, bar.Y, fillW, bar.Height), D(3));
            g.FillPath(fill, path);
            // where the sound comes
            var markX = bar.X + (int)(bar.Width * Math.Clamp(r.LeadMs / (double)v.DurationMs, 0, 1));
            using var mark = new Pen(Theme.Alpha(Theme.Text, 140), 1);
            g.DrawLine(mark, markX, bar.Y - D(2), markX, bar.Bottom + D(1));
            Theme.Str(g, $"{Sec(v.RemainMs)} s", _value, new Rectangle(bar.Right, barY - D(5), timeW, barH + D(10)),
                warn ? KitStyle.RedText : Theme.Text, Theme.Right);
        }
        else
            Theme.Str(g, "–", _value, new Rectangle(bar.Right, barY - D(5), timeW, barH + D(10)), Theme.Faint, Theme.Right);
    }

    public void Dispose()
    {
        _label.Dispose();
        _value.Dispose();
        _small.Dispose();
    }
}

/// <summary><c>DaevaKit ambush-preview &lt;png&gt; [--class 13] [--buffs id:max,…] [--stacks N] [--remain ms] [--unseen] [--scale %] [--lead ms]
/// [--pcap rec.pcapng --at s]</c>
/// (development): the box as a picture, without a window: the buffs picked for a class (the suggestions when none are
/// saved), each with the same stacks and time left.</summary>
internal static class AmbushPreview
{
    public static int Run(string[] args)
    {
        if (args.Length < 1) return 2;
        long Arg(string name, long fallback) =>
            Array.IndexOf(args, name) is var i and >= 0 && long.TryParse(args.ElementAtOrDefault(i + 1), out var v) ? v : fallback;
        var cls = (int)Arg("--class", 13);
        var watches = BuffPresets.WatchesFor(cls, null, (int)Arg("--lead", 1_500));
        // --buffs id:stacks,id:stacks: other lines than the suggestions (e.g. 130000021:3,130000011:5)
        if (Array.IndexOf(args, "--buffs") is var bi and >= 0 && args.ElementAtOrDefault(bi + 1) is { } list)
            watches = list.Split(',').Select(x => x.Split(':')).Select(p => new WatchedBuff
            {
                Buff = uint.Parse(p[0]), Name = BuffPresets.NameOf(uint.Parse(p[0]), _ => null),
                MaxStacks = p.Length > 1 ? int.Parse(p[1]) : 0, LeadMs = (int)Arg("--lead", 1_500),
            }).ToList();
        // --pcap rec.pcapng --at s: the box at that moment of a recording, as the kit would show it
        if (Array.IndexOf(args, "--pcap") is var pi and >= 0 && args.ElementAtOrDefault(pi + 1) is { } pcap)
        {
            var tracker = new BuffTracker();
            var at = double.TryParse(args.ElementAtOrDefault(Array.IndexOf(args, "--at") + 1), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var a) ? a : double.MaxValue;
            var now = BuffAlertsPreview.Learn(tracker, pcap, at);
            if (Array.IndexOf(args, "--buffs") < 0) watches = BuffPresets.WatchesFor(tracker.Class, null, (int)Arg("--lead", 1_500));
            var live = watches.Select(w => new AlertRow(w.Name, w.MaxStacks, tracker.View(w.Buff, now, w.MaxStacks), w.LeadMs,
                tracker.HasSeen(tracker.Class, w.Buff))).ToList();
            foreach (var r in live) Console.WriteLine($"{r.Name}: {r.State.Stacks} stacks, {r.State.RemainMs} ms left of {r.State.DurationMs}");
            return Save(live);
        }
        var rows = watches.Select((w, i) =>
        {
            var stacks = (int)Arg("--stacks", Math.Max(1, w.MaxStacks));
            var preset = BuffPresets.Find(cls, w.Buff);
            var duration = preset?.DurationMs ?? 7_000;
            var remain = Math.Min(duration, Arg("--remain", 4_200));
            return new AlertRow(w.Name, w.MaxStacks, new BuffState(stacks, stacks > 0 ? remain : 0, duration), w.LeadMs, !args.Contains("--unseen"));
        }).ToList();
        return Save(rows);

        int Save(List<AlertRow> rows)
        {
            using var paint = new BuffAlertsPainter(Arg("--scale", 100) / 100f);
            var size = paint.SizeFor(rows.Count);
            using var bmp = new Bitmap(size.Width, size.Height);
            using (var g = Graphics.FromImage(bmp)) paint.Paint(g, rows, locked: true, tick: 0);
            bmp.Save(args[0], System.Drawing.Imaging.ImageFormat.Png);
            return 0;
        }
    }
}
