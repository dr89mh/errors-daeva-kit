using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using CubeRadar.Core.Capture;
using CubeRadar.Core.Dump;
using CubeRadar.Core.Protocol;
using DaevaKit.Kit;
using DpsMeter.App;
using DpsMeter.Meter;
using SharpPcap;

namespace DaevaKit;

/// <summary>
/// A party list of the kit's own, on top of the game: everyone in your party (and in a raid the rest of the force) with
/// class, name, HP and mana, who is dead and for how long, and who is not in your instance. Everything comes from the
/// game's party list and HP frames, which the kit reads the whole time, so the list is complete when it is switched on.
/// </summary>
internal sealed class PartyModule(KitSettings settings, PartyTracker tracker) : IKitModule
{
    private IKitHost? _host;
    private PartyOverlay? _overlay;
    private PartyOverlay? _force; // the force's own box (empty and hidden unless the force is apart)

    public string Id => "party";

    public string Name => "Party list";

    public string Description =>
        "Your party on top of the game: class, name, HP and mana of everyone, who is dead and for how long, and who is not " +
        "in your instance. In a raid also the other group of the force, in the same box or in one of its own. Shows only " +
        "while you are in a group.";

    public Image Icon { get; } = DrawIcon();

    public bool Running => _overlay is not null;

    public bool Busy => false;

    public string Status
    {
        get
        {
            if (_host is null || _overlay is null) return "off";
            var p = tracker.Snapshot(_host.Now());
            if (!p.InGroup) return "not in a group";
            var dead = p.Party.Concat(p.Force).Count(m => m.Dead);
            return (p.Force.Count > 0 ? $"force of {p.Party.Count + p.Force.Count}" : $"party of {p.Party.Count}") +
                   (dead > 0 ? $" · {dead} dead" : "");
        }
    }

    public IReadOnlyList<KitAction> Actions => _overlay is not null
        ?
        [
            new(settings.PartyLocked ? "Unlock" : "Lock in place", ToggleLock),
            new("Reset position", ResetPositions),
        ]
        : [];

    public void Start(IKitHost host)
    {
        if (_overlay is not null) return;
        _host = host;
        _overlay = new PartyOverlay(host, tracker, settings, FillMenu, forceBox: false);
        _force = new PartyOverlay(host, tracker, settings, FillMenu, forceBox: true);
        foreach (var (o, id, name) in new[] { (_overlay, "party", "Party list"), (_force, "force", "Force list") })
            KitOverlays.Register(new KitOverlay
            {
                Id = id, Name = name, Form = o, Home = o.Home, Save = o.SavePosition, HidesItself = true,
            });
    }

    public void Stop()
    {
        var boxes = new[] { _overlay, _force };
        _overlay = _force = null;
        foreach (var o in boxes)
        {
            if (o is null) continue;
            o.SavePosition();
            o.Close();
            o.Dispose();
        }
    }

    public void OnPacket(RawCapture raw, string iface, string? desc)
    {
        // the kit reads the group frames itself (PartyTracker), also while the list is off
    }

    public void FillMenu(ToolStripItemCollection items)
    {
        items.Clear();
        ToolStripMenuItem Option(string text, bool on, Action<bool> set) => new(text, null, (_, _) =>
        {
            set(!on);
            settings.Save();
            RefreshAll();
        }) { Checked = on };
        items.Add(Option("Show yourself", settings.PartyShowSelf, v => settings.PartyShowSelf = v));
        items.Add(Option("Show the other group of the force (raids)", settings.PartyShowForce, v => settings.PartyShowForce = v));
        items.Add(new ToolStripMenuItem("The force in a box of its own", null, (_, _) => ToggleApart())
        {
            Checked = settings.PartyForceApart, Enabled = settings.PartyShowForce,
        });
        items.Add(Option("Show mana", settings.PartyShowMana, v => settings.PartyShowMana = v));
        items.Add(Option("HP as numbers (24.5k) instead of percent", settings.PartyNumbers, v => settings.PartyNumbers = v));
        items.Add(Option("Only in dungeons and raids", settings.PartyOnlyInstances, v => settings.PartyOnlyInstances = v));
        items.Add(new ToolStripSeparator());
        items.Add(new ToolStripMenuItem("Locked in place (click-through)", null, (_, _) => ToggleLock()) { Checked = settings.PartyLocked });
        items.Add(new ToolStripMenuItem("Reset position", null, (_, _) => ResetPositions()));
    }

    private void RefreshAll()
    {
        _overlay?.RefreshList(force: true);
        _force?.RefreshList(force: true);
    }

    /// <summary>The force in its own box or back in the party list. The first time the box goes right next to the list
    /// (or below it, when there is no room).</summary>
    private void ToggleApart()
    {
        settings.PartyForceApart = !settings.PartyForceApart;
        if (settings.PartyForceApart && settings.PartyForceX is null && _overlay is { } o && _force is { } f)
        {
            var gap = (int)Math.Round(6 * o.DeviceDpi / 96f);
            var right = new Rectangle(o.Right + gap, o.Top, f.Width, Math.Max(f.Height, o.Height));
            f.Location = KitOverlays.OnSomeScreen(right) ? right.Location : new Point(o.Left, o.Bottom + gap);
            f.SavePosition();
        }
        settings.Save();
        RefreshAll();
    }

    private void ResetPositions()
    {
        if (_overlay is null)
        {
            // switched off: the next switch-on starts at the home places
            settings.PartyX = settings.PartyY = settings.PartyForceX = settings.PartyForceY = null;
            settings.Save();
        }
        _overlay?.ResetPosition();
        _force?.ResetPosition();
    }

    private void ToggleLock()
    {
        settings.PartyLocked = !settings.PartyLocked;
        settings.Save();
        _overlay?.ApplyLock();
        _force?.ApplyLock();
    }

    private static Bitmap DrawIcon()
    {
        var b = new Bitmap(48, 48);
        using var g = Graphics.FromImage(b);
        Theme.Setup(g);
        using var back = new SolidBrush(Theme.Header);
        using (var path = Theme.Rounded(new RectangleF(1, 1, 46, 46), 10)) g.FillPath(back, path);
        // four HP bars, one low
        var fill = new[] { 1.0, 0.8, 0.35, 0.95 };
        for (var i = 0; i < fill.Length; i++)
        {
            var y = 9 + i * 8;
            using (var empty = new SolidBrush(Theme.Line)) g.FillRectangle(empty, 9, y, 30, 5);
            using var bar = new SolidBrush(PartyPainter.HpColor(fill[i]));
            g.FillRectangle(bar, 9, y, (int)(30 * fill[i]), 5);
        }
        return b;
    }
}

/// <summary>What a box of the party list shows (the module's options): the own party, the rest of the force, or both.</summary>
internal readonly record struct PartyOptions(bool Self, bool Party, bool Force, bool Mana, bool Numbers)
{
    /// <summary>The options of the party list, or of the force's own box (<paramref name="forceBox"/>; that one shows
    /// nothing unless the force is to be apart).</summary>
    public static PartyOptions Of(KitSettings s, bool forceBox = false)
    {
        var apart = s.PartyShowForce && s.PartyForceApart;
        return new(s.PartyShowSelf, !forceBox, forceBox ? apart : s.PartyShowForce && !apart, s.PartyShowMana, s.PartyNumbers);
    }
}

/// <summary>Draws the party list (the overlay and the preview).</summary>
internal sealed class PartyPainter : IDisposable
{
    public static readonly Color Back = Color.FromArgb(16, 18, 23);
    private static readonly Color Empty = Color.FromArgb(34, 38, 48);
    private static readonly Color Mana = Color.FromArgb(70, 140, 235);
    private static readonly Color DeadBack = Color.FromArgb(70, 22, 26);

    private readonly float _scale;
    private readonly Font _name, _value, _head, _tag;

    public PartyPainter(float scale)
    {
        _scale = scale;
        _name = Theme.Ui(9f, FontStyle.Bold);
        _value = Theme.Ui(8.5f, FontStyle.Bold);
        _head = Theme.Ui(7.5f, FontStyle.Bold);
        _tag = Theme.Ui(7f);
    }

    public int D(float v) => (int)Math.Round(v * _scale);

    public int Width => D(220);

    private int Pad => D(6);
    private int HeadH => D(17);
    private int RowH(PartyOptions o) => D(o.Mana ? 25 : 22);

    /// <summary>Green while the HP are fine, yellow below half, red below a quarter.</summary>
    public static Color HpColor(double share) => share >= 0.5 ? Color.FromArgb(64, 178, 96) :
        share >= 0.25 ? Color.FromArgb(226, 176, 52) : Color.FromArgb(220, 70, 64);

    /// <summary>The rows as drawn: the own party, then the rest of the force.</summary>
    public static (IReadOnlyList<KitPartyMember> Party, IReadOnlyList<KitPartyMember> Force) Rows(KitParty p, PartyOptions o) =>
        (o.Party ? p.Party.Where(m => o.Self || !m.Self).ToList() : [], o.Force ? p.Force : []);

    public Size Measure(KitParty p, PartyOptions o)
    {
        var (party, force) = Rows(p, o);
        var h = Pad;
        if (party.Count > 0) h += HeadH + party.Count * RowH(o);
        if (force.Count > 0) h += (party.Count > 0 ? D(4) : 0) + HeadH + force.Count * RowH(o);
        return new Size(Width, Math.Max(h + Pad - D(2), D(30)));
    }

    public void Paint(Graphics g, KitParty p, PartyOptions o, long now, bool locked)
    {
        Theme.Setup(g);
        var size = Measure(p, o);
        using (var back = new SolidBrush(Back)) g.FillRectangle(back, 0, 0, size.Width, size.Height);
        using (var pen = new Pen(locked ? Theme.Line : Theme.Alpha(KitStyle.Red, 150)))
        using (var path = Theme.Rounded(new RectangleF(0.5f, 0.5f, size.Width - 1, size.Height - 1), D(7)))
            g.DrawPath(pen, path);
        var (party, force) = Rows(p, o);
        var own = p.Party.FirstOrDefault(m => m.Self)?.Server ?? 0;
        var y = Pad;
        if (party.Count > 0)
        {
            Head(g, ref y, p.Force.Count > 0 ? "YOUR GROUP" : "PARTY", party);
            foreach (var m in party) Row(g, ref y, m, o, now, own);
        }
        if (force.Count > 0)
        {
            if (party.Count > 0) y += D(4);
            Head(g, ref y, "FORCE", force);
            foreach (var m in force) Row(g, ref y, m, o, now, own);
        }
    }

    private void Head(Graphics g, ref int y, string title, IReadOnlyList<KitPartyMember> rows)
    {
        var r = new Rectangle(Pad + D(2), y, Width - 2 * Pad - D(4), HeadH);
        Theme.Str(g, title, _head, r, Theme.Dim, Theme.Left);
        var dead = rows.Count(m => m.Dead);
        var away = rows.Count(m => !m.Here && !m.Self);
        var note = dead > 0 ? $"{dead} dead" : away > 0 ? $"{away} not here" : $"{rows.Count}";
        Theme.Str(g, note, _head, r, dead > 0 ? Theme.Danger : Theme.Faint, Theme.Right);
        y += HeadH;
    }

    private void Row(Graphics g, ref int y, KitPartyMember m, PartyOptions o, long now, ushort ownServer)
    {
        var rowH = RowH(o);
        var icon = D(18);
        var bar = new Rectangle(Pad + icon + D(4), y + D(2), Width - 2 * Pad - icon - D(4), D(18));
        var cls = ClassInfo.FromJob(m.Job);
        if (cls > 0) ClassIcons.Draw(g, cls, new Rectangle(Pad, bar.Y, icon, icon));
        else
            using (var dot = new SolidBrush(Theme.Faint))
                g.FillEllipse(dot, Pad + icon / 2 - D(3), bar.Y + icon / 2 - D(3), D(6), D(6));

        var share = m.HpShare;
        var radius = D(4);
        using (var path = Theme.Rounded(bar, radius))
        using (var empty = new SolidBrush(m.Dead ? DeadBack : Empty))
        {
            g.FillPath(empty, path);
            if (m.Here && !m.Dead && !double.IsNaN(share) && share > 0)
            {
                var state = g.Save();
                g.SetClip(path);
                using var fill = new LinearGradientBrush(bar, HpColor(share), Theme.Mix(HpColor(share), Color.Black, 0.35),
                    LinearGradientMode.Vertical);
                g.FillRectangle(fill, bar.X, bar.Y, Math.Max(1, (int)Math.Round(bar.Width * share)), bar.Height);
                g.Restore(state);
            }
            if (m.Self)
                using (var pen = new Pen(Theme.Alpha(Theme.Accent, 170)))
                    g.DrawPath(pen, path);
        }

        // right: HP, "dead 0:12" or "not here"; left: the name (and the server when it is not yours)
        string value;
        var valueColor = Theme.Text;
        if (m.Dead)
        {
            var s = m.DeadSinceMs > 0 ? Math.Max(0, (now - m.DeadSinceMs) / 1000) : -1;
            value = s >= 0 ? $"dead {s / 60}:{s % 60:00}" : "dead";
            valueColor = KitStyle.RedText;
        }
        else if (!m.Here)
        {
            value = "not here";
            valueColor = Theme.Faint;
        }
        else if (double.IsNaN(share)) value = "–";
        else value = o.Numbers ? Amount(m.Hp) : $"{share * 100:0}%";
        var inner = Rectangle.Inflate(bar, -D(6), 0);
        var valueWidth = TextRenderer.MeasureText(g, value, _value, inner.Size, TextFormatFlags.NoPadding).Width;
        Theme.StrShadow(g, value, _value, inner, valueColor, Theme.Right);
        var tag = m.Server != 0 && ownServer != 0 && m.Server != ownServer ? Servers.Short(m.Server) : null;
        var nameRect = new Rectangle(inner.X, inner.Y, Math.Max(0, inner.Width - valueWidth - D(6)), inner.Height);
        var nameColor = !m.Here && !m.Self ? Theme.Dim : m.Dead ? Theme.Dim : Theme.Text;
        Theme.StrShadow(g, m.Name, _name, nameRect, nameColor, Theme.Left | TextFormatFlags.EndEllipsis);
        if (tag is not null)
        {
            var nameWidth = TextRenderer.MeasureText(g, m.Name, _name, nameRect.Size, TextFormatFlags.NoPadding).Width;
            var tagRect = new Rectangle(nameRect.X + nameWidth + D(5), nameRect.Y, nameRect.Right - nameRect.X - nameWidth - D(5), nameRect.Height);
            if (tagRect.Width > D(20)) Theme.StrShadow(g, tag, _tag, tagRect, Theme.Dim, Theme.Left);
        }

        if (o.Mana && m.Here && !m.Dead && !double.IsNaN(m.MpShare))
        {
            var mana = new Rectangle(bar.X + D(1), bar.Bottom + D(2), bar.Width - D(2), D(3));
            using (var empty = new SolidBrush(Empty)) g.FillRectangle(empty, mana);
            using var fill = new SolidBrush(Mana);
            g.FillRectangle(fill, mana.X, mana.Y, (int)Math.Round(mana.Width * m.MpShare), mana.Height);
        }
        y += rowH;
    }

    /// <summary>HP as the kit writes numbers (English): 32.3k, 1.25M.</summary>
    public static string Amount(long v)
    {
        var c = CultureInfo.InvariantCulture;
        return v >= 1_000_000 ? (v / 1_000_000.0).ToString(v >= 10_000_000 ? "0.0" : "0.00", c) + "M"
            : v >= 10_000 ? (v / 1000.0).ToString(v >= 100_000 ? "0" : "0.0", c) + "k"
            : v.ToString("#,0", c);
    }

    public void Dispose()
    {
        _name.Dispose();
        _value.Dispose();
        _head.Dispose();
        _tag.Dispose();
    }
}

/// <summary>The party list on top of the game: borderless, never takes the focus; shows only while you are in a group
/// and the game (or the kit) is in front.</summary>
internal sealed class PartyOverlay : Form
{
    private readonly IKitHost _host;
    private readonly PartyTracker _tracker;
    private readonly KitSettings _settings;
    private readonly Action<ToolStripItemCollection> _fillMenu;
    private readonly bool _forceBox;
    private readonly PartyPainter _paint;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly ContextMenuStrip _menu = Theme.Menu();
    private KitParty _party = KitParty.Empty;
    private int _shown = -1;
    private long _paintedSecond;
    private Point? _press;
    private Point _grab;
    private bool _dragging;

    public PartyOverlay(IKitHost host, PartyTracker tracker, KitSettings settings, Action<ToolStripItemCollection> fillMenu,
        bool forceBox)
    {
        _host = host;
        _tracker = tracker;
        _settings = settings;
        _fillMenu = fillMenu;
        _forceBox = forceBox;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = PartyPainter.Back;
        Opacity = 0.92;
        DoubleBuffered = true;
        Text = forceBox ? "Errors Daeva Kit – force list" : "Errors Daeva Kit – party list";
        _paint = new PartyPainter(DeviceDpi / 96f);
        RefreshList(force: true);
        Location = Place();
        _timer = new System.Windows.Forms.Timer { Interval = 250 };
        _timer.Tick += (_, _) => RefreshList(force: false);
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
        if (IsHandleCreated) Theme.ClickThrough(Handle, _settings.PartyLocked);
        Invalidate();
    }

    /// <summary>The latest group from the tracker: size, picture (when something changed or a death timer ticks) and
    /// whether it shows at all.</summary>
    public void RefreshList(bool force)
    {
        _party = _tracker.Snapshot(_host.Now());
        var options = Options;
        var size = _paint.Measure(_party, options);
        if (Size != size)
        {
            Size = size;
            using var path = Theme.Rounded(new RectangleF(0, 0, size.Width, size.Height), _paint.D(7));
            Region?.Dispose();
            Region = new Region(path);
            force = true;
        }
        var second = _host.Now() / 1000;
        if (force || _party.Version != _shown || second != _paintedSecond && _party.Party.Concat(_party.Force).Any(m => m.Dead))
        {
            _shown = _party.Version;
            _paintedSecond = second;
            Invalidate();
        }
        UpdateVisibility();
    }

    private void UpdateVisibility()
    {
        var (party, rest) = PartyPainter.Rows(_party, Options);
        var group = _party.InGroup && party.Count + rest.Count > 0;
        var overGame = !_host.Live || GameFront.GameOrKitInFront() && !KitOverlays.Hidden &&
            !(_settings.PartyOnlyInstances && !KitZones.IsInstance(_host.Zone));
        var show = group && overGame || _menu.Visible || _dragging;
        if (show && !Visible) Show();
        else if (!show && Visible) Hide();
    }

    private PartyOptions Options => PartyOptions.Of(_settings, _forceBox);

    /// <summary>Left edge of the main screen, a bit above the middle; the force's box right next to it.</summary>
    public Point Home()
    {
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        var x = area.X + _paint.D(8) + (_forceBox ? _paint.Width + _paint.D(6) : 0);
        return new Point(x, area.Y + area.Height * 2 / 5);
    }

    private (int? X, int? Y) Saved
    {
        get => _forceBox ? (_settings.PartyForceX, _settings.PartyForceY) : (_settings.PartyX, _settings.PartyY);
        set
        {
            if (_forceBox) (_settings.PartyForceX, _settings.PartyForceY) = value;
            else (_settings.PartyX, _settings.PartyY) = value;
        }
    }

    private Point Place()
    {
        var p = Saved is ({ } x, { } y) ? new Point(x, y) : Home();
        return Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(new Rectangle(p, Size))) ? p : Home();
    }

    public void ResetPosition()
    {
        Saved = (null, null);
        Location = Place();
        _settings.Save();
    }

    public void SavePosition()
    {
        if (Saved == (Left, Top)) return;
        Saved = (Left, Top);
        _settings.Save();
    }

    protected override void OnPaint(PaintEventArgs e) =>
        _paint.Paint(e.Graphics, _party, Options, _host.Now(), _settings.PartyLocked);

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
        if (_press is not { } start || e.Button != MouseButtons.Left) return;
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

/// <summary><c>DaevaKit party-preview &lt;recording&gt; &lt;png&gt; [--at S] [--every S] [--numbers] [--apart] [--anon]</c>
/// (development): the party list as it was S seconds into a recording, as a picture and as text, without a window.
/// <c>--every S</c> prints the group every S seconds of the recording, <c>--apart</c> draws the force's own box as well
/// (<c>&lt;png&gt;-force.png</c>), <c>--anon</c> draws made-up names.</summary>
internal static class PartyPreview
{
    public static int Run(string[] args)
    {
        if (args.Length < 2) return 2;
        double at = double.MaxValue, every = 0;
        for (var i = 2; i < args.Length - 1; i++)
        {
            if (args[i] == "--at") at = double.Parse(args[i + 1], CultureInfo.InvariantCulture);
            if (args[i] == "--every") every = double.Parse(args[i + 1], CultureInfo.InvariantCulture);
        }
        var tracker = new PartyTracker();
        long first = 0, last = 0, nextPrint = 0;
        var w = Console.Out;
        using (var session = new DumpSession(OpcodeBook.Empty, new DumpOptions { WriteHeartbeats = false }, jsonlPath: null))
        {
            session.Tap = (GameFlow flow, in FrameMeta meta, ReadOnlySpan<byte> body) =>
            {
                var t = flow.TimeMs;
                if (first == 0)
                {
                    first = t;
                    nextPrint = t;
                }
                if ((t - first) / 1000.0 > at) return;
                last = t;
                var kind = Op.KindOf(meta.Opcode);
                if (PartyTracker.Wants(kind)) tracker.OnFrame(kind, body, t);
                if (every > 0 && t >= nextPrint)
                {
                    nextPrint = t + (long)(every * 1000);
                    w.WriteLine($"{(t - first) / 1000.0,7:0.0}s  {Line(tracker.Snapshot(t), t)}");
                }
            };
            CaptureFileSource.ReadAll(args[0], raw => session.OnPacket(raw, "replay"));
        }
        var p = tracker.Snapshot(last);
        if (args.Contains("--anon"))
        {
            // made-up names for pictures in the docs
            string[] names = ["Aelin", "Brannoc", "Cyra", "Dravon", "Elowen", "Faelar", "Garrick", "Hesper", "Ilyra", "Jorund", "Kael", "Lysa"];
            var k = 0;
            KitPartyMember Anon(KitPartyMember m) => m with { Name = names[k++ % names.Length] };
            p = p with { Party = p.Party.Select(Anon).ToList(), Force = p.Force.Select(Anon).ToList() };
        }
        w.WriteLine($"at {(last - first) / 1000.0:0.0}s: {(p.InGroup ? "" : "not in a group, ")}version {p.Version}");
        foreach (var (title, rows) in new[] { ("party", p.Party), ("force", p.Force) })
            foreach (var m in rows)
                w.WriteLine($"  {title,-5} slot {m.Slot,2} {m.Name,-14} {Servers.Short(m.Server) ?? m.Server.ToString(),-4} " +
                            $"{ClassInfo.Tag(ClassInfo.FromJob(m.Job)),-3} {(m.Here ? $"{m.Hp}/{m.MaxHp} mp {m.Mp}/{m.MaxMp}" : "not here")}" +
                            $"{(m.Dead ? $" DEAD since {(last - m.DeadSinceMs) / 1000}s" : "")} lv {m.Level} il {m.ItemLevel} cp {m.Power}" +
                            $"{(m.Party != 0 ? $" party {m.Party:x}" : "")}{(m.Self ? " (you)" : "")}");
        using var paint = new PartyPainter(1f);
        var numbers = args.Contains("--numbers");
        var apart = args.Contains("--apart");
        void Picture(PartyOptions options, string file)
        {
            var size = paint.Measure(p, options);
            using var bmp = new Bitmap(size.Width, size.Height);
            using (var g = Graphics.FromImage(bmp)) paint.Paint(g, p, options, last, locked: false);
            bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
            w.WriteLine("picture: " + file);
        }
        Picture(new PartyOptions(true, true, !apart, true, numbers), args[1]);
        if (apart)
            Picture(new PartyOptions(true, false, true, true, numbers),
                Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[1]))!, Path.GetFileNameWithoutExtension(args[1]) + "-force.png"));
        return 0;
    }

    private static string Line(KitParty p, long now) => !p.InGroup
        ? "-"
        : string.Join("  ", p.Party.Concat(p.Force).Select(m =>
            $"{m.Name}{(m.Self ? "*" : "")}{(p.Force.Contains(m) ? "(f)" : "")}:" +
            (m.Dead ? "DEAD" : !m.Here ? "away" : double.IsNaN(m.HpShare) ? "?" : $"{m.HpShare * 100:0}%")));
}
