using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using DaevaKit.Kit;
using DpsMeter.App;
using DpsMeter.Meter;
using DpsMeter.Protocol;
using SharpPcap;

namespace DaevaKit;

/// <summary>
/// Damage numbers of the kit's own, on top of the game: the user's hits pop up as numbers, clearer than the game's
/// own: the hits of one skill within a moment add up to one number with the skill's icon ("45.2k ×3"), new numbers
/// pop in with a spring and push the older ones up so nothing overlaps, critical hits are bigger and gold with a short
/// flash, heals green on the right, damage taken red on the left. The hits come from the DPS meter's engine, which
/// reads the game the whole time.
/// </summary>
internal sealed class CombatTextModule(KitSettings settings, Func<MeterEngine?> engine) : IKitModule
{
    private CombatTextOverlay? _overlay;
    private CombatColorsForm? _colors;

    public string Id => "combat";

    public string Name => "Damage numbers";

    public string Description =>
        "Your hits as numbers popping up over the game, clearer than the game's own: the hits of one skill add up to one " +
        "number with its icon, critical hits stand out in gold, heals in green, damage you take in red.";

    public Image Icon { get; } = DrawIcon();

    public bool Running => _overlay is not null;

    public bool Busy => false;

    public string Status => _overlay is null ? "off" : settings.CombatLocked ? "on" : "unlocked: drag it into place, then lock it";

    public IReadOnlyList<KitAction> Actions => _overlay is { } o
        ?
        [
            new(settings.CombatLocked ? "Unlock to move" : "Lock in place", ToggleLock),
            new("Show a test", o.Demo),
        ]
        : [];

    public void Start(IKitHost host)
    {
        if (_overlay is not null) return;
        _overlay = new CombatTextOverlay(host, settings, engine, FillMenu);
        var o = _overlay;
        KitOverlays.Register(new KitOverlay
        {
            Id = "combat", Name = "Damage numbers", Form = o, Home = o.Home, Save = o.SavePosition, HidesItself = true,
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
        // the hits come from the DPS meter's engine (see CombatTextOverlay)
    }

    public void FillMenu(ToolStripItemCollection items)
    {
        items.Clear();
        var o = _overlay; // null: switched off, the settings are only saved
        ToolStripMenuItem Option(string text, bool on, Action<bool> set) => new(text, null, (_, _) =>
        {
            set(!on);
            settings.Save();
            o?.ApplySettings();
        }) { Checked = on };
        items.Add(Option("Heals (green, on the right)", settings.CombatHeals, v => settings.CombatHeals = v));
        items.Add(Option("Damage you take (red, on the left)", settings.CombatTaken, v => settings.CombatTaken = v));
        items.Add(Option("Damage over time (ticks)", settings.CombatTicks, v => settings.CombatTicks = v));
        items.Add(Option("Short numbers (12.4k instead of 12,431)", settings.CombatShort, v => settings.CombatShort = v));
        items.Add(Option("Skill icons", settings.CombatIcons, v => settings.CombatIcons = v));
        var motion = new ToolStripMenuItem("Movement");
        foreach (var (label, value) in new[]
                 {
                     ("Straight up", "stack"), ("Up in an arc to the side", "arc"), ("Up and out to both sides (V)", "spread"),
                     ("Fountain (thrown left and right)", "fountain"),
                 })
            motion.DropDownItems.Add(new ToolStripMenuItem(label, null, (_, _) =>
            {
                settings.CombatMotion = value;
                settings.Save();
                o?.ApplySettings();
            }) { Checked = CombatTextOptions.MotionOf(settings.CombatMotion) == CombatTextOptions.MotionOf(value) });
        items.Add(motion);
        var size = new ToolStripMenuItem("Size");
        foreach (var (label, value) in new[] { ("Small", 0.8), ("Normal", 1.0), ("Large", 1.25), ("Very large", 1.5) })
            size.DropDownItems.Add(new ToolStripMenuItem(label, null, (_, _) =>
            {
                settings.CombatScale = value;
                settings.Save();
                o?.ApplySettings();
            }) { Checked = Math.Abs(settings.CombatScale - value) < 0.01 });
        items.Add(size);
        items.Add(new ToolStripMenuItem("Colours …", null, (_, _) => OpenColors()));
        items.Add(new ToolStripSeparator());
        if (o is null)
        {
            items.Add(new ToolStripMenuItem("Reset position", null, (_, _) =>
            {
                settings.CombatX = settings.CombatY = null;
                settings.Save();
            }));
            return;
        }
        items.Add(new ToolStripMenuItem("Show a test", null, (_, _) => o.Demo()));
        items.Add(new ToolStripMenuItem(settings.CombatLocked ? "Unlock to move" : "Lock in place (click-through)", null,
            (_, _) => ToggleLock()) { Checked = settings.CombatLocked });
        items.Add(new ToolStripMenuItem("Reset position", null, (_, _) => o.ResetPosition()));
    }

    /// <summary>The colour window (one at a time).</summary>
    private void OpenColors()
    {
        if (_colors is { IsDisposed: false })
        {
            _colors.Activate();
            return;
        }
        // switched off: the colours are saved, the test needs the numbers switched on
        _colors = new CombatColorsForm(settings, () => _overlay?.ApplySettings(), () => _overlay?.Demo());
        _colors.FormClosed += (_, _) => _colors = null;
        _colors.Show();
    }

    private void ToggleLock()
    {
        settings.CombatLocked = !settings.CombatLocked;
        settings.Save();
        _overlay?.ApplyLock();
    }

    private static Bitmap DrawIcon()
    {
        var b = new Bitmap(48, 48);
        using var g = Graphics.FromImage(b);
        Theme.Setup(g);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var back = new SolidBrush(Theme.Header))
        using (var path = Theme.Rounded(new RectangleF(1, 1, 46, 46), 10))
            g.FillPath(back, path);
        using var family = CombatTextPainter.NumberFamily();
        void Number(string text, float em, float y, Color fill, Color line)
        {
            using var p = new GraphicsPath();
            p.AddString(text, family, 0, em, PointF.Empty, StringFormat.GenericTypographic);
            var r = p.GetBounds();
            using (var m = new Matrix())
            {
                m.Translate(24 - r.X - r.Width / 2, y - r.Y - r.Height / 2);
                p.Transform(m);
            }
            using (var pen = new Pen(line, 3) { LineJoin = LineJoin.Round }) g.DrawPath(pen, p);
            using var brush = new SolidBrush(fill);
            g.FillPath(brush, p);
        }
        Number("12k", 13, 14, Color.FromArgb(235, 236, 240), Color.FromArgb(10, 10, 14));
        Number("48k", 19, 32, Color.FromArgb(255, 205, 80), Color.FromArgb(70, 30, 0));
        return b;
    }
}

internal static class CombatTextSettings
{
    public static CombatTextOptions Of(KitSettings s) =>
        new(s.CombatHeals, s.CombatTaken, s.CombatTicks, s.CombatShort, s.CombatIcons, CombatTextOptions.MotionOf(s.CombatMotion));
}

/// <summary>Draws the numbers: outlined heavy digits, a spring when they come and when a hit is added, gold with a flash
/// for critical hits.</summary>
internal sealed class CombatTextPainter : IDisposable
{
    /// <summary>The colours (ours, or the user's own).</summary>
    public CombatPalette Palette { get; set; } = CombatPalette.Default;

    private CombatPalette P => Palette;

    /// <summary>A dark edge in the hue of the fill: the digits stay readable on any background.</summary>
    private static Color Edge(Color fill) => Theme.Mix(fill, Color.Black, 0.86);

    private readonly float _k;
    private readonly FontFamily _family;

    public CombatTextPainter(float scale)
    {
        _k = scale;
        _family = NumberFamily();
    }

    /// <summary>A heavy font for the digits (Segoe UI Black, part of Windows 10 and 11).</summary>
    public static FontFamily NumberFamily()
    {
        try
        {
            return new FontFamily("Segoe UI Black");
        }
        catch (ArgumentException)
        {
            return new FontFamily("Segoe UI");
        }
    }

    public float D(float v) => v * _k;

    public Size Size => new((int)D(600), (int)D(340));

    private float Bottom => D(300);

    /// <summary>How high a column may grow above its bottom.</summary>
    public float Limit => Bottom - D(12);

    private float ColumnX(PopKind k) => k switch
    {
        PopKind.Taken => D(105),
        PopKind.Heal => D(495),
        _ => D(300),
    };

    public float Height(CombatLine l) =>
        D(l.Small ? 22 : l.Big ? 58 : l.Crit ? 37 : l.Periodic ? 24 : l.Miss ? 24 : l.Kind == PopKind.Damage ? 33 : 28);

    private float Em(CombatLine l) =>
        D(l.Small ? 14 : l.Miss ? 15 : l.Periodic ? 16 : l.Kind == PopKind.Damage ? l.Big ? 34 : l.Crit ? 25 : 22 : l.Crit ? 22 : 19);

    /// <summary>A number rises a little while it is shown, and some more while it fades.</summary>
    public float Drift(CombatLine l, double now) =>
        D(10) * (float)EaseOut(Math.Min(1, (now - l.Born) / 1.2)) + D(18) * (float)CombatTextState.Fading(l, now);

    public static string Amount(long v, bool shortNumbers)
    {
        var c = CultureInfo.InvariantCulture;
        if (!shortNumbers || v < 10_000) return v.ToString("#,0", c);
        if (v < 1_000_000) return (v / 1000.0).ToString(v < 100_000 ? "0.0" : "0", c) + "k";
        return (v / 1_000_000.0).ToString("0.00", c) + "M";
    }

    public static string Text(CombatLine l, CombatTextOptions o) => l.Miss
        ? l.Kind == PopKind.Taken ? "Evaded" : "Miss"
        : l.Kind switch
        {
            PopKind.Heal => "+" + Amount(l.Amount, o.Short),
            PopKind.Taken => "−" + Amount(l.Amount, o.Short),
            _ => Amount(l.Amount, o.Short),
        };

    /// <summary>Everything on screen. <paramref name="frame"/>: the box to place it (unlocked).</summary>
    public void Draw(Graphics g, CombatTextState s, double now, CombatTextOptions o, Func<uint, Image?> icon, bool frame)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        if (frame) Frame(g, o);
        if (o.Motion == CombatMotion.Fountain) Separate(s, now, o);
        foreach (var l in s.Lines) Line(g, l, now, o, icon);
    }

    private void Frame(Graphics g, CombatTextOptions o)
    {
        var r = new RectangleF(D(2), D(2), Size.Width - D(4), Size.Height - D(4));
        using (var path = Theme.Rounded(r, D(10)))
        {
            using (var fill = new SolidBrush(Color.FromArgb(70, 8, 10, 16))) g.FillPath(fill, path);
            using var pen = new Pen(Color.FromArgb(200, Theme.Accent), D(1.5f)) { DashStyle = DashStyle.Dash };
            g.DrawPath(pen, path);
        }
        using var font = new Font("Segoe UI", D(9), FontStyle.Bold, GraphicsUnit.Pixel);
        using var dim = new SolidBrush(Color.FromArgb(210, 220, 224, 232));
        var center = new StringFormat { Alignment = StringAlignment.Center };
        g.DrawString("Damage numbers: drag to move, right-click for options, lock it when it sits right", font, dim,
            new RectangleF(0, D(10), Size.Width, D(20)), center);
        var columns = new List<(PopKind, string)> { (PopKind.Damage, "your damage") };
        if (o.Heals) columns.Add((PopKind.Heal, "heals"));
        if (o.Taken) columns.Add((PopKind.Taken, "damage taken"));
        using var faint = new SolidBrush(Color.FromArgb(150, 220, 224, 232));
        foreach (var (kind, label) in columns)
            g.DrawString(label, font, faint, new RectangleF(ColumnX(kind) - D(90), Bottom - D(2), D(180), D(16)), center);
    }

    private void Line(Graphics g, CombatLine l, double now, CombatTextOptions o, Func<uint, Image?> icon)
    {
        var age = now - l.Born;
        var alpha = CombatTextState.Alpha(l, now) * Math.Min(1, age / 0.07);
        if (alpha <= 0.01) return;
        var fading = CombatTextState.Fading(l, now);
        var pulse = l.Pulse >= 0 && now - l.Pulse < 0.16 ? 1 + 0.09 * (1 - (now - l.Pulse) / 0.16) : 1;
        var bigAge = now - l.BigAt;
        var scale = (float)(PopIn(age, l.Big && l.BigAt <= l.Born) * pulse * (1 - 0.1 * fading));
        if (l.Big && l.BigAt > l.Born) scale *= (float)(0.75 + 0.25 * PopIn(bigAge, true)); // became big: a second spring
        var shake = l.Big && bigAge < 0.16 ? (float)(Math.Sin(bigAge * 95) * D(3f) * (1 - bigAge / 0.16)) : 0;

        using var text = new GraphicsPath();
        text.AddString(Text(l, o), _family, 0, Em(l), PointF.Empty, StringFormat.GenericTypographic);
        var tb = text.GetBounds();
        var suffix = l.Hits > 1 ? "×" + l.Hits : (l.Flags & HitFlags.Block) != 0 ? "block" : (l.Flags & HitFlags.Parry) != 0 ? "parry" : null;
        using var tail = new GraphicsPath();
        if (suffix is not null) tail.AddString(suffix, _family, 0, Em(l) * 0.55f, PointF.Empty, StringFormat.GenericTypographic);
        var sb = suffix is not null ? tail.GetBounds() : RectangleF.Empty;
        var img = o.Icons && !l.Miss ? icon(l.Skill) : null;
        var iconSize = img is not null ? Height(l) * 0.74f : 0;
        var gap = img is not null ? D(6) : 0;
        var tailGap = suffix is not null ? D(4) : 0;
        // the marks after it: ◆ perfect, ⚡ double, with how many when it is several hits
        var marks = new List<(bool Perfect, int Count)>();
        if (l.Perfects > 0 && !l.Miss) marks.Add((true, l.Perfects));
        if (l.Doubles > 0 && !l.Miss) marks.Add((false, l.Doubles));
        var markSize = Em(l) * 0.62f;
        var markPaths = new List<GraphicsPath?>();
        float marksWidth = 0;
        foreach (var (_, count) in marks)
        {
            GraphicsPath? number = null;
            if (l.Hits > 1)
            {
                number = new GraphicsPath();
                number.AddString(count.ToString(CultureInfo.InvariantCulture), _family, 0, Em(l) * 0.5f, PointF.Empty, StringFormat.GenericTypographic);
            }
            markPaths.Add(number);
            marksWidth += D(5) + markSize + (number is not null ? D(1.5f) + number.GetBounds().Width : 0);
        }
        var total = iconSize + gap + tb.Width + tailGap + sb.Width + marksWidth;

        var state = g.Save();
        var at = Position(l, now, o);
        g.TranslateTransform(at.X + shake, at.Y);
        g.ScaleTransform(scale, scale);
        var x = -total / 2;
        var burstAge = l.Big ? bigAge : age;
        if ((l.Big || l.Crit && l.Kind != PopKind.Damage) && burstAge < 0.45) Burst(g, burstAge, Math.Max(total, D(60)), Height(l), alpha, l.Kind);
        if (img is not null)
        {
            var r = new RectangleF(x, -iconSize / 2, iconSize, iconSize);
            using var attributes = new ImageAttributes();
            attributes.SetColorMatrix(new ColorMatrix { Matrix33 = (float)alpha });
            g.DrawImage(img, Rectangle.Round(r), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, attributes);
            using var edge = new Pen(Color.FromArgb(A(alpha * 200), 0, 0, 0), D(1.2f));
            g.DrawRectangle(edge, r.X, r.Y, r.Width, r.Height);
        }
        x += iconSize + gap;
        using (var m = new Matrix())
        {
            m.Translate(x - tb.X, -tb.Y - tb.Height / 2);
            text.Transform(m);
        }
        var (fill, line) = Colors(l);
        if (l.Big || l.Crit && l.Kind != PopKind.Damage)
        {
            var glow = l.Kind == PopKind.Damage ? Theme.Mix(P.Big, P.Crit, 0.5) : fill;
            using var halo = new Pen(Color.FromArgb(A(alpha * 95), glow), D(9)) { LineJoin = LineJoin.Round };
            g.DrawPath(halo, text);
        }
        using (var outline = new Pen(Color.FromArgb(A(alpha * 230), line), D(l.Big ? 4.8f : l.Crit ? 4f : 3.6f)) { LineJoin = LineJoin.Round })
            g.DrawPath(outline, text);
        var area = text.GetBounds();
        using (Brush brush = l.Crit && l.Kind == PopKind.Damage
                   ? new LinearGradientBrush(new RectangleF(area.X, area.Y - 1, area.Width, area.Height + 2),
                       Color.FromArgb(A(alpha * 255), Theme.Mix(P.Crit, Color.White, 0.6)), Color.FromArgb(A(alpha * 255), P.Crit),
                       LinearGradientMode.Vertical)
                   : new SolidBrush(Color.FromArgb(A(alpha * 255), fill)))
            g.FillPath(brush, text);
        if (suffix is not null)
        {
            using (var m = new Matrix())
            {
                // after the number, its bottom on the number's bottom
                m.Translate(area.Right + tailGap - sb.X, area.Bottom - sb.Bottom);
                tail.Transform(m);
            }
            using (var outline = new Pen(Color.FromArgb(A(alpha * 210), line), D(2.6f)) { LineJoin = LineJoin.Round })
                g.DrawPath(outline, tail);
            using var brush = new SolidBrush(Color.FromArgb(A(alpha * 235), Theme.Mix(fill, Color.White, 0.25)));
            g.FillPath(brush, tail);
        }
        var mx = (suffix is not null ? tail.GetBounds().Right : area.Right);
        for (var i = 0; i < marks.Count; i++)
        {
            mx += D(5);
            Mark(g, marks[i].Perfect, new RectangleF(mx, -markSize / 2, markSize, markSize), alpha);
            mx += markSize;
            if (markPaths[i] is { } number)
            {
                var nb = number.GetBounds();
                using (var m = new Matrix())
                {
                    m.Translate(mx + D(1.5f) - nb.X, markSize / 2 - nb.Bottom);
                    number.Transform(m);
                }
                using (var outline = new Pen(Color.FromArgb(A(alpha * 210), 10, 10, 14), D(2.4f)) { LineJoin = LineJoin.Round })
                    g.DrawPath(outline, number);
                using (var brush = new SolidBrush(Color.FromArgb(A(alpha * 240), marks[i].Perfect ? P.Perfect : P.Double)))
                    g.FillPath(brush, number);
                mx += D(1.5f) + nb.Width;
                number.Dispose();
            }
        }
        g.Restore(state);

        // the hits added to it fly out of its right end as "+15.2k" in the colour of their kind
        if (l.Chips.Count > 0)
        {
            state = g.Save();
            g.TranslateTransform(at.X + shake, at.Y);
            foreach (var chip in l.Chips) Chip(g, chip, total / 2 * scale, now, alpha, o);
            g.Restore(state);
        }
    }

    /// <summary>Fountain: a number that would cover an older one moves out of its way (up or down), eased in, so the
    /// numbers thrown one after the other stay readable.</summary>
    private void Separate(CombatTextState s, double now, CombatTextOptions o)
    {
        var lines = s.Lines.Where(l => l.Kind == PopKind.Damage && CombatTextState.Alpha(l, now) > 0.05).OrderBy(l => l.Born).ToList();
        var boxes = new List<RectangleF>();
        var area = new RectangleF(D(4), D(4), Size.Width - D(8), Bottom - D(4));
        foreach (var l in lines)
        {
            var p = Flight(l, now, o);
            // a generous guess of its width: digits, "×3", the marks, the icon
            var chars = Text(l, o).Length + (l.Hits > 1 ? 1 + l.Hits.ToString(CultureInfo.InvariantCulture).Length : 0) +
                        (l.Perfects > 0 ? 2 : 0) + (l.Doubles > 0 ? 2 : 0);
            var w = chars * Em(l) * 0.62f + (o.Icons ? Height(l) * 0.8f : 0) + D(10);
            var h = Height(l) * 0.82f;
            var box = new RectangleF(p.X - w / 2, p.Y - h / 2, w, h);
            // the smallest move (up, down, left, right) that frees it from the older numbers, inside the overlay
            var want = new PointF(0, 0);
            if (boxes.Any(b => b.IntersectsWith(box)))
            {
                var best = float.MaxValue;
                foreach (var b in boxes.Where(b => b.IntersectsWith(box)))
                    foreach (var (dx, dy) in new[] { (0f, b.Top - box.Bottom - D(3)), (0f, b.Bottom - box.Top + D(3)),
                                 (b.Left - box.Right - D(3), 0f), (b.Right - box.Left + D(3), 0f) })
                    {
                        var moved = box with { X = box.X + dx, Y = box.Y + dy };
                        if (!area.Contains(moved) || boxes.Any(o2 => o2.IntersectsWith(moved))) continue;
                        var cost = Math.Abs(dx) * 0.7f + Math.Abs(dy); // sideways a little cheaper: it is flying sideways anyway
                        if (cost < best)
                        {
                            best = cost;
                            want = new PointF(dx, dy);
                        }
                    }
            }
            l.OffX += (want.X - l.OffX) * 0.5f;
            l.OffY += (want.Y - l.OffY) * 0.5f;
            boxes.Add(box with { X = box.X + l.OffX, Y = box.Y + l.OffY });
        }
    }

    /// <summary>Where a number is now. Heals and damage taken stay in their stacks; your damage moves as chosen.</summary>
    private PointF Position(CombatLine l, double now, CombatTextOptions o)
    {
        var p = Flight(l, now, o);
        return o.Motion == CombatMotion.Fountain && l.Kind == PopKind.Damage ? new PointF(p.X + l.OffX, p.Y + l.OffY) : p;
    }

    private PointF Flight(CombatLine l, double now, CombatTextOptions o)
    {
        var x = ColumnX(l.Kind);
        var y = Bottom - l.Y;
        if (l.Kind != PopKind.Damage) return new PointF(x, y);
        var age = now - l.Born;
        switch (o.Motion)
        {
            case CombatMotion.Arc:
            {
                // the stack bends to the right: the higher a number, the further out
                var h = Math.Clamp(l.Y / Limit, 0, 1);
                return new PointF(x + D(190) * h * h, y);
            }
            case CombatMotion.Spread:
            {
                // the stack opens up like a V: every other number moves out to the left, the others to the right
                var side = l.Seq % 2 == 0 ? 1 : -1;
                var h = Math.Clamp(l.Y / Limit, 0, 1);
                return new PointF(x + side * D(150) * MathF.Pow(h, 1.2f), y);
            }
            case CombatMotion.Fountain:
            {
                // four jets, steep and flat, right and left in turn, so that one number after the other parts at once;
                // a little gravity at the end
                (float Dx, float Dy)[] jets = [(0.42f, 1f), (-0.95f, 0.55f), (0.95f, 0.55f), (-0.42f, 1f)];
                var (dx, dy) = jets[l.Seq % jets.Length];
                var t = (float)Math.Min(1, age / 1.5);
                var e = (float)EaseOut(t);
                var reach = l.Big ? 1.2f : 1f;
                return new PointF(x + dx * D(175) * reach * e, Bottom - D(22) - dy * D(205) * reach * e + D(70) * t * t);
            }
            default:
                return new PointF(x, y);
        }
    }

    /// <summary>A mark of a hit kind: a diamond (perfect) or a bolt (double damage).</summary>
    private void Mark(Graphics g, bool perfect, RectangleF r, double alpha)
    {
        PointF Pt(float x, float y) => new(r.X + x * r.Width, r.Y + y * r.Height);
        var points = perfect
            ? new[] { Pt(0.5f, 0), Pt(0.92f, 0.5f), Pt(0.5f, 1), Pt(0.08f, 0.5f) }
            : new[] { Pt(0.62f, 0), Pt(0.12f, 0.58f), Pt(0.45f, 0.58f), Pt(0.32f, 1), Pt(0.9f, 0.4f), Pt(0.56f, 0.4f), Pt(0.78f, 0) };
        using var path = new GraphicsPath();
        path.AddPolygon(points);
        using (var outline = new Pen(Color.FromArgb(A(alpha * 220), 10, 10, 14), D(2.2f)) { LineJoin = LineJoin.Round })
            g.DrawPath(outline, path);
        using var brush = new SolidBrush(Color.FromArgb(A(alpha * 255), perfect ? P.Perfect : P.Double));
        g.FillPath(brush, path);
    }

    /// <summary>The colour of a single hit: double damage before perfect before critical.</summary>
    public Color HitColor(HitFlags f) => (f & HitFlags.Double) != 0 ? P.Double
        : (f & HitFlags.Perfect) != 0 ? P.Perfect
        : (f & HitFlags.Crit) != 0 ? Theme.Mix(P.Crit, Color.White, 0.35)
        : P.Hit;

    private void Chip(Graphics g, CombatChip chip, float right, double now, double alpha, CombatTextOptions o)
    {
        var t = (now - chip.Born) / CombatChip.Life;
        if (t is < 0 or >= 1) return;
        var a = alpha * (t < 0.5 ? 1 : 1 - (t - 0.5) / 0.5);
        var e = (float)EaseOut(t);
        // up and to the right, each a little differently
        var lane = chip.N % 3 - 1;
        var x = right + D(8) + D(10) * (chip.N % 2) + D(48) * e;
        var y = -D(8) - D(24) * e + lane * D(15);
        var size = (float)(0.6 + 0.4 * PopIn(now - chip.Born, false));
        using var path = new GraphicsPath();
        path.AddString("+" + Amount(chip.Amount, o.Short), _family, 0, D(14) * size, PointF.Empty, StringFormat.GenericTypographic);
        var b = path.GetBounds();
        using (var m = new Matrix())
        {
            m.Translate(x - b.X, y - b.Y - b.Height / 2);
            path.Transform(m);
        }
        var color = HitColor(chip.Flags);
        using (var outline = new Pen(Color.FromArgb(A(a * 220), Edge(color)), D(2.6f)) { LineJoin = LineJoin.Round })
            g.DrawPath(outline, path);
        using var brush = new SolidBrush(Color.FromArgb(A(a * 255), color));
        g.FillPath(brush, path);
    }

    private (Color Fill, Color Line) Colors(CombatLine l)
    {
        var fill = l.Miss || l.Small ? P.Small
            : l.Kind switch
            {
                PopKind.Heal => l.Crit ? Theme.Mix(P.Heal, Color.White, 0.3) : P.Heal,
                PopKind.Taken => l.Crit ? Theme.Mix(P.Taken, Color.White, 0.15) : P.Taken,
                _ => l.Crit ? P.Crit : l.Periodic ? P.Tick : P.Hit,
            };
        return (fill, Edge(fill));
    }

    /// <summary>A critical hit: rays and a soft flash behind the number for a moment.</summary>
    private void Burst(Graphics g, double age, float width, float height, double alpha, PopKind kind)
    {
        var t = age / 0.45;
        var color = kind switch
        {
            PopKind.Heal => Theme.Mix(P.Heal, Color.White, 0.3),
            PopKind.Taken => P.Taken,
            _ => P.Big,
        };
        if (age < 0.22)
        {
            var f = 1 - age / 0.22;
            var w = width * (0.9f + 0.5f * (float)(age / 0.22));
            var h = height * 1.5f;
            using var path = new GraphicsPath();
            path.AddEllipse(-w / 2, -h / 2, w, h);
            using var flash = new PathGradientBrush(path)
            {
                CenterColor = Color.FromArgb(A(alpha * 150 * f), color),
                SurroundColors = [Color.FromArgb(0, color)],
            };
            g.FillPath(flash, path);
        }
        var inner = width * 0.32f + D(14) * (float)t;
        var outer = width * 0.42f + D(46) * (float)EaseOut(t);
        using var pen = new Pen(Color.FromArgb(A(alpha * 210 * (1 - t)), color), D(2.6f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        for (var i = 0; i < 12; i++)
        {
            var a = i * Math.PI / 6 + 0.26;
            // flatter: the number is wider than high
            float cx = (float)Math.Cos(a), cy = (float)Math.Sin(a) * 0.55f;
            g.DrawLine(pen, cx * inner, cy * inner, cx * outer, cy * outer);
        }
    }

    /// <summary>The spring when a number comes: from small to a bit too big and back.</summary>
    private static double PopIn(double age, bool crit)
    {
        var t = Math.Min(1, age / (crit ? 0.24 : 0.17));
        var from = crit ? 0.3 : 0.55;
        var c1 = crit ? 2.4 : 1.8;
        var c3 = c1 + 1;
        var back = 1 + c3 * Math.Pow(t - 1, 3) + c1 * Math.Pow(t - 1, 2);
        return from + (1 - from) * back;
    }

    private static double EaseOut(double t) => 1 - Math.Pow(1 - Math.Clamp(t, 0, 1), 3);

    private static int A(double v) => (int)Math.Clamp(v, 0, 255);

    public void Dispose() => _family.Dispose();
}

/// <summary>The damage numbers on top of the game: a see-through window (each pixel with its own transparency), clicks go
/// through it unless it is unlocked for moving. It draws only while there are numbers, up to 60 times a second.</summary>
internal sealed class CombatTextOverlay : Form
{
    private const int WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x8000000,
        WS_EX_TOPMOST = 0x8;

    private readonly IKitHost _host;
    private readonly KitSettings _settings;
    private readonly Func<MeterEngine?> _engineOf;
    private readonly Action<ToolStripItemCollection> _fillMenu;
    private readonly ConcurrentQueue<CombatPop> _queue = new();
    private readonly CombatTextState _state = new();
    private readonly System.Windows.Forms.Timer _timer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly SkillIcons _icons;
    private readonly ContextMenuStrip _menu = Theme.Menu();
    private readonly List<uint> _ownSkills = new();
    private readonly List<(double At, CombatPop Pop)> _demo = new();
    private CombatTextPainter _paint;
    private Bitmap? _bmp;
    private MeterEngine? _engine;
    private double _last;
    private bool _drawn;
    private Point? _press;
    private Point _grab;
    private bool _dragging;

    public CombatTextOverlay(IKitHost host, KitSettings settings, Func<MeterEngine?> engine, Action<ToolStripItemCollection> fillMenu)
    {
        _host = host;
        _settings = settings;
        _engineOf = engine;
        _fillMenu = fillMenu;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Text = "Errors Daeva Kit – damage numbers";
        _icons = new SkillIcons(settings.CombatIcons);
        _paint = new CombatTextPainter(Scale()) { Palette = CombatPalette.From(settings.CombatColors) };
        Size = _paint.Size;
        Location = Place();
        _timer = new System.Windows.Forms.Timer { Interval = 100 };
        _timer.Tick += (_, _) => Frame();
        _timer.Start();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
            if (_settings?.CombatLocked != false) cp.ExStyle |= WS_EX_TRANSPARENT;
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

    private float Scale() => DeviceDpi / 96f * (float)Math.Clamp(_settings.CombatScale, 0.6, 2.0);

    /// <summary>Size or options changed: new painter, same middle.</summary>
    public void ApplySettings()
    {
        var middle = new Point(Left + Width / 2, Top + Height / 2);
        _paint.Dispose();
        _paint = new CombatTextPainter(Scale()) { Palette = CombatPalette.From(_settings.CombatColors) };
        Bounds = new Rectangle(middle.X - _paint.Size.Width / 2, middle.Y - _paint.Size.Height / 2, _paint.Size.Width, _paint.Size.Height);
        _bmp?.Dispose();
        _bmp = null;
        _icons.Enabled = _settings.CombatIcons;
        SavePosition();
        _drawn = true;
    }

    public void ApplyLock()
    {
        if (IsHandleCreated) Theme.ClickThrough(Handle, _settings.CombatLocked);
        _drawn = true;
    }

    /// <summary>A few made-up hits with the skills used last (or some of every class), to see how it looks.</summary>
    public void Demo()
    {
        var now = _clock.Elapsed.TotalSeconds;
        foreach (var (at, pop) in DemoScript(_ownSkills.Count >= 3 ? _ownSkills.TakeLast(5).ToArray() : null)) _demo.Add((now + at, pop));
        _timer.Interval = 15;
    }

    /// <summary>The made-up hits of the test: seconds from its start and the hit.</summary>
    public static List<(double At, CombatPop Pop)> DemoScript(uint[]? skills)
    {
        uint[] fallback = [DemoSkills[0], DemoSkills[1], DemoSkills[2], DemoSkills[3], DemoSkills[4]];
        var list = skills is { Length: > 0 } ? skills : fallback;
        uint S(int i) => list[i % list.Length];
        CombatPop Hit(PopKind kind, int skill, long amount, HitFlags flags = HitFlags.None) => new(0, kind, S(skill), amount, flags);
        return new List<(double, CombatPop)>
        {
            (0.00, Hit(PopKind.Damage, 0, 8_420)),
            (0.35, Hit(PopKind.Damage, 1, 15_310)),
            (0.45, Hit(PopKind.Damage, 1, 14_880, HitFlags.Perfect)),
            (0.55, Hit(PopKind.Damage, 1, 16_020, HitFlags.Crit)),
            (0.65, Hit(PopKind.Damage, 1, 31_400, HitFlags.Double | HitFlags.Crit)),
            (0.90, Hit(PopKind.Damage, 2, 61_204, HitFlags.Crit | HitFlags.Back)),
            (1.10, Hit(PopKind.Heal, 3, 3_210)),
            (1.25, Hit(PopKind.Taken, 4, 7_960)),
            (1.40, Hit(PopKind.Damage, 3, 2_140, HitFlags.Tick)),
            (1.80, Hit(PopKind.Damage, 0, 9_015, HitFlags.Perfect)),
            (2.20, Hit(PopKind.Damage, 3, 2_310, HitFlags.Tick)),
            (2.30, Hit(PopKind.Damage, 4, 0, HitFlags.Miss)),
            (2.60, Hit(PopKind.Damage, 2, 112_480, HitFlags.Crit)),
            (2.75, Hit(PopKind.Taken, 4, 5_100, HitFlags.Block)),
            (3.10, Hit(PopKind.Damage, 1, 15_900)),
            (3.20, Hit(PopKind.Damage, 1, 15_120)),
        };
    }

    /// <summary>Skills with an icon for the test before the user has hit anything (an Assassin's).</summary>
    private static readonly uint[] DemoSkills = [13013450, 13043450, 13033450, 13353451, 13130250];

    private void Frame()
    {
        Subscribe();
        var now = _clock.Elapsed.TotalSeconds;
        var dt = Math.Clamp(now - _last, 0, 0.1);
        _last = now;
        var options = CombatTextSettings.Of(_settings);
        while (_queue.TryDequeue(out var p))
        {
            if (p.Kind == PopKind.Damage && p.Skill != 0 && !_ownSkills.Contains(p.Skill))
            {
                _ownSkills.Add(p.Skill);
                if (_ownSkills.Count > 12) _ownSkills.RemoveAt(0);
            }
            _state.Add(p, now, options);
        }
        for (var i = _demo.Count - 1; i >= 0; i--)
            if (_demo[i].At <= now)
            {
                _state.Add(_demo[i].Pop, now, options);
                _demo.RemoveAt(i);
            }
        _state.Update(now, dt, _paint.Height, _paint.Drift, _paint.Limit);

        var unlocked = !_settings.CombatLocked;
        var overGame = !_host.Live || GameFront.GameOrKitInFront() && !KitOverlays.Hidden;
        var show = unlocked || overGame && (_state.Any || _demo.Count > 0);
        if (!show)
        {
            if (Visible) Hide();
            if (!overGame) _state.Clear();
            _timer.Interval = 100;
            return;
        }
        if (!Visible) Show();
        if (_state.Any || _drawn || unlocked && _press is null)
        {
            Render(now, options, unlocked);
            _drawn = _state.Any; // one more (empty) picture after the last number went
        }
        _timer.Interval = _state.Any || _demo.Count > 0 ? 15 : 100;
    }

    private void Subscribe()
    {
        var engine = _engineOf();
        if (engine == _engine) return;
        if (_engine is not null) _engine.Popped -= OnPop;
        _engine = engine;
        if (engine is not null) engine.Popped += OnPop;
    }

    /// <summary>On the capture thread: only a note.</summary>
    private void OnPop(CombatPop p)
    {
        if (_queue.Count < 500) _queue.Enqueue(p);
    }

    private void Render(double now, CombatTextOptions options, bool unlocked)
    {
        if (!IsHandleCreated) return;
        var size = _paint.Size;
        if (_bmp is null || _bmp.Size != size)
        {
            _bmp?.Dispose();
            _bmp = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
        }
        using (var g = Graphics.FromImage(_bmp))
        {
            g.Clear(Color.Transparent);
            _paint.Draw(g, _state, now, options, _icons.Get, unlocked);
        }
        Push(_bmp);
    }

    private void Push(Bitmap bmp)
    {
        var screen = GetDC(IntPtr.Zero);
        var memory = CreateCompatibleDC(screen);
        var hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
        var old = SelectObject(memory, hBitmap);
        try
        {
            var size = new SIZE { cx = bmp.Width, cy = bmp.Height };
            var source = new POINT();
            var top = new POINT { x = Left, y = Top };
            var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            UpdateLayeredWindow(Handle, screen, ref top, ref size, memory, ref source, 0, ref blend, 2);
        }
        finally
        {
            SelectObject(memory, old);
            DeleteObject(hBitmap);
            DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    /// <summary>Around the middle of the main screen, a bit above it: where the character is.</summary>
    public Point Home()
    {
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        return new Point(area.X + (area.Width - Width) / 2, area.Y + area.Height * 2 / 5 - Height / 2);
    }

    private Point Place()
    {
        var p = _settings.CombatX is { } x && _settings.CombatY is { } y ? new Point(x, y) : Home();
        return Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(new Rectangle(p, Size))) ? p : Home();
    }

    public void ResetPosition()
    {
        _settings.CombatX = _settings.CombatY = null;
        Location = Place();
        _settings.Save();
        _drawn = true;
    }

    public void SavePosition()
    {
        if (_settings.CombatX == Left && _settings.CombatY == Top) return;
        _settings.CombatX = Left;
        _settings.CombatY = Top;
        _settings.Save();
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
        if (_press is not { } start || e.Button != MouseButtons.Left) return;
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
            if (_engine is not null) _engine.Popped -= OnPop;
            _timer.Dispose();
            _menu.Dispose();
            _icons.Dispose();
            _paint.Dispose();
            _bmp?.Dispose();
        }
        base.Dispose(disposing);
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

/// <summary><c>DaevaKit combat-preview &lt;recording&gt; &lt;folder&gt; [--from S] [--seconds N] [--fps 30] [--scale 1] [--taken]
/// [--full] [--demo]</c> (development): the damage numbers of the user's hits in a recording as PNG frames on a dark
/// background (to make a GIF of), without a window. Prints the user's hits per 10 s and skills to pick a moment.
/// <c>--demo</c>: the test of the kit window instead of the recording.</summary>
internal static class CombatPreview
{
    public static int Run(string[] args)
    {
        if (args.Length < 2) return 2;
        double from = 0, seconds = 6, fps = 30, scale = 1;
        for (var i = 2; i < args.Length - 1; i++)
        {
            var v = double.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : double.NaN;
            if (double.IsNaN(v)) continue;
            switch (args[i])
            {
                case "--from": from = v; break;
                case "--seconds": seconds = v; break;
                case "--fps": fps = v; break;
                case "--scale": scale = v; break;
            }
        }
        var w = Console.Out;
        List<(double At, CombatPop Pop)> hits;
        if (args.Contains("--demo"))
        {
            hits = CombatTextOverlay.DemoScript(null).Select(x => (x.At + from, x.Pop)).OrderBy(x => x.Item1).ToList();
        }
        else
        {
            var engine = new MeterEngine(GameData.Load()) { MaxFights = 10_000, MaxBossFights = 10_000 };
            var pops = new List<CombatPop>();
            engine.Popped += p => pops.Add(p);
            using (var pipe = new Pipeline(engine, tickWithPackets: true))
                CubeRadar.Core.Capture.CaptureFileSource.ReadAll(args[0], raw => pipe.OnPacket(raw, "replay"));
            if (pops.Count == 0)
            {
                w.WriteLine("no hits of yours in the recording");
                return 1;
            }
            var t0 = pops[0].TimeMs;
            w.WriteLine($"{pops.Count} hits of yours (damage {pops.Count(p => p.Kind == PopKind.Damage)}, heals {pops.Count(p => p.Kind == PopKind.Heal)}, " +
                        $"taken {pops.Count(p => p.Kind == PopKind.Taken)})");
            foreach (var g in pops.Where(p => p.Kind == PopKind.Damage).GroupBy(p => (p.TimeMs - t0) / 10_000).Where(g => g.Count() >= 10).Take(40))
                w.WriteLine($"  {g.Key * 10,5} s  {g.Count(),3} hits  {g.Count(p => (p.Flags & HitFlags.Crit) != 0),3} crits");
            foreach (var g in pops.Where(p => p.Kind == PopKind.Damage && !p.Periodic).GroupBy(p => p.Skill).OrderByDescending(g => g.Count()).Take(10))
            {
                // how the skill hits: hits that come within 0.4 s of the one before are one burst
                var times = g.Select(p => p.TimeMs).OrderBy(t => t).ToList();
                var bursts = new List<(int Hits, long Ms)>();
                for (var i = 0; i < times.Count; i++)
                {
                    if (i > 0 && times[i] - times[i - 1] < 400)
                        bursts[^1] = (bursts[^1].Hits + 1, times[i] - (times[i - bursts[^1].Hits]));
                    else bursts.Add((1, 0));
                }
                var typical = bursts.GroupBy(b => b.Hits).OrderByDescending(b => b.Count()).First();
                w.WriteLine($"  skill {g.Key} {engine.SkillLabel(g.Key, false, Mode.Damage)}: {g.Count()} hits, {bursts.Count} bursts, " +
                            $"mostly {typical.Key} hits in {typical.Average(b => b.Ms):0} ms, longest {bursts.Max(b => b.Hits)} hits");
            }
            hits = pops.Select(p => ((p.TimeMs - t0) / 1000.0, p)).ToList();
        }
        var motion = CombatTextOptions.MotionOf(args.SkipWhile(a => a != "--motion").Skip(1).FirstOrDefault() ?? "arc");
        var options = new CombatTextOptions(Heals: true, Taken: args.Contains("--taken"), Ticks: true, Short: !args.Contains("--full"), Icons: true,
            Motion: motion);
        var window = hits.Where(h => h.At >= from && h.At < from + seconds).ToList();
        using var icons = new SkillIcons(enabled: true);
        icons.FetchAsync(window.Select(h => h.Pop.Skill).Distinct()).Wait(TimeSpan.FromSeconds(60));
        using var paint = new CombatTextPainter((float)scale);
        var state = new CombatTextState();
        Directory.CreateDirectory(args[1]);
        var size = paint.Size;
        using var bmp = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
        using var back = new LinearGradientBrush(new Rectangle(Point.Empty, size), Color.FromArgb(52, 64, 84), Color.FromArgb(16, 20, 28),
            LinearGradientMode.Vertical);
        // the hits of the 30 s before: what counts as big and small, as in the game after a while
        foreach (var h in hits.Where(h => h.At >= from - 30 && h.At < from)) state.Warm(h.Pop);
        var next = 0;
        var frames = (int)Math.Round(seconds * fps);
        for (var f = 0; f < frames; f++)
        {
            var now = from + f / fps;
            while (next < window.Count && window[next].At <= now) state.Add(window[next++].Pop, now, options);
            state.Update(now, 1 / fps, paint.Height, paint.Drift, paint.Limit);
            using (var g = Graphics.FromImage(bmp))
            {
                g.FillRectangle(back, 0, 0, size.Width, size.Height);
                paint.Draw(g, state, now, options, icons.Get, frame: false);
            }
            bmp.Save(Path.Combine(args[1], $"frame_{f:D4}.png"), ImageFormat.Png);
        }
        w.WriteLine($"{frames} frames: {Path.GetFullPath(args[1])}");
        return 0;
    }
}
