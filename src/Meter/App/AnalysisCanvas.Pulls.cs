using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using DpsMeter.Meter;

namespace DpsMeter.App;

/// <summary>
/// The pull by pull tab, like the fight pages of log sites: a strip with every pull, then the chosen pull on a timeline
/// (boss HP, the party's damage, deaths and mechanics), a lane per player (alive and busy, idle, dead; hits by mechanics
/// one can dodge), what happened in words (a click on a death shows what hit the player before), and the mechanics of the
/// pull. Hovering the timeline shows the moment; ← → go to the other pulls.
/// </summary>
internal sealed partial class AnalysisCanvas
{
    public const int PullsTab = 4;

    private int _pull;
    private long _pullStart = -1;
    /// <summary>Hit areas of the last paint (unscrolled): pull chips, the copy button, death lines, bars of the group tab.</summary>
    private readonly List<(Rectangle R, int Pull)> _chips = new();
    private readonly List<(Rectangle R, int Pull)> _bars = new();
    private readonly List<(Rectangle R, int Death)> _deathRows = new();
    private Rectangle _copyPull;
    /// <summary>Opened death recaps: start of the pull and the death.</summary>
    private readonly HashSet<(long Pull, int Death)> _open = new();
    /// <summary>The timeline of the last paint (unscrolled): x of 0 s and of the end, the rows it spans, its length.</summary>
    private (int X0, int X1, int Top, int Bottom, long Ms)? _axis;
    /// <summary>Marks on the timeline (deaths, mechanic hits) with their text for the hover box.</summary>
    private readonly List<(RectangleF R, string Text)> _marks = new();
    /// <summary>Mouse over the timeline, in client coordinates (null: elsewhere).</summary>
    private Point? _mouse;

    private static readonly Color DpsColor = Color.FromArgb(110, 150, 230);
    private static readonly Color DeadColor = Color.FromArgb(64, 34, 40);

    /// <summary>Shows a pull (index in the pull list).</summary>
    public void SelectPull(int index)
    {
        if (Report is not { } r || r.PullList.Count == 0) return;
        _pull = Math.Clamp(index, 0, r.PullList.Count - 1);
        _pullStart = r.PullList[_pull].StartMs;
        _scroll = 0;
        Invalidate();
    }

    /// <summary>Opens the recap of a death of the shown pull (index in its death list; preview images).</summary>
    public void OpenDeath(int death)
    {
        if (Report is { } r && _pull < r.PullList.Count) _open.Add((r.PullList[_pull].StartMs, death));
    }

    private static Color MechanicColor(MechanicKind kind) => kind switch
    {
        MechanicKind.Avoidable => Bad,
        MechanicKind.Group => Theme.Accent,
        MechanicKind.Tank => DpsColor,
        _ => Theme.Dim,
    };

    private int Pulls(Graphics g, Rectangle area)
    {
        _chips.Clear();
        _deathRows.Clear();
        _marks.Clear();
        _axis = null;
        _copyPull = Rectangle.Empty;
        if (Report is not { } r || r.PullList.Count == 0) return Empty(g, area, NoData);
        // the same pull again after a refresh, else the first one
        var keep = r.PullList.ToList().FindIndex(p => p.StartMs == _pullStart);
        _pull = keep >= 0 ? keep : 0;
        _pullStart = r.PullList[_pull].StartMs;

        var y = area.Y;
        var title = r.Title + (r.Zone.Length > 0 ? "  ·  " + r.Zone : "");
        var count = L.T($"{Fmt.Pulls(r.Pulls)} · {r.Kills} kills", $"{Fmt.Pulls(r.Pulls)} · {r.Kills} Kills");
        var countW = TextRenderer.MeasureText(count, _fSmall).Width;
        Theme.Str(g, title, _fH, new Rectangle(area.X, y, area.Width - countW - K(10), K(24)), Theme.Text, Theme.Left);
        Theme.Str(g, count, _fSmall, new Rectangle(area.Right - countW, y, countW, K(24)), Theme.Dim, Theme.Right);
        y += K(30);
        y = Chips(g, area, r, y) + K(14);

        var p = r.PullList[_pull];
        y = PullHead(g, area, r, p, y);
        var nameW = K(150);
        var statsW = K(330);
        var x0 = area.X + nameW;
        var x1 = Math.Max(x0 + K(100), area.Right - statsW);
        var top = y;
        y = Timeline(g, area, p, x0, x1, y) + K(10);
        y = Lanes(g, area, p, x0, x1, y);
        _axis = (x0, x1, top, y, Math.Max(1000, p.TimelineMs));
        y += K(18);
        y = Story(g, area, p, y);
        y = MechanicTable(g, area, p, y + K(14));
        HoverBox(g, area, p);
        return y;
    }

    // ----- the pull strip -----------------------------------------------------------------------------------------------

    /// <summary>A chip per pull: number, deaths, result, and a bar of the boss HP taken; a new row per boss.</summary>
    private int Chips(Graphics g, Rectangle area, RaidReport r, int y)
    {
        var w = K(78);
        var h = K(46);
        var gap = K(6);
        var x = area.X;
        var several = r.PullList.Select(p => p.Boss).Distinct().Count() > 1;
        string? boss = null;
        for (var i = 0; i < r.PullList.Count; i++)
        {
            var p = r.PullList[i];
            if (several && p.Boss != boss)
            {
                if (boss is not null) y += h + gap;
                x = area.X;
                Theme.Str(g, p.Boss, _fSmall, new Rectangle(area.X, y, area.Width, K(18)), Theme.Dim, Theme.Left);
                y += K(20);
                boss = p.Boss;
            }
            if (x + w > area.Right)
            {
                x = area.X;
                y += h + gap;
            }
            var rc = new Rectangle(x, y, w, h);
            Chip(g, p, rc, i == _pull);
            _chips.Add((rc, i));
            x += w + gap;
        }
        return y + h;
    }

    private void Chip(Graphics g, PullInfo p, Rectangle rc, bool on)
    {
        using (var path = Theme.Rounded(rc, K(5)))
        {
            using (var b = new SolidBrush(on ? Theme.Hover : Theme.Panel)) g.FillPath(b, path);
            if (on)
                using (var pen = new Pen(Theme.Accent, Math.Max(1.5f, K(2))))
                    g.DrawPath(pen, path);
        }
        var pad = K(7);
        Theme.Str(g, p.N.ToString(L.Culture), _fBold, new Rectangle(rc.X + pad, rc.Y + K(3), rc.Width / 2, K(20)), Theme.Text, Theme.Left);
        if (p.DeathList.Count > 0)
            Theme.Str(g, "✕ " + p.DeathList.Count.ToString(L.Culture), _fSmall, new Rectangle(rc.X, rc.Y + K(3), rc.Width - pad, K(20)),
                Theme.Dim, Theme.Right);
        var result = p.Kill ? "✔ " + Fmt.Duration(p.DurationMs) : Fmt.Pct(p.HpLeft);
        Theme.Str(g, result, _fSmall, new Rectangle(rc.X + pad, rc.Y + K(21), rc.Width - 2 * pad, K(16)), p.Kill ? Good : Theme.Text, Theme.Left);
        // the boss HP the pull took
        var bar = new Rectangle(rc.X + pad, rc.Bottom - K(8), rc.Width - 2 * pad, K(3));
        using (var b = new SolidBrush(Theme.Line)) g.FillRectangle(b, bar);
        var done = Math.Clamp(1 - p.HpLeft, 0, 1);
        using (var b = new SolidBrush(p.Kill ? Good : Theme.Mix(Theme.Accent, Theme.Danger, 0.3 * (1 - done))))
            g.FillRectangle(b, bar.X, bar.Y, (int)Math.Round(bar.Width * done), bar.Height);
    }

    /// <summary>"Pull 7 of 15 · Eternal Ludra", the result line, the copy button.</summary>
    private int PullHead(Graphics g, Rectangle area, RaidReport r, PullInfo p, int y)
    {
        var copy = L.T("Copy pull for Discord", "Pull für Discord kopieren");
        var cw = TextRenderer.MeasureText(copy, _fText).Width + K(22);
        if (_form is not null)
        {
            _copyPull = new Rectangle(area.Right - cw, y, cw, K(28));
            using (var path = Theme.Rounded(_copyPull, K(5)))
            {
                using (var b = new SolidBrush(Theme.Panel)) g.FillPath(b, path);
                using (var pen = new Pen(Theme.Line)) g.DrawPath(pen, path);
            }
            Theme.Str(g, copy, _fText, _copyPull, Theme.Text, Theme.Center);
        }
        var head = L.T($"Pull {p.N} of {r.PullList.Count}", $"Pull {p.N} von {r.PullList.Count}") + "  ·  " + p.Boss;
        Theme.Str(g, head, _fH, new Rectangle(area.X, y, area.Width - cw - K(10), K(28)), p.Kill ? Good : Theme.Text, Theme.Left);
        y += K(30);
        var line = RaidText.Head(p) + (r.PullList.Count > 1 ? "   ·   " + L.T("← → other pulls", "← → andere Pulls") : "");
        Theme.Str(g, line, _fSmall, new Rectangle(area.X, y, area.Width, K(18)), Theme.Dim, Theme.Left);
        return y + K(26);
    }

    // ----- the timeline -------------------------------------------------------------------------------------------------

    /// <summary>Boss HP over the pull with the party's damage behind it (5 s bars), the wipe, then a row of deaths and a row
    /// of mechanics on the same time axis.</summary>
    private int Timeline(Graphics g, Rectangle area, PullInfo p, int x0, int x1, int y)
    {
        var total = Math.Max(1000, p.TimelineMs);
        float X(double ms) => x0 + (float)((x1 - x0) * Math.Clamp(ms / total, 0, 1));
        var plotTop = y + K(14);
        var plotH = K(118);
        var plotBottom = plotTop + plotH;
        var deathsY = plotBottom + K(24);
        var mechY = deathsY + K(24);
        var panel = new Rectangle(area.X, y, area.Width, mechY + K(24) - y);
        using (var path = Theme.Rounded(panel, K(6)))
        using (var b = new SolidBrush(Theme.Panel))
            g.FillPath(b, path);
        float Y(double v) => plotBottom - (float)(plotH * Math.Clamp(v, 0, 1));

        // grid and HP labels
        using (var grid = new Pen(Theme.Alpha(Theme.Line, 170)))
            foreach (var q in new[] { 0.0, 0.25, 0.5, 0.75, 1.0 })
            {
                var gy = Y(q);
                g.DrawLine(grid, x0, gy, x1, gy);
                if (q is 0 or 0.5 or 1)
                    Theme.Str(g, Fmt.Pct(q), _fSmall, new Rectangle(x0 - K(60), (int)gy - K(8), K(54), K(16)), Theme.Dim, Theme.Right);
            }
        Theme.Str(g, L.T("Boss HP", "Boss-HP"), _fBold, new Rectangle(area.X + K(12), plotTop - K(4), K(90), K(20)), Theme.Accent, Theme.Left);

        // the party's damage per 5 s behind the curve
        var buckets = (p.RaidDamage.Count + 4) / 5;
        var dps = new double[buckets];
        for (var i = 0; i < buckets; i++)
        {
            long sum = 0;
            var n = 0;
            for (var s = i * 5; s < Math.Min(p.RaidDamage.Count, i * 5 + 5); s++, n++) sum += p.RaidDamage[s];
            dps[i] = n > 0 ? sum / (double)n : 0;
        }
        var top = Math.Max(1, dps.DefaultIfEmpty(1).Max());
        using (var b = new SolidBrush(Theme.Alpha(DpsColor, 70)))
            for (var i = 0; i < buckets; i++)
            {
                if (dps[i] <= 0) continue;
                var bx = X(i * 5000.0);
                var bw = Math.Max(1, X(Math.Min(total, (i + 1) * 5000.0)) - bx - 1);
                var bh = (float)(plotH * 0.92 * dps[i] / top);
                g.FillRectangle(b, bx, plotBottom - bh, bw, bh);
            }

        // the wipe
        if (p.WipeMs >= 0)
        {
            var wx = X(p.WipeMs);
            using (var b = new SolidBrush(Theme.Alpha(Theme.Danger, 40))) g.FillRectangle(b, wx, plotTop, x1 - wx, plotH);
            Theme.Str(g, L.T("wipe", "Wipe"), _fSmall, new Rectangle((int)wx + K(4), plotTop + K(2), K(60), K(16)), Theme.Danger, Theme.Left);
        }

        // boss HP
        if (p.Hp.Count > 0)
        {
            var pts = new List<PointF> { new(X(0), Y(1)) };
            for (var s = 0; s < p.Hp.Count; s++) pts.Add(new PointF(X((s + 1) * 1000.0), Y(p.Hp[s])));
            var fill = new List<PointF>(pts) { new(pts[^1].X, plotBottom), new(X(0), plotBottom) };
            using (var b = new SolidBrush(Theme.Alpha(Theme.Accent, 38))) g.FillPolygon(b, fill.ToArray());
            using (var pen = new Pen(Theme.Accent, Math.Max(1.5f, K(2))) { LineJoin = LineJoin.Round })
                g.DrawLines(pen, pts.ToArray());
        }

        // legend in the right margin
        var lx = x1 + K(14);
        var lw = area.Right - lx - K(10);
        using (var pen = new Pen(Theme.Accent, Math.Max(1.5f, K(2)))) g.DrawLine(pen, lx, plotTop + K(9), lx + K(14), plotTop + K(9));
        Theme.Str(g, L.T("boss HP left", "Boss-HP übrig"), _fSmall, new Rectangle(lx + K(20), plotTop, lw - K(20), K(18)), Theme.Text, Theme.Left);
        using (var b = new SolidBrush(Theme.Alpha(DpsColor, 120))) g.FillRectangle(b, lx, plotTop + K(24), K(14), K(10));
        Theme.Str(g, L.T($"party DPS (5 s), top {Fmt.Compact(top)}/s", $"Gruppen-DPS (5 s), max. {Fmt.Compact(top)}/s"), _fSmall,
            new Rectangle(lx + K(20), plotTop + K(20), lw - K(20), K(18)), Theme.Text, Theme.Left);
        Theme.Str(g, L.T("hover for details", "Maus drüber für Details"), _fSmall, new Rectangle(lx, plotTop + K(44), lw, K(18)), Theme.Dim, Theme.Left);

        // time axis
        var step = total <= 120_000 ? 15_000 : total <= 300_000 ? 30_000 : total <= 900_000 ? 60_000 : 120_000;
        using (var tick = new Pen(Theme.Alpha(Theme.Line, 200)))
            for (long t = 0; t <= total; t += step)
            {
                var tx = X(t);
                g.DrawLine(tick, tx, plotBottom, tx, plotBottom + K(4));
                Theme.Str(g, Fmt.Duration(t), _fSmall, new Rectangle((int)tx - K(24), plotBottom + K(4), K(48), K(14)), Theme.Dim, Theme.Center);
            }

        // deaths
        Theme.Str(g, L.T("Deaths", "Tode"), _fBold, new Rectangle(area.X + K(12), deathsY - K(9), x0 - area.X - K(16), K(18)), Theme.Text, Theme.Left);
        using (var line = new Pen(Theme.Alpha(Theme.Line, 140))) g.DrawLine(line, x0, deathsY, x1, deathsY);
        foreach (var d in p.DeathList)
        {
            var cx = X(d.Ms);
            var rr = K(5);
            var c = ClassInfo.Color(d.Class);
            using (var b = new SolidBrush(d.Counts ? c : Theme.Alpha(c, 110))) g.FillEllipse(b, cx - rr, deathsY - rr, 2 * rr, 2 * rr);
            using (var pen = new Pen(d.Counts ? Theme.Danger : Theme.Back, Math.Max(1f, K(1.5f)))) g.DrawEllipse(pen, cx - rr, deathsY - rr, 2 * rr, 2 * rr);
            _marks.Add((new RectangleF(cx - rr - 2, deathsY - rr - 2, 2 * rr + 4, 2 * rr + 4),
                $"✕ {d.Name}: {d.Cause}" + (d.KillingBlow > 0 ? " " + Fmt.Compact(d.KillingBlow) : "") + $" ({DeathLine.Label(d.Kind)})"));
        }

        // mechanics
        Theme.Str(g, L.T("Mechanics", "Mechaniken"), _fBold, new Rectangle(area.X + K(12), mechY - K(9), x0 - area.X - K(16), K(18)), Theme.Text, Theme.Left);
        using (var line = new Pen(Theme.Alpha(Theme.Line, 140))) g.DrawLine(line, x0, mechY, x1, mechY);
        foreach (var w in p.Waves)
        {
            var c = MechanicColor(w.Kind);
            var wx = X(w.Ms);
            var ex = Math.Max(wx, X(w.EndMs));
            if (ex - wx > K(4))
                using (var b = new SolidBrush(Theme.Alpha(c, 90)))
                    g.FillRectangle(b, wx, mechY - K(2), ex - wx, K(4));
            var d = K(5);
            using (var b = new SolidBrush(c))
                g.FillPolygon(b, [new PointF(wx, mechY - d), new PointF(wx + d, mechY), new PointF(wx, mechY + d), new PointF(wx - d, mechY)]);
            var hit = w.Hit.Count <= 5 ? string.Join(", ", w.Hit) : L.T($"{w.Hit.Count} players", $"{w.Hit.Count} Spieler");
            _marks.Add((new RectangleF(wx - d - 2, mechY - d - 2, Math.Max(2 * d + 4, ex - wx + d + 4), 2 * d + 4),
                $"◆ {w.Name}: " + L.T($"hit {hit}", $"traf {hit}") + (w.Killed.Count > 0 ? L.T($", killed {string.Join(", ", w.Killed)}", $", tötete {string.Join(", ", w.Killed)}") : "")));
        }
        var legend = new[] { (MechanicKind.Avoidable, L.T("dodge", "ausweichen")), (MechanicKind.Group, L.T("group", "Gruppe")),
            (MechanicKind.Tank, "Tank"), (MechanicKind.Other, L.T("other", "andere")) };
        var kx = lx;
        foreach (var (kind, text) in legend)
        {
            using (var b = new SolidBrush(MechanicColor(kind)))
                g.FillPolygon(b, [new PointF(kx + K(5), mechY - K(5)), new PointF(kx + K(10), mechY), new PointF(kx + K(5), mechY + K(5)), new PointF(kx, mechY)]);
            var tw = TextRenderer.MeasureText(text, _fSmall).Width;
            Theme.Str(g, text, _fSmall, new Rectangle(kx + K(13), mechY - K(9), tw + K(4), K(18)), Theme.Dim, Theme.Left);
            kx += K(13) + tw + K(10);
        }
        using (var b = new SolidBrush(Theme.Danger)) g.FillEllipse(b, lx, deathsY - K(5), K(10), K(10));
        Theme.Str(g, L.T("own death · faded: wipe / group", "eigener Tod · blass: Wipe / Gruppe"), _fSmall,
            new Rectangle(lx + K(16), deathsY - K(9), lw - K(16), K(18)), Theme.Dim, Theme.Left);
        return panel.Bottom;
    }

    // ----- the players ---------------------------------------------------------------------------------------------------

    /// <summary>A lane per player on the time axis: busy (a key pressed), idle and dead seconds, deaths, hits by
    /// mechanics one can dodge; the numbers of the pull at the right.</summary>
    private int Lanes(Graphics g, Rectangle area, PullInfo p, int x0, int x1, int y)
    {
        var total = Math.Max(1000, p.TimelineMs);
        float X(double ms) => x0 + (float)((x1 - x0) * Math.Clamp(ms / total, 0, 1));
        var cols = new[]
        {
            (L.T("DPS", "DPS"), K(66)), (L.T("HPS", "HPS"), K(56)), (L.T("boss HP", "Boss-HP"), K(64)), (L.T("active", "aktiv"), K(60)),
            (L.T("deaths", "Tode"), K(72)),
        };
        var right = area.Right - K(8);
        var head = new Rectangle(area.X, y, area.Width, K(24));
        using (var b = new SolidBrush(Theme.Header)) g.FillRectangle(b, head);
        Theme.Str(g, L.T("Player", "Spieler"), _fSmall, new Rectangle(area.X + K(12), y, K(120), head.Height), Theme.Dim, Theme.Left);
        LaneLegend(g, x0, y, head.Height);
        var cx = right;
        foreach (var (name, w) in cols.Reverse())
        {
            Theme.Str(g, name, _fSmall, new Rectangle(cx - w, y, w, head.Height), Theme.Dim, Theme.Right);
            cx -= w;
        }
        y += head.Height + K(2);
        var rowH = K(26);
        var odd = false;
        foreach (var m in p.Members)
        {
            var row = new Rectangle(area.X, y, area.Width, rowH);
            if (odd)
                using (var b = new SolidBrush(Theme.Alpha(Theme.Panel, 150)))
                    g.FillRectangle(b, row);
            odd = !odd;
            var color = ClassInfo.Color(m.Class);
            using (var b = new SolidBrush(color)) g.FillRectangle(b, row.X, row.Y + K(5), K(3), rowH - K(10));
            var nx = row.X + K(10);
            if (ClassInfo.Icon(m.Class) is not null)
            {
                ClassIcons.Draw(g, m.Class, new Rectangle(nx, row.Y + K(4), K(18), K(18)));
                nx += K(22);
            }
            Theme.Str(g, m.Name, _fText, new Rectangle(nx, row.Y, x0 - nx - K(8), rowH), color, Theme.Left);

            // the lane: runs of seconds in the same state
            var lane = new RectangleF(x0, row.Y + K(6), x1 - x0, rowH - K(12));
            using (var bg = new SolidBrush(Theme.Alpha(Theme.Line, 90))) g.FillRectangle(bg, lane);
            var seconds = Math.Min(m.Dead.Count, (int)Math.Ceiling(total / 1000.0));
            using var busy = new SolidBrush(Theme.Alpha(color, 175));
            using var idle = new SolidBrush(Theme.Alpha(color, 45));
            using var dead = new SolidBrush(DeadColor);
            var from = 0;
            for (var s = 1; s <= seconds; s++)
            {
                if (s < seconds && State(m, s) == State(m, from)) continue;
                var brush = State(m, from) switch { 2 => dead, 1 => busy, _ => idle };
                var a = X(from * 1000.0);
                g.FillRectangle(brush, a, lane.Y, Math.Max(1, X(s * 1000.0) - a), lane.Height);
                from = s;
            }
            // deaths
            foreach (var d in p.DeathList.Where(d => d.Name == m.Name))
            {
                var dx = X(d.Ms);
                var r = K(5);
                using var pen = new Pen(d.Counts ? Theme.Danger : Theme.Dim, Math.Max(1.5f, K(2)));
                g.DrawLine(pen, dx - r, lane.Y + lane.Height / 2 - r, dx + r, lane.Y + lane.Height / 2 + r);
                g.DrawLine(pen, dx - r, lane.Y + lane.Height / 2 + r, dx + r, lane.Y + lane.Height / 2 - r);
                _marks.Add((new RectangleF(dx - r - 2, row.Y, 2 * r + 4, rowH),
                    $"✕ {m.Name}: {d.Cause}" + (d.KillingBlow > 0 ? " " + Fmt.Compact(d.KillingBlow) : "") + $" ({DeathLine.Label(d.Kind)})"));
            }
            // hits by mechanics one can dodge
            using (var b = new SolidBrush(Bad))
                foreach (var (ms, mech) in m.MechanicMs)
                {
                    var hx = X(ms);
                    var t = K(4);
                    g.FillPolygon(b, [new PointF(hx - t, row.Y + K(5)), new PointF(hx + t, row.Y + K(5)), new PointF(hx, row.Y + K(5) + t + K(1))]);
                    _marks.Add((new RectangleF(hx - t - 1, row.Y, 2 * t + 2, rowH), $"▼ {m.Name}: {mech}"));
                }

            // numbers
            var cells = new (string Text, Color Color)[]
            {
                (Fmt.Compact(m.Dps), Theme.Text),
                (m.Hps >= 1000 && (m.Class == 17 || m.Hps >= m.Dps * 0.25) ? Fmt.Compact(m.Hps) : "", Good),
                (double.IsNaN(m.BossShare) ? "–" : Fmt.Pct(m.BossShare), double.IsNaN(m.BossShare) ? Theme.Dim : m.BossShare >= 0.05 ? Good : Bad),
                (Fmt.Pct(m.Active), Theme.Text),
                (m.Deaths == 0 ? "–" : m.OwnDeaths == m.Deaths ? m.Deaths.ToString(L.Culture) : $"{m.Deaths} ({m.OwnDeaths})",
                    m.OwnDeaths > 0 ? Bad : Theme.Dim),
            };
            cx = right;
            for (var i = cols.Length - 1; i >= 0; i--)
            {
                Theme.Str(g, cells[i].Text, i == 0 ? _fBold : _fText, new Rectangle(cx - cols[i].Item2, row.Y, cols[i].Item2, rowH), cells[i].Color, Theme.Right);
                cx -= cols[i].Item2;
            }
            y += rowH;
        }
        var note = L.T("DPS while alive · boss HP: part of its max HP (loot needs 5 %) · deaths (own ones)",
            "DPS solange am Leben · Boss-HP: Anteil an seinen max. HP (Loot braucht 5 %) · Tode (eigene)");
        Theme.Str(g, note, _fSmall, new Rectangle(area.X, y + K(4), area.Width, K(18)), Theme.Dim, Theme.Right);
        return y + K(22);
    }

    /// <summary>Swatches for the lanes: busy, idle, dead, a death, a hit by a mechanic one can dodge.</summary>
    private void LaneLegend(Graphics g, int x, int y, int h)
    {
        var neutral = Color.FromArgb(170, 176, 190);
        foreach (var (text, kind) in new[] { (L.T("busy", "aktiv"), 1), (L.T("idle", "untätig"), 0), (L.T("dead", "tot"), 2),
                     (L.T("death", "Tod"), 3), (L.T("hit by a mechanic one can dodge", "von vermeidbarer Mechanik getroffen"), 4) })
        {
            var sw = new Rectangle(x, y + h / 2 - K(5), K(14), K(10));
            switch (kind)
            {
                case 3:
                    using (var pen = new Pen(Theme.Danger, Math.Max(1.5f, K(2))))
                    {
                        g.DrawLine(pen, sw.X + K(2), sw.Y, sw.Right - K(2), sw.Bottom);
                        g.DrawLine(pen, sw.X + K(2), sw.Bottom, sw.Right - K(2), sw.Y);
                    }
                    break;
                case 4:
                    using (var b = new SolidBrush(Bad))
                        g.FillPolygon(b, [new PointF(sw.X + K(2), sw.Y), new PointF(sw.Right - K(2), sw.Y), new PointF(sw.X + sw.Width / 2f, sw.Bottom)]);
                    break;
                default:
                    using (var b = new SolidBrush(kind switch { 1 => Theme.Alpha(neutral, 175), 0 => Theme.Alpha(neutral, 45), _ => DeadColor }))
                        g.FillRectangle(b, sw);
                    break;
            }
            var tw = TextRenderer.MeasureText(text, _fSmall).Width;
            Theme.Str(g, text, _fSmall, new Rectangle(sw.Right + K(4), y, tw + K(4), h), Theme.Dim, Theme.Left);
            x = sw.Right + K(4) + tw + K(12);
        }
    }

    /// <summary>0 idle, 1 busy, 2 dead.</summary>
    private static int State(PullMember m, int s) =>
        s < m.Dead.Count && m.Dead[s] ? 2 : s < m.Acting.Count && m.Acting[s] ? 1 : 0;

    // ----- what happened --------------------------------------------------------------------------------------------------

    private int Story(Graphics g, Rectangle area, PullInfo p, int y)
    {
        Theme.Str(g, L.T("What happened", "Was passiert ist"), _fH, new Rectangle(area.X, y, K(240), K(26)), Theme.Text, Theme.Left);
        Theme.Str(g, L.T("click a death for what hit the player before", "Klick auf einen Tod zeigt, was den Spieler davor traf"), _fSmall,
            new Rectangle(area.X + K(200), y + K(4), area.Width - K(200), K(20)), Theme.Dim, Theme.Right);
        y += K(32);
        var timeW = K(52);
        var iconW = K(26);
        var textX = area.X + timeW + iconW;
        var textW = area.Right - textX;
        foreach (var m in p.Moments)
        {
            var (icon, color) = Look(m);
            var font = m.Kind switch
            {
                MomentKind.Hp => _fSmall,
                MomentKind.Death or MomentKind.Wipe or MomentKind.Kill => _fBold,
                _ => _fText,
            };
            // the boss's HP steps take one quiet line
            var line = m.Kind == MomentKind.Hp && m.Detail is { } hpDetail ? m.Text + "   ·   " + hpDetail : m.Text;
            var textH = Math.Max(K(20), TextH(g, line, font, textW));
            var detailH = m.Kind != MomentKind.Hp && m.Detail is { Length: > 0 } d ? TextH(g, d, _fSmall, textW) : 0;
            var openable = m.Death >= 0;
            var open = openable && _open.Contains((p.StartMs, m.Death));
            var rowH = textH + detailH + K(5);
            var row = new Rectangle(area.X, y, area.Width, rowH);
            if (openable)
            {
                _deathRows.Add((row, m.Death));
                if (open)
                    using (var b = new SolidBrush(Theme.Panel))
                        g.FillRectangle(b, row);
            }
            Theme.Str(g, Fmt.Duration(m.Ms), _fText, new Rectangle(area.X, y, timeW - K(8), K(20)), Theme.Dim, Theme.Right);
            Theme.Str(g, icon, _fText, new Rectangle(area.X + timeW, y, iconW, K(20)), color, Theme.Left);
            var text = line + (openable ? open ? "   ▾" : "   ▸" : "");
            var textColor = m.Kind switch
            {
                MomentKind.Death => Theme.Text,
                MomentKind.Mechanic => Theme.Mix(Theme.Text, Theme.Dim, 0.3),
                _ => color,
            };
            TextRenderer.DrawText(g, text, font, new Rectangle(textX, y + (m.Kind is MomentKind.Hp ? K(2) : 0), textW, textH), textColor, Wrap);
            if (m.Kind == MomentKind.Death && m.Class != 0)
                using (var b = new SolidBrush(ClassInfo.Color(m.Class)))
                    g.FillRectangle(b, textX - K(6), y + K(4), K(2), K(13));
            if (detailH > 0)
                TextRenderer.DrawText(g, m.Detail, _fSmall, new Rectangle(textX, y + textH, textW, detailH),
                    m.Kind == MomentKind.Death ? KindColor(m.DeathKind) == Theme.Text ? Theme.Dim : Theme.Mix(KindColor(m.DeathKind), Theme.Dim, 0.35) : Theme.Dim, Wrap);
            y += rowH;
            if (open) y = Recap(g, area, p, m, textX, y);
        }
        return y;
    }

    private static (string Icon, Color Color) Look(PullMoment m) => m.Kind switch
    {
        MomentKind.Start => ("▶", Theme.Text),
        MomentKind.Hp => ("·", Theme.Dim),
        MomentKind.Mechanic => ("◆", MechanicColor(m.Mechanic)),
        MomentKind.Death => ("✕", m.DeathKind switch
        {
            DeathKind.Mistake => Bad,
            DeathKind.Group => Theme.Accent,
            DeathKind.Wipe => Theme.Dim,
            _ => Theme.Text,
        }),
        MomentKind.Wipe => ("☠", Theme.Danger),
        MomentKind.Kill => ("✔", Good),
        _ => ("■", Theme.Dim),
    };

    /// <summary>What hit the player in the seconds before a death (and the heals), or every death of the wipe.</summary>
    private int Recap(Graphics g, Rectangle area, PullInfo p, PullMoment m, int x, int y)
    {
        var w = area.Right - x - K(8);
        var box = new Rectangle(x - K(6), y, area.Right - x + K(6), 0);
        var rows = new List<(string[] Cells, Color Color)>();
        if (m.Kind == MomentKind.Wipe)
        {
            foreach (var d in p.DeathList.Where(d => d.Kind == DeathKind.Wipe))
                rows.Add(([Fmt.Duration(d.Ms), d.Name, d.Cause, d.KillingBlow > 0 ? Fmt.Compact(d.KillingBlow) : "", d.Source], Theme.Text));
        }
        else if (m.Death < p.DeathList.Count)
        {
            var d = p.DeathList[m.Death];
            foreach (var l in d.Recap.TakeLast(14))
            {
                var hp = l.Hp >= 0 && l.MaxHp > 0 ? L.T("HP ", "HP ") + Fmt.Pct(Math.Clamp(l.Hp / (double)l.MaxHp, 0, 1)) : "";
                rows.Add(([$"−{(l.BeforeMs / 1000.0).ToString("0.0", L.Culture)} s", l.Name, l.Source,
                    (l.Heal ? "+" : "−") + Fmt.Compact(l.Amount), hp], l.Heal ? Good : Theme.Text));
            }
            if (d.Tip is { } tip) rows.Add((["", "→ " + tip, "", "", ""], Theme.Accent));
            if (rows.Count == 0) rows.Add((["", L.T("nothing recorded before this death", "vor diesem Tod nichts aufgezeichnet"), "", "", ""], Theme.Dim));
        }
        var widths = m.Kind == MomentKind.Wipe ? new[] { 0.08, 0.2, 0.32, 0.12, 0.28 } : new[] { 0.09, 0.33, 0.28, 0.12, 0.18 };
        var rowH = K(20);
        box.Height = rows.Count * rowH + K(8);
        using (var b = new SolidBrush(Theme.Alpha(Theme.Header, 220))) g.FillRectangle(b, box);
        y += K(4);
        foreach (var (cells, color) in rows)
        {
            var cx = x;
            for (var i = 0; i < cells.Length; i++)
            {
                var cw = (int)(w * widths[i]);
                var right = i is 0 or 3;
                Theme.Str(g, cells[i], _fSmall, new Rectangle(cx, y, cw - K(8), rowH), i == 2 || i == 4 ? Theme.Dim : color,
                    right ? Theme.Right : Theme.Left);
                cx += cw;
            }
            y += rowH;
        }
        return y + K(10);
    }

    // ----- mechanics of the pull -------------------------------------------------------------------------------------------

    private int MechanicTable(Graphics g, Rectangle area, PullInfo p, int y)
    {
        var known = p.Waves.Where(w => w.Known).GroupBy(w => w.Name).Select(gr => (Name: gr.Key, gr.First().Kind, Waves: gr.Count(),
                Hits: gr.SelectMany(w => w.Hit).GroupBy(n => n).OrderByDescending(n => n.Count()).ToList(),
                Killed: gr.Sum(w => w.Killed.Count)))
            .OrderByDescending(x => x.Killed).ThenByDescending(x => x.Hits.Sum(h => h.Count())).ToList();
        if (known.Count == 0) return y;
        Theme.Str(g, L.T("Mechanics in this pull", "Mechaniken in diesem Pull"), _fH, new Rectangle(area.X, y, area.Width, K(26)), Theme.Text, Theme.Left);
        y += K(32);
        var widths = new[] { 0.22, 0.1, 0.07, 0.07, 0.54 };
        y = Row(g, area, y, widths, [L.T("Mechanic", "Mechanik"), L.T("Kind", "Art"), L.T("Times", "Mal"), L.T("Deaths", "Tode"), L.T("Who was hit", "Wer getroffen wurde")], true);
        foreach (var k in known)
        {
            var kind = k.Kind switch
            {
                MechanicKind.Avoidable => L.T("dodge", "ausweichen"),
                MechanicKind.Group => L.T("group", "Gruppe"),
                MechanicKind.Tank => "Tank",
                _ => L.T("other", "andere"),
            };
            var who = string.Join(", ", k.Hits.Select(h => h.Count() > 1 ? $"{h.Key} {h.Count()}×" : h.Key));
            var whoH = Math.Max(K(22), TextH(g, who, _fText, (int)(area.Width * widths[4]) - K(10)) + K(4));
            var x = area.X;
            var cells = new[] { k.Name, kind, k.Waves.ToString(L.Culture), k.Killed > 0 ? k.Killed.ToString(L.Culture) : "–" };
            for (var i = 0; i < cells.Length; i++)
            {
                var cw = (int)(area.Width * widths[i]);
                Theme.Str(g, cells[i], _fText, new Rectangle(x + K(6), y, cw - K(10), K(22)),
                    i == 1 ? MechanicColor(k.Kind) : i == 3 && k.Killed > 0 ? Bad : Theme.Text, Theme.Left);
                x += cw;
            }
            TextRenderer.DrawText(g, who, _fText, new Rectangle(x + K(6), y + K(2), (int)(area.Width * widths[4]) - K(10), whoH), Theme.Dim, Wrap);
            y += whoH;
            using var line = new Pen(Theme.Alpha(Theme.Line, 120));
            g.DrawLine(line, area.X, y, area.Right, y);
        }
        return y;
    }

    // ----- hover and clicks ------------------------------------------------------------------------------------------------

    /// <summary>Remembers the mouse over the timeline; true when the hover box needs a repaint.</summary>
    private bool PullHover(Point? at)
    {
        Point? next = null;
        if (at is { } p && _tab == PullsTab && p.Y >= TabsH && _axis is { } a)
        {
            var y = p.Y + _scroll;
            if (p.X >= a.X0 && p.X <= a.X1 && y >= a.Top && y <= a.Bottom) next = p;
        }
        if (next == _mouse) return false;
        var changed = next is not null || _mouse is not null;
        _mouse = next;
        return changed;
    }

    /// <summary>A vertical line at the mouse over the timeline and the lanes, with the moment and the marks under it.</summary>
    private void HoverBox(Graphics g, Rectangle area, PullInfo p)
    {
        if (_mouse is not { } m || _axis is not { } a) return;
        var at = new Point(m.X, m.Y + _scroll);
        var ms = (double)(at.X - a.X0) / Math.Max(1, a.X1 - a.X0) * a.Ms;
        using (var pen = new Pen(Theme.Alpha(Theme.Text, 110))) g.DrawLine(pen, at.X, a.Top, at.X, a.Bottom);
        var lines = new List<(string Text, Color Color)> { (Fmt.Duration((long)ms), Theme.Text) };
        var hp = p.HpAt(ms);
        if (!double.IsNaN(hp)) lines.Add((L.T("boss ", "Boss ") + Fmt.Pct(hp), Theme.Accent));
        lines.Add((L.T("party ", "Gruppe ") + Fmt.Compact(p.RaidDps((int)(ms / 1000))) + "/s", DpsColor));
        var dead = p.Members.Count(x => (int)(ms / 1000) < x.Dead.Count && x.Dead[(int)(ms / 1000)]);
        if (dead > 0) lines.Add((L.T($"{dead} of {p.Members.Count} dead", $"{dead} von {p.Members.Count} tot"), Theme.Dim));
        foreach (var (r, text) in _marks.Where(x => x.R.Contains(at)).Take(6)) lines.Add((text, Theme.Text));
        var w = lines.Max(l => TextRenderer.MeasureText(l.Text, _fSmall).Width) + K(16);
        var h = lines.Count * K(17) + K(10);
        var x = at.X + K(14);
        if (x + w > area.Right) x = at.X - K(14) - w;
        var y = Math.Max(a.Top, at.Y - h - K(6));
        var box = new Rectangle(x, y, w, h);
        using (var path = Theme.Rounded(box, K(5)))
        {
            using (var b = new SolidBrush(Theme.Alpha(Theme.Back, 235))) g.FillPath(b, path);
            using (var pen = new Pen(Theme.Line)) g.DrawPath(pen, path);
        }
        var ly = y + K(5);
        foreach (var (text, color) in lines)
        {
            Theme.Str(g, text, _fSmall, new Rectangle(x + K(8), ly, w - K(12), K(17)), color, Theme.Left);
            ly += K(17);
        }
    }

    /// <summary>Puts the mouse on the timeline after a paint (preview images): at a part of the pull, on a player's lane.</summary>
    public void HoverTimeline(double fraction, int lane)
    {
        if (_axis is not { } a) return;
        var x = a.X0 + (int)((a.X1 - a.X0) * Math.Clamp(fraction, 0, 1));
        _mouse = new Point(x, a.Bottom - K(22) - (int)(K(26) * (Report!.PullList[_pull].Members.Count - 1 - lane)) - K(26) / 2 - _scroll);
    }

    /// <summary>What a click at a point would do on the pulls or group tab (null: nothing).</summary>
    private Action? PullClickAt(Point p)
    {
        if (p.Y < TabsH || Report is not { } r) return null;
        var at = new Point(p.X, p.Y + _scroll);
        if (_tab == 2)
        {
            foreach (var (rc, i) in _bars)
                if (rc.Contains(at))
                    return () =>
                    {
                        Tab = PullsTab;
                        SelectPull(i);
                    };
            return null;
        }
        if (_tab != PullsTab) return null;
        foreach (var (rc, i) in _chips)
            if (rc.Contains(at))
                return () => SelectPull(i);
        if (_copyPull.Contains(at) && _pull < r.PullList.Count)
        {
            var pull = r.PullList[_pull];
            return () => CopyText(RaidText.Pull(r, pull, markdown: true), L.T($"pull {pull.N}", $"Pull {pull.N}"));
        }
        foreach (var (rc, death) in _deathRows)
            if (rc.Contains(at))
                return () =>
                {
                    var key = (r.PullList[_pull].StartMs, death);
                    if (!_open.Remove(key)) _open.Add(key);
                    Invalidate();
                };
        return null;
    }

    private void PullClick(Point p) => PullClickAt(p)?.Invoke();
}
