using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using DpsMeter.App;
using DpsMeter.Meter;

namespace DaevaKit;

internal enum CardPart { Header, Energy, Ticket, Row }

/// <summary>A part of a card that reacts to the mouse.</summary>
internal readonly record struct CardTarget(Rectangle Bounds, ChecklistCharacter Character, ChecklistColumn? Column, CardPart Part, RowKind Kind)
{
    /// <summary>A left click changes it (checkmarks, counters, notes).</summary>
    public bool Clickable => Part == CardPart.Row && Kind is RowKind.Check or RowKind.Count or RowKind.Note;
}

/// <summary>
/// Draws the card of a character like the Shugo app's overlay: class and name with the time to the daily (D) and weekly
/// (W) reset, Odyle energy with its bar, refill and "full at", the tickets as chips, red lines for what is about to go to
/// waste, then TODAY and THIS WEEK with their progress, notes at the end.
/// </summary>
internal sealed class CardPainter : IDisposable
{
    public static readonly Color Back = Color.FromArgb(23, 26, 34);
    public static readonly Color Box = Color.FromArgb(33, 37, 48);
    public static readonly Color EnergyColor = Color.FromArgb(168, 120, 255);
    public static readonly Color PlusColor = Color.FromArgb(110, 170, 255);
    public static readonly Color Waste = Color.FromArgb(232, 84, 84);
    public static readonly Color WasteText = Color.FromArgb(255, 120, 120);
    public static readonly Color Warn = Color.FromArgb(226, 158, 62);
    public static readonly Color WarnText = Color.FromArgb(246, 186, 96);
    public static readonly Color KinahColor = Color.FromArgb(214, 178, 92);
    public static readonly Color AbyssColor = Color.FromArgb(240, 130, 40);

    private static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;

    private const TextFormatFlags Flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                                          TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

    private readonly float _scale;
    private readonly Font _name = Theme.Ui(10.5f, FontStyle.Bold);
    private readonly Font _big = Theme.Ui(14f, FontStyle.Bold);
    private readonly Font _text = Theme.Ui(9f);
    private readonly Font _bold = Theme.Ui(9f, FontStyle.Bold);
    private readonly Font _small = Theme.Ui(8f);
    private readonly Font _smallBold = Theme.Ui(8f, FontStyle.Bold);
    private readonly Font _section = Theme.Ui(7.5f, FontStyle.Bold);

    public CardPainter(float scale) => _scale = scale;

    public float Scale => _scale;

    public int D(float px) => (int)Math.Round(px * _scale);

    public int CardWidth => D(300);

    /// <summary>The height of the card at this width.</summary>
    public int Measure(CharacterSummary s, int width) => Layout(null, s, Point.Empty, width, false, null, Point.Empty);

    /// <summary>Draws the card at <paramref name="at"/>, adds its clickable parts to <paramref name="targets"/>; returns the height.</summary>
    public int Paint(Graphics g, CharacterSummary s, Point at, int width, bool current, List<CardTarget>? targets, Point hover)
    {
        var h = Measure(s, width);
        var card = new Rectangle(at.X, at.Y, width - 1, h - 1);
        var smooth = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Theme.Rounded(card, D(10)))
        {
            using (var fill = new SolidBrush(Back)) g.FillPath(fill, path);
            using var pen = new Pen(current ? Theme.Alpha(Theme.Accent, 150) : Theme.Line, Math.Max(1f, _scale));
            g.DrawPath(pen, path);
        }
        g.SmoothingMode = smooth;
        Layout(g, s, at, width, current, targets, hover);
        return h;
    }

    private int Layout(Graphics? g, CharacterSummary s, Point at, int width, bool current, List<CardTarget>? targets, Point hover)
    {
        var ch = s.Character;
        int left = at.X + D(12), right = at.X + width - D(12);
        var y = at.Y + D(10);

        // class, name, CP; the time to the daily and the weekly reset
        var head = new Rectangle(left, y, right - left, D(26));
        if (g is not null)
        {
            var badge = new Rectangle(left, y + (head.Height - D(20)) / 2, D(20), D(20));
            if (ch.Class > 0) ClassIcons.Badge(g, ch.Class, badge, D(4));
            else Fill(g, badge, Box, D(4));
            var chips = Chip(g, right, head, "W", CharacterSummary.Short(s.WeeklyResetUtc - s.NowUtc));
            chips = Chip(g, chips - D(5), head, "D", CharacterSummary.Short(s.DailyResetUtc - s.NowUtc));
            var nameBox = Rectangle.FromLTRB(badge.Right + D(8), y, chips - D(8), head.Bottom);
            var nameW = Math.Min(Width(ch.Name, _name), nameBox.Width);
            TextRenderer.DrawText(g, ch.Name, _name, new Rectangle(nameBox.X, y, nameW, head.Height), current ? Theme.Accent : Theme.Text,
                Flags | TextFormatFlags.EndEllipsis);
            if (ch.Power > 0 && nameBox.Width - nameW > D(40))
                TextRenderer.DrawText(g, Fmt.Power(ch.Power), _small, Rectangle.FromLTRB(nameBox.X + nameW + D(6), y + D(2), nameBox.Right, head.Bottom),
                    Theme.Dim, Flags | TextFormatFlags.EndEllipsis);
        }
        targets?.Add(new CardTarget(head, ch, null, CardPart.Header, RowKind.Note));
        y = head.Bottom + D(8);

        if (s.Energy is { } e)
        {
            y = EnergyBox(g, s, e, left, right, y, targets) + D(8);
        }
        if (s.Tickets.Count > 0) y = TicketChips(g, s, left, right, y, targets) + D(8);
        if (s.KinahToday is not null || s.Abyss is not null) y = CapsBox(g, s, left, right, y) + D(8);

        // what goes to waste at the next refill (red), what is full with it (orange)
        foreach (var w in s.Waste)
        {
            var r = new Rectangle(left, y, right - left, D(24));
            if (g is not null)
            {
                var (color, text) = w.Lost ? (Waste, WasteText) : (Warn, WarnText);
                Fill(g, r, Theme.Mix(Back, color, 0.17), D(5));
                using (var bar = new SolidBrush(color)) g.FillRectangle(bar, r.X, r.Y + D(3), D(3), r.Height - D(6));
                var lost = RunsRight(g, r.Right - D(8), r, (w.Lost ? "lost in " : "full in ", _small, text),
                    (CharacterSummary.Short(w.LostUtc - s.NowUtc), _smallBold, text));
                Runs(g, r.X + D(10), r, lost - D(6), (w.Label, _smallBold, Theme.Text), ("  " + w.Value, _small, Theme.Dim));
            }
            y = r.Bottom + D(4);
        }
        if (s.Waste.Count > 0) y += D(4);

        y = Section(g, "TODAY", s.Today, ch, left, right, y, targets, hover, progress: true);
        y = Section(g, "THIS WEEK", s.Week, ch, left, right, y, targets, hover, progress: true);
        y = Section(g, "NOTES", s.Notes, ch, left, right, y, targets, hover, progress: false);

        // how fresh the game's values are
        var foot = new Rectangle(left, y, right - left, D(16));
        if (g is not null)
        {
            var when = s.SeenMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(s.SeenMs).LocalDateTime.ToString("dd.MM. HH:mm", Inv) : "";
            var text = s.SeenMs <= 0 ? "Log in with this character once: the game sends its values then."
                : s.Partial ? "Some values as of " + when + "  ·  change character once for all"
                : "Game values as of " + when + (s.AnyEstimated ? "  ·  ≈ grown since" : "");
            TextRenderer.DrawText(g, text, _small, foot, Theme.Faint, Flags | TextFormatFlags.EndEllipsis);
        }
        return foot.Bottom + D(10) - at.Y;
    }

    /// <summary>Odyle energy: "≈535 (+2,000)/840", the bar, "refill in 2h 53m", "full Thu 08:00".</summary>
    private int EnergyBox(Graphics? g, CharacterSummary s, EnergyInfo e, int left, int right, int y, List<CardTarget>? targets)
    {
        var box = new Rectangle(left, y, right - left, D(54));
        targets?.Add(new CardTarget(box, s.Character, e.Column, CardPart.Energy, RowKind.Game));
        if (g is null) return box.Bottom;
        Fill(g, box, Box, D(7));
        Crystal(g, new Rectangle(box.X + D(10), box.Y + D(14), D(16), D(24)), e.Full ? Waste : EnergyColor);
        var tx = box.X + D(36);
        var side = box.Right - D(118);
        var line = new Rectangle(tx, box.Y + D(5), side - tx, D(28));
        if (!e.Known)
        {
            Runs(g, tx, line, side, ("–", _big, Theme.Faint), ("   not seen yet", _small, Theme.Faint));
            return box.Bottom;
        }
        Runs(g, tx, line, side, ((e.Estimated ? "≈" : "") + e.Count.ToString("N0", Inv), _big, e.Full ? WasteText : Theme.Text),
            (e.Bonus > 0 ? " (+" + e.Bonus.ToString("N0", Inv) + ")" : "", _bold, PlusColor), ($"/{e.Max}", _text, Theme.Dim));
        var bar = new Rectangle(tx, box.Y + D(37), side - tx, D(5));
        Fill(g, bar, Theme.Back, D(2));
        if (e.Max > 0 && e.Count > 0)
            Fill(g, new Rectangle(bar.X, bar.Y, Math.Max(D(4), (int)(bar.Width * Math.Min(1.0, e.Count / (double)e.Max))), bar.Height),
                e.Full ? Waste : EnergyColor, D(2));
        var r1 = Rectangle.FromLTRB(side + D(6), box.Y + D(8), box.Right - D(10), box.Y + D(26));
        var r2 = Rectangle.FromLTRB(side + D(6), box.Y + D(28), box.Right - D(10), box.Y + D(46));
        var refill = e.RefillUtc is { } at ? CharacterSummary.Short(at - s.NowUtc) : "–";
        if (e.Full)
        {
            RunsRight(g, r1.Right, r1, ("full", _smallBold, WasteText));
            RunsRight(g, r2.Right, r2, ($"+{CharacterSummary.EnergyStep} lost in ", _small, WasteText), (refill, _smallBold, WasteText));
        }
        else
        {
            RunsRight(g, r1.Right, r1, ("refill in ", _small, Theme.Dim), (refill, _smallBold, Theme.Text));
            var full = e.FullUtc is { } f ? f.ToLocalTime().ToString("ddd HH:mm", System.Globalization.CultureInfo.InvariantCulture) : "–";
            RunsRight(g, r2.Right, r2, ("full ", _small, Theme.Dim), (full, _smallBold, Theme.Text));
        }
        return box.Bottom;
    }

    /// <summary>The caps: Kinah gained today of 1M (cleared by the daily reset) and the Abyss points, each with a bar.</summary>
    private int CapsBox(Graphics? g, CharacterSummary s, int left, int right, int y)
    {
        var lines = new List<(string Label, long Value, long Max, Color Color)>();
        if (s.KinahToday is { } kinah) lines.Add(("Kinah", kinah, CharacterSummary.KinahCap, KinahColor));
        if (s.Abyss is { } abyss) lines.Add(("Abyss Points", abyss.Gained, abyss.Limit, AbyssColor));
        var box = new Rectangle(left, y, right - left, D(8) + lines.Count * D(27));
        if (g is null) return box.Bottom;
        Fill(g, box, Box, D(7));
        var ly = box.Y + D(5);
        foreach (var (label, value, max, color) in lines)
        {
            var line = new Rectangle(box.X + D(10), ly, box.Width - D(20), D(16));
            var full = max > 0 && value >= max;
            RunsRight(g, line.Right, line, (CharacterSummary.Compact(value), _bold, full ? Theme.Live : Theme.Text),
                ("/" + CharacterSummary.Compact(max), _small, Theme.Dim));
            Runs(g, line.X, line, line.Right, (label, _smallBold, Theme.Text));
            var bar = new Rectangle(line.X, line.Bottom + D(2), line.Width, D(4));
            Fill(g, bar, Theme.Back, D(2));
            if (max > 0 && value > 0)
                Fill(g, new Rectangle(bar.X, bar.Y, Math.Max(D(4), (int)(bar.Width * Math.Min(1.0, value / (double)max))), bar.Height),
                    full ? Theme.Live : color, D(2));
            ly += D(27);
        }
        return box.Bottom;
    }

    /// <summary>The tickets as tiles, three in a row: the name over "≈8(+11)/15", red when full.</summary>
    private int TicketChips(Graphics? g, CharacterSummary s, int left, int right, int y, List<CardTarget>? targets)
    {
        const int per = 3;
        var gap = D(6);
        var w = (right - left - gap * (per - 1)) / per;
        var h = D(40);
        for (var i = 0; i < s.Tickets.Count; i++)
        {
            var t = s.Tickets[i];
            if (i > 0 && i % per == 0) y += h + gap;
            var tile = new Rectangle(left + i % per * (w + gap), y, w, h);
            targets?.Add(new CardTarget(tile, s.Character, t.Column, CardPart.Ticket, RowKind.Game));
            if (g is null) continue;
            Fill(g, tile, t.Full ? Theme.Mix(Box, Waste, 0.22) : Box, D(6), t.Full ? Waste : null);
            var top = new Rectangle(tile.X + D(8), tile.Y + D(4), tile.Width - D(12), D(16));
            var mode = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(TicketColor(t.Column.Counter)))
                g.FillEllipse(b, top.X, top.Y + (top.Height - D(7)) / 2, D(7), D(7));
            g.SmoothingMode = mode;
            Runs(g, top.X + D(11), top, top.Right, (t.Label, _small, Theme.Dim));
            var bottom = new Rectangle(tile.X + D(8), tile.Y + D(19), tile.Width - D(12), D(18));
            if (t.Unknown) Runs(g, bottom.X, bottom, bottom.Right, ("–", _bold, Theme.Faint));
            else
                Runs(g, bottom.X, bottom, bottom.Right, ((t.Estimated ? "≈" : "") + t.Count, _bold, t.Full ? WasteText : Theme.Text),
                    (t.Bonus > 0 ? $"(+{t.Bonus})" : "", _small, PlusColor), (t.Max > 0 ? $"/{t.Max}" : "", _small, Theme.Dim));
        }
        return y + h;
    }

    /// <summary>"TODAY ━━━━━ 2/5" and its lines.</summary>
    private int Section(Graphics? g, string title, List<CardRow> rows, ChecklistCharacter ch, int left, int right, int y,
        List<CardTarget>? targets, Point hover, bool progress)
    {
        if (rows.Count == 0) return y;
        var head = new Rectangle(left, y, right - left, D(20));
        if (g is not null)
        {
            var end = Runs(g, left, head, right, (title, _section, Theme.Dim));
            if (progress)
            {
                var done = rows.Count(r => r.Done);
                var count = RunsRight(g, right, head, (done.ToString(), _smallBold, done == rows.Count ? Theme.Live : Theme.Text),
                    ("/" + rows.Count, _small, Theme.Dim));
                var bar = Rectangle.FromLTRB(end + D(10), head.Y + head.Height / 2 - D(2), count - D(10), head.Y + head.Height / 2 + D(1));
                if (bar.Width > D(10))
                {
                    Fill(g, bar, Box, D(1));
                    if (done > 0) Fill(g, new Rectangle(bar.X, bar.Y, Math.Max(D(3), bar.Width * done / rows.Count), bar.Height), Theme.Live, D(1));
                }
            }
        }
        y = head.Bottom + D(2);
        foreach (var row in rows)
        {
            var r = new Rectangle(left - D(5), y, right - left + D(10), D(21));
            var target = new CardTarget(r, ch, row.Column, CardPart.Row, row.Kind);
            targets?.Add(target);
            if (g is not null) DrawRow(g, row, r, target.Clickable && r.Contains(hover));
            y = r.Bottom;
        }
        return y + D(8);
    }

    private void DrawRow(Graphics g, CardRow row, Rectangle r, bool hot)
    {
        if (hot) Fill(g, r, Theme.Hover, D(4));
        var inner = Rectangle.FromLTRB(r.X + D(5), r.Y, r.Right - D(5), r.Bottom);
        // a dot: from the game (gold) or kept by you (grey)
        var mode = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var dot = new SolidBrush(row.Kind == RowKind.Game ? Theme.Alpha(Theme.Accent, 200) : Theme.Faint))
            g.FillEllipse(dot, inner.X, inner.Y + (inner.Height - D(6)) / 2, D(6), D(6));
        g.SmoothingMode = mode;
        var labelX = inner.X + D(13);
        int valueX;
        switch (row.Kind)
        {
            case RowKind.Check:
            {
                var s = D(14);
                var box = new Rectangle(inner.Right - s, inner.Y + (inner.Height - s) / 2, s, s);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = Theme.Rounded(box, D(3)))
                {
                    using (var fill = new SolidBrush(row.Done ? Theme.Mix(Back, Theme.Live, 0.8) : Theme.Back)) g.FillPath(fill, path);
                    using (var pen = new Pen(row.Done ? Theme.Live : Theme.Dim, Math.Max(1f, _scale))) g.DrawPath(pen, path);
                }
                if (row.Done)
                    using (var tick = new Pen(Color.White, Math.Max(1.6f, 1.8f * _scale)))
                        g.DrawLines(tick, [new PointF(box.X + s * 0.24f, box.Y + s * 0.52f), new PointF(box.X + s * 0.43f, box.Y + s * 0.72f),
                            new PointF(box.X + s * 0.78f, box.Y + s * 0.3f)]);
                g.SmoothingMode = mode;
                valueX = box.X;
                break;
            }
            case RowKind.Note:
            {
                var text = row.Value.Length > 0 ? row.Value : "click to write";
                var w = Math.Min(Width(text, _small), inner.Width * 2 / 3);
                TextRenderer.DrawText(g, text, _small, Rectangle.FromLTRB(inner.Right - w, inner.Y, inner.Right, inner.Bottom),
                    row.Value.Length > 0 ? Theme.Text : Theme.Faint, Flags | TextFormatFlags.EndEllipsis);
                valueX = inner.Right - w;
                break;
            }
            default:
                valueX = row.Unknown
                    ? RunsRight(g, inner.Right, inner, (row.Value, _small, Theme.Faint))
                    : RunsRight(g, inner.Right, inner, (row.Value, _bold, row.Done ? Theme.Live : Theme.Text),
                        (row.Plus ?? "", _small, PlusColor), (row.Of ?? "", _text, Theme.Dim));
                break;
        }
        TextRenderer.DrawText(g, row.Label, _text, Rectangle.FromLTRB(labelX, inner.Y, valueX - D(8), inner.Bottom),
            row.Done ? Theme.Dim : Theme.Text, Flags | TextFormatFlags.EndEllipsis);
    }

    // ----- small parts -----------------------------------------------------------------------------------------------

    /// <summary>A chip "D 14h 53m" ending at <paramref name="right"/>; returns its left edge.</summary>
    private int Chip(Graphics g, int right, Rectangle line, string letter, string value)
    {
        var w = D(7) + Width(letter, _smallBold) + D(4) + Width(value, _smallBold) + D(7);
        var r = new Rectangle(right - w, line.Y + (line.Height - D(20)) / 2, w, D(20));
        Fill(g, r, Box, D(5));
        Runs(g, r.X + D(7), r, r.Right, (letter, _smallBold, Theme.Faint), (" " + value, _smallBold, Theme.Text));
        return r.X;
    }

    private static Color TicketColor(uint counter) => counter switch
    {
        GameCounters.Nightmare => Color.FromArgb(196, 112, 224),
        GameCounters.ShugoFestival => Color.FromArgb(236, 166, 72),
        GameCounters.DimensionalInvasion => Color.FromArgb(72, 192, 206),
        _ => Theme.Accent,
    };

    /// <summary>The Odyle crystal: a tall diamond with a light edge.</summary>
    private static void Crystal(Graphics g, Rectangle r, Color color)
    {
        var mode = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float cx = r.X + r.Width / 2f, cy = r.Y + r.Height * 0.42f;
        PointF[] shape = [new(cx, r.Y), new(r.Right, cy), new(cx, r.Bottom), new(r.X, cy)];
        using (var b = new SolidBrush(color)) g.FillPolygon(b, shape);
        using (var light = new SolidBrush(Theme.Alpha(Color.White, 90))) g.FillPolygon(light, [new PointF(cx, r.Y), new PointF(r.Right, cy), new PointF(cx, cy)]);
        g.SmoothingMode = mode;
    }

    private void Fill(Graphics g, Rectangle r, Color color, int radius, Color? border = null)
    {
        var mode = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Theme.Rounded(r, radius))
        {
            using (var b = new SolidBrush(color)) g.FillPath(b, path);
            if (border is { } c)
                using (var pen = new Pen(c, Math.Max(1f, _scale)))
                    g.DrawPath(pen, path);
        }
        g.SmoothingMode = mode;
    }

    private static int Width(string text, Font font) =>
        text.Length == 0 ? 0 : TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;

    /// <summary>Text pieces one after the other from <paramref name="x"/>, cut at <paramref name="limit"/>; returns where they end.</summary>
    private static int Runs(Graphics g, int x, Rectangle line, int limit, params (string Text, Font Font, Color Color)[] runs)
    {
        foreach (var (text, font, color) in runs)
        {
            if (text.Length == 0) continue;
            var w = Width(text, font);
            if (x >= limit) break;
            TextRenderer.DrawText(g, text, font, new Rectangle(x, line.Y, Math.Min(w + 2, limit - x), line.Height), color,
                Flags | TextFormatFlags.EndEllipsis);
            x += w;
        }
        return x;
    }

    /// <summary>Text pieces ending at <paramref name="right"/>; returns where they start.</summary>
    private static int RunsRight(Graphics g, int right, Rectangle line, params (string Text, Font Font, Color Color)[] runs)
    {
        var start = right - runs.Sum(r => Width(r.Text, r.Font));
        Runs(g, start, line, right + 2, runs);
        return start;
    }

    public void Dispose()
    {
        foreach (var f in new[] { _name, _big, _text, _bold, _small, _smallBold, _section }) f.Dispose();
    }
}
