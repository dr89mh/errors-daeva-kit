using System.Globalization;
using System.Net;
using System.Text;
using DpsMeter.Meter;

namespace DpsMeter.App;

/// <summary>The raid analysis as one self-contained HTML page (no scripts, no external files), to send to the group:
/// a card per member with strengths and weaknesses, deaths by cause, the progress pull by pull.</summary>
public static class RaidHtml
{
    private static string E(string s) => WebUtility.HtmlEncode(s);

    private static string Hex(int cls)
    {
        var c = ClassInfo.Color(cls);
        return $"#{c.R:x2}{c.G:x2}{c.B:x2}";
    }

    private static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    public static string Page(IReadOnlyList<RaidReport> reports)
    {
        var sb = new StringBuilder();
        sb.Append($$"""
            <!DOCTYPE html>
            <html lang="{{L.Lang}}"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{{E(L.T("Raid analysis", "Raid-Auswertung"))}} – {{E(string.Join(", ", reports.Select(r => r.Title)))}}</title>
            <style>
            :root{--bg:#12141a;--panel:#1b1e26;--head:#20242e;--line:#303542;--text:#e6e8ee;--dim:#8c92a2;--accent:#f0b43c;--good:#78d28c;--bad:#f08c64}
            *{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--text);font:15px/1.45 "Segoe UI",system-ui,sans-serif}
            main{max-width:1240px;margin:0 auto;padding:28px 20px 60px}
            h1{font-size:26px;margin:0 0 4px}h2{font-size:19px;margin:34px 0 12px}.dim{color:var(--dim)}
            .note{color:var(--accent);margin:6px 0}
            .grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(360px,1fr));gap:14px}
            .card{background:var(--panel);border-radius:10px;padding:14px 16px 12px;border-left:5px solid var(--c)}
            .card h3{margin:0;font-size:17px;color:var(--c);display:flex;justify-content:space-between;gap:10px}
            .card h3 span{color:var(--text);font-size:15px;white-space:nowrap}
            .stats{color:var(--dim);font-size:13px;margin:4px 0 10px}
            .card ul{list-style:none;margin:0;padding:0}.card li{margin:3px 0;padding-left:18px;text-indent:-18px}
            .plus{color:var(--good)}.minus{color:var(--bad)}.tip{display:block;color:var(--dim);font-size:13px;text-indent:0}
            table{border-collapse:collapse;width:100%;background:var(--panel);border-radius:10px;overflow:hidden}
            th,td{text-align:left;padding:7px 10px;border-bottom:1px solid var(--line)}th{background:var(--head);color:var(--dim);font-weight:600;font-size:13px}
            td.num{text-align:right;white-space:nowrap}.bar{height:8px;border-radius:4px;background:#e05a5a99}.bar.group{background:#f0b43c99}
            .chart{background:var(--panel);border-radius:10px;padding:14px}svg text{fill:var(--dim);font-size:11px}
            table.deaths{background:none;margin-top:8px;font-size:14px}table.deaths td{padding:3px 6px;border:0;vertical-align:top}
            table.deaths tr.dim{color:var(--dim)}.k0{color:var(--bad)}.k3{color:var(--accent)}.k2,.k4{color:var(--dim)}
            .legend span{display:inline-block;margin:6px 14px 0 0;font-size:13px}.legend i{display:inline-block;width:12px;height:6px;margin-right:6px;vertical-align:middle}
            footer{margin-top:40px;color:var(--dim);font-size:12px}
            h2.part{font-size:23px;margin-top:44px;padding-top:22px;border-top:1px solid var(--line)}h3{font-size:16px;margin:22px 0 8px}
            details.pull{background:var(--panel);border-radius:10px;margin:8px 0}details.pull>summary{cursor:pointer;padding:10px 14px;display:flex;gap:12px;align-items:center;flex-wrap:wrap}
            details.pull[open]>summary{border-bottom:1px solid var(--line)}.pbody{padding:6px 14px 16px}
            .pbar{display:inline-block;width:90px;height:5px;background:var(--line);border-radius:3px;overflow:hidden}.pbar i{display:block;height:100%;background:var(--accent)}.pbar i.kill{background:var(--good)}
            table.lanes td{padding:3px 8px;border-color:#262a35}table.lanes td.lane{width:58%;padding:3px 4px}table.lanes svg{display:block}
            table.story{background:none}table.story td{border:0;padding:2px 8px;vertical-align:top}table.story td.t{color:var(--dim);text-align:right;width:52px;white-space:nowrap}
            table.story tr.hp td{color:var(--dim);font-size:13px}table.story .d{display:block;color:var(--dim);font-size:13px}
            table.story details summary{cursor:pointer}table.recap{background:var(--head);margin:4px 0 8px;font-size:13px}table.recap td{padding:2px 8px;border:0}
            .heal{color:var(--good)}.m0{color:var(--bad)}.m1{color:var(--accent)}.m2{color:#6e96e6}.m3{color:var(--dim)}
            </style></head><body><main>
            """);
        foreach (var r in reports) Report(sb, r);
        sb.Append($"<footer>{E(L.T("Made with the DPS Meter", "Erstellt mit dem DPS-Meter"))} {E(Program.Version)} · " +
                  $"Errors Daeva Kit · {DateTime.Now:dd.MM.yyyy HH:mm}</footer></main></body></html>");
        return sb.ToString();
    }

    private static void Report(StringBuilder sb, RaidReport r)
    {
        sb.Append($"<h1>{E(r.Title)}</h1><div class=dim>{E(r.Zone)} · ");
        sb.Append(E(L.T($"{Fmt.Pulls(r.Pulls)}, {r.Kills} kills", $"{Fmt.Pulls(r.Pulls)}, {r.Kills} Kills")));
        if (r.Kills == 0 && r.Pulls > 0)
            sb.Append(E(L.T($", best {Fmt.Pct(r.BestHpLeft)} HP left", $", bester Versuch {Fmt.Pct(r.BestHpLeft)} HP übrig")));
        sb.Append($" · {E(Fmt.Duration(r.FightMs))} {E(L.T("in fights", "im Kampf"))}");
        if (r.PullList.Count > 0)
        {
            var first = DateTimeOffset.FromUnixTimeMilliseconds(r.PullList[0].StartMs).ToLocalTime();
            sb.Append($" · {first:dd.MM.yyyy}");
        }
        sb.Append("</div>");
        if (r.WipeDeaths > 0)
            sb.Append($"<div class=dim>{E(L.T($"{r.WipeDeaths} deaths in wipes or by group mechanics are not held against anyone.", $"{r.WipeDeaths} Tode in Wipes oder durch Gruppen-Mechaniken werden niemandem angerechnet."))}</div>");
        foreach (var n in r.Notes) sb.Append($"<div class=note>! {E(n)}</div>");

        if (r.PullList.Count > 0)
        {
            Pulls(sb, r);
            sb.Append($"<h2 class=part>{E(L.T($"Summary of all {Fmt.Pulls(r.PullList.Count)}", $"Zusammenfassung aller {Fmt.Pulls(r.PullList.Count)}"))}</h2>");
        }
        sb.Append($"<h2>{E(L.T("Members", "Mitglieder"))}</h2><div class=grid>");
        foreach (var m in r.Members)
        {
            sb.Append($"<div class=card style=\"--c:{Hex(m.Class)}\"><h3>{E(m.Name)}<span>");
            if (m.Participating) sb.Append(E(L.T($"#{m.DpsRank}", $"Platz {m.DpsRank}") + $" · {Fmt.Compact(m.Dps)}/s"));
            sb.Append("</span></h3><div class=stats>");
            var stats = new List<string>
            {
                ClassInfo.Name(m.Class), L.T("active", "aktiv") + " " + Fmt.Pct(m.Active),
                L.T($"own deaths {m.Deaths} in {Fmt.Pulls(m.Pulls)}", $"eigene Tode {m.Deaths} in {Fmt.Pulls(m.Pulls)}"),
            };
            if (m.AvoidableHits > 0) stats.Add(L.T("mechanic hits", "Mechanik-Treffer") + " " + m.AvoidableHits);
            stats.Add(L.T("crit", "Krit") + " " + Fmt.Pct(m.Crit));
            if (!double.IsNaN(m.BackReference)) stats.Add(L.T("back", "Rücken") + " " + Fmt.Pct(m.Back));
            if (m.MainBuff is { } buff) stats.Add($"{buff} {Fmt.Pct(m.MainBuffUptime)}");
            if (m.Global.Count > 0) stats.Add(L.T("worldwide", "weltweit") + " " + m.GlobalText + " (NotMeter)");
            sb.Append(E(string.Join(" · ", stats))).Append("</div><ul>");
            foreach (var s in m.Strengths) sb.Append($"<li class=plus>+ {E(s.Text)}</li>");
            foreach (var w in m.Weaknesses)
                sb.Append($"<li class=minus>− {E(w.Text)}{(w.Tip is { } tip ? $"<span class=tip>→ {E(tip)}</span>" : "")}</li>");
            if (m.Strengths.Count == 0 && m.Weaknesses.Count == 0) sb.Append($"<li class=dim>{E(L.T("nothing stands out", "nichts Auffälliges"))}</li>");
            sb.Append("</ul></div>");
        }
        sb.Append("</div>");

        if (r.Causes.Count > 0)
        {
            var max = Math.Max(1, r.Causes.Max(c => c.Deaths));
            sb.Append($"<h2>{E(L.T("Deaths by cause", "Tode nach Ursache"))}</h2><table><tr><th>{E(L.T("Cause", "Ursache"))}</th><th></th>" +
                      $"<th>{E(L.T("Deaths", "Tode"))}</th><th>{E(L.T("Players", "Spieler"))}</th><th>{E(L.T("What to do", "Was hilft"))}</th></tr>");
            foreach (var c in r.Causes.Take(20))
            {
                var kind = c.Kind switch
                {
                    MechanicKind.Group => " · " + L.T("group mechanic", "Gruppen-Mechanik"),
                    MechanicKind.Avoidable => " · " + L.T("avoidable", "vermeidbar"),
                    MechanicKind.Tank => " · Tank",
                    _ => "",
                };
                sb.Append($"<tr><td>{E(c.Name)}<span class=dim>{E(kind)}</span></td><td style=\"width:22%\"><div class=\"bar{(c.Kind == MechanicKind.Group ? " group" : "")}\" style=\"width:{N(100.0 * c.Deaths / max)}%\"></div></td>" +
                          $"<td class=num>{c.Deaths}</td><td class=num>{c.Players}</td><td>{E(c.Tip ?? "")}</td></tr>");
            }
            sb.Append("</table>");
        }

        if (r.Members.Any(m => m.AllDeaths > 0))
        {
            sb.Append($"<h2>{E(L.T("Deaths per member", "Tode pro Mitglied"))}</h2><p class=dim>{E(L.T(
                "own mistake = a mechanic one can dodge · individual = another attack, still the player's own death · group mechanic and died in a wipe are not counted",
                "eigener Fehler = Mechanik, der man ausweichen kann · individuell = anderer Angriff, trotzdem ein eigener Tod · Gruppen-Mechanik und Tod im Wipe zählen nicht"))}</p><div class=grid>");
            foreach (var m in RaidText.Ordered(r))
            {
                sb.Append($"<div class=card style=\"--c:{Hex(m.Class)}\"><h3>{E(m.Name)} – {E(ClassInfo.Name(m.Class))}<span>{E(RaidText.Summary(m))}</span></h3>");
                if (m.DeathLines.Count > 0)
                {
                    sb.Append("<table class=deaths>");
                    foreach (var l in m.DeathLines)
                        sb.Append($"<tr{(l.Counts ? "" : " class=dim")}><td class=num>{l.Count}×</td><td>{E(l.Cause)}</td>" +
                                  $"<td class=\"k{(int)l.Kind}\">{E(l.KindText)}</td><td class=dim>{E(l.PullsText)}</td></tr>");
                    sb.Append("</table>");
                }
                sb.Append("</div>");
            }
            sb.Append("</div>");
        }

        if (r.PullList.Count > 1) Charts(sb, r);
    }

    // ----- pull by pull -------------------------------------------------------------------------------------------------

    /// <summary>Every pull as a section to open: timeline, a lane per player, what happened, the mechanics.</summary>
    private static void Pulls(StringBuilder sb, RaidReport r)
    {
        sb.Append($"<h2 class=part>{E(L.T("Pull by pull", "Pull für Pull"))}</h2><p class=dim>{E(L.T(
            "Open a pull to see it second by second. Hover the marks for details.",
            "Einen Pull aufklappen, um ihn Sekunde für Sekunde zu sehen. Maus über die Markierungen zeigt Details."))}</p>");
        foreach (var p in r.PullList)
        {
            var done = Math.Clamp(1 - p.HpLeft, 0, 1);
            sb.Append($"<details class=pull><summary><b>{E(L.T($"Pull {p.N}", $"Pull {p.N}"))}</b><span>{E(p.Boss)}</span>" +
                      $"<span class=pbar><i{(p.Kill ? " class=kill" : "")} style=\"width:{N(done * 100)}%\"></i></span>" +
                      $"<span class=dim>{E(RaidText.Head(p))}</span></summary><div class=pbody>");
            Timeline(sb, p);
            Lanes(sb, p);
            Story(sb, p);
            Mechanics(sb, p);
            sb.Append("</div></details>");
        }
    }

    private const int TW = 1000, TL = 60, TR = 990;

    private static double TX(PullInfo p, double ms) => TL + (TR - TL) * Math.Clamp(ms / Math.Max(1000, p.TimelineMs), 0, 1);

    /// <summary>Boss HP over the pull, the party's damage per 5 s behind it, the wipe, deaths and mechanics below.</summary>
    private static void Timeline(StringBuilder sb, PullInfo p)
    {
        const int top = 10, h = 120, bottom = top + h, deaths = bottom + 32, mech = deaths + 22;
        double Y(double v) => bottom - h * Math.Clamp(v, 0, 1);
        sb.Append($"<svg viewBox=\"0 0 {TW} {mech + 14}\" width=\"100%\">");
        foreach (var q in new[] { 0.0, 0.5, 1.0 })
            sb.Append($"<line x1=\"{TL}\" x2=\"{TR}\" y1=\"{N(Y(q))}\" y2=\"{N(Y(q))}\" stroke=\"#303542\"/><text x=\"{TL - 6}\" y=\"{N(Y(q) + 4)}\" text-anchor=\"end\">{E(Fmt.Pct(q))}</text>");
        var buckets = (p.RaidDamage.Count + 4) / 5;
        var dps = Enumerable.Range(0, buckets).Select(i => p.RaidDps(Math.Min(p.RaidDamage.Count - 1, i * 5 + 4), 5)).ToArray();
        var max = Math.Max(1, dps.DefaultIfEmpty(1).Max());
        for (var i = 0; i < buckets; i++)
        {
            if (dps[i] <= 0) continue;
            var x = TX(p, i * 5000.0);
            var bh = h * 0.92 * dps[i] / max;
            sb.Append($"<rect x=\"{N(x)}\" y=\"{N(bottom - bh)}\" width=\"{N(Math.Max(1, TX(p, (i + 1) * 5000.0) - x - 1))}\" height=\"{N(bh)}\" fill=\"#6e96e6\" fill-opacity=\"0.3\">" +
                      $"<title>{E(Fmt.Duration(i * 5000L))}: {E(L.T("party", "Gruppe"))} {E(Fmt.Compact(dps[i]))}/s</title></rect>");
        }
        if (p.WipeMs >= 0)
            sb.Append($"<rect x=\"{N(TX(p, p.WipeMs))}\" y=\"{top}\" width=\"{N(TR - TX(p, p.WipeMs))}\" height=\"{h}\" fill=\"#e05a5a\" fill-opacity=\"0.16\"/>" +
                      $"<text x=\"{N(TX(p, p.WipeMs) + 4)}\" y=\"{top + 12}\" style=\"fill:#e05a5a\">{E(L.T("wipe", "Wipe"))}</text>");
        if (p.Hp.Count > 0)
        {
            var pts = new StringBuilder($"{N(TX(p, 0))},{N(Y(1))}");
            for (var s = 0; s < p.Hp.Count; s++) pts.Append($" {N(TX(p, (s + 1) * 1000.0))},{N(Y(p.Hp[s]))}");
            sb.Append($"<polygon points=\"{pts} {N(TX(p, p.Hp.Count * 1000.0))},{bottom} {TL},{bottom}\" fill=\"#f0b43c\" fill-opacity=\"0.14\"/>");
            sb.Append($"<polyline points=\"{pts}\" fill=\"none\" stroke=\"#f0b43c\" stroke-width=\"2\"/>");
        }
        var step = p.TimelineMs <= 120_000 ? 15_000 : p.TimelineMs <= 300_000 ? 30_000 : p.TimelineMs <= 900_000 ? 60_000 : 120_000;
        for (long t = 0; t <= p.TimelineMs; t += step)
            sb.Append($"<text x=\"{N(TX(p, t))}\" y=\"{bottom + 14}\" text-anchor=\"middle\">{E(Fmt.Duration(t))}</text>");
        sb.Append($"<text x=\"0\" y=\"{deaths + 4}\">{E(L.T("Deaths", "Tode"))}</text><line x1=\"{TL}\" x2=\"{TR}\" y1=\"{deaths}\" y2=\"{deaths}\" stroke=\"#303542\"/>");
        foreach (var d in p.DeathList)
            sb.Append($"<circle cx=\"{N(TX(p, d.Ms))}\" cy=\"{deaths}\" r=\"5\" fill=\"{Hex(d.Class)}\" fill-opacity=\"{(d.Counts ? "1" : "0.45")}\" stroke=\"{(d.Counts ? "#e05a5a" : "#12141a")}\" stroke-width=\"1.5\">" +
                      $"<title>{E(Fmt.Duration(d.Ms))} ✕ {E(d.Name)}: {E(d.Cause)}{(d.KillingBlow > 0 ? " " + E(Fmt.Compact(d.KillingBlow)) : "")} ({E(DeathLine.Label(d.Kind))})</title></circle>");
        sb.Append($"<text x=\"0\" y=\"{mech + 4}\">{E(L.T("Mechanics", "Mechaniken"))}</text><line x1=\"{TL}\" x2=\"{TR}\" y1=\"{mech}\" y2=\"{mech}\" stroke=\"#303542\"/>");
        foreach (var w in p.Waves)
        {
            var x = TX(p, w.Ms);
            var hit = string.Join(", ", w.Hit);
            sb.Append($"<path d=\"M{N(x)} {mech - 5} L{N(x + 5)} {mech} L{N(x)} {mech + 5} L{N(x - 5)} {mech}Z\" fill=\"{MechColor(w.Kind)}\">" +
                      $"<title>{E(Fmt.Duration(w.Ms))} {E(w.Name)}: {E(L.T("hit", "traf"))} {E(hit)}{(w.Killed.Count > 0 ? E(L.T($", killed {string.Join(", ", w.Killed)}", $", tötete {string.Join(", ", w.Killed)}")) : "")}</title></path>");
        }
        sb.Append("</svg>");
    }

    private static string MechColor(MechanicKind k) => k switch
    {
        MechanicKind.Avoidable => "#f08c64",
        MechanicKind.Group => "#f0b43c",
        MechanicKind.Tank => "#6e96e6",
        _ => "#8c92a2",
    };

    /// <summary>A row per player: the lane (busy, idle, dead, deaths, hits by mechanics one can dodge) and the numbers.</summary>
    private static void Lanes(StringBuilder sb, PullInfo p)
    {
        sb.Append($"<table class=lanes><tr><th>{E(L.T("Player", "Spieler"))}</th><th>{E(L.T("busy · idle · dead · ✕ death · ▼ hit by a mechanic one can dodge", "aktiv · untätig · tot · ✕ Tod · ▼ von vermeidbarer Mechanik getroffen"))}</th>" +
                  $"<th>DPS</th><th>HPS</th><th>{E(L.T("boss HP", "Boss-HP"))}</th><th>{E(L.T("active", "aktiv"))}</th><th>{E(L.T("deaths", "Tode"))}</th></tr>");
        var seconds = Math.Max(1, (int)Math.Ceiling(p.TimelineMs / 1000.0));
        foreach (var m in p.Members)
        {
            var c = Hex(m.Class);
            sb.Append($"<tr><td style=\"color:{c};white-space:nowrap\">{E(m.Name)}</td><td class=lane><svg viewBox=\"0 0 {seconds} 16\" preserveAspectRatio=\"none\" width=\"100%\" height=\"16\">");
            var from = 0;
            int State(int s) => s < m.Dead.Count && m.Dead[s] ? 2 : s < m.Acting.Count && m.Acting[s] ? 1 : 0;
            for (var s = 1; s <= seconds; s++)
            {
                if (s < seconds && State(s) == State(from)) continue;
                var (fill, op) = State(from) switch { 2 => ("#40222a", "1"), 1 => (c, "0.7"), _ => (c, "0.18") };
                sb.Append($"<rect x=\"{from}\" y=\"2\" width=\"{s - from}\" height=\"12\" fill=\"{fill}\" fill-opacity=\"{op}\"/>");
                from = s;
            }
            foreach (var d in p.DeathList.Where(d => d.Name == m.Name))
                sb.Append($"<rect x=\"{N(d.Ms / 1000.0 - seconds * 0.003)}\" y=\"0\" width=\"{N(seconds * 0.006)}\" height=\"16\" fill=\"{(d.Counts ? "#e05a5a" : "#8c92a2")}\">" +
                          $"<title>{E(Fmt.Duration(d.Ms))} ✕ {E(d.Cause)} ({E(DeathLine.Label(d.Kind))})</title></rect>");
            foreach (var (ms, mech) in m.MechanicMs)
                sb.Append($"<path d=\"M{N(ms / 1000.0 - seconds * 0.004)} 0 L{N(ms / 1000.0 + seconds * 0.004)} 0 L{N(ms / 1000.0)} 7Z\" fill=\"#f08c64\"><title>{E(Fmt.Duration(ms))} {E(mech)}</title></path>");
            sb.Append("</svg></td>");
            var hps = m.Hps >= 1000 && (m.Class == 17 || m.Hps >= m.Dps * 0.25) ? Fmt.Compact(m.Hps) : "";
            var share = double.IsNaN(m.BossShare) ? "–" : Fmt.Pct(m.BossShare);
            var deaths = m.Deaths == 0 ? "–" : m.OwnDeaths == m.Deaths ? m.Deaths.ToString(L.Culture) : $"{m.Deaths} ({m.OwnDeaths})";
            sb.Append($"<td class=num><b>{E(Fmt.Compact(m.Dps))}</b></td><td class=\"num heal\">{E(hps)}</td>" +
                      $"<td class=num style=\"color:{(double.IsNaN(m.BossShare) ? "var(--dim)" : m.BossShare >= 0.05 ? "var(--good)" : "var(--bad)")}\">{E(share)}</td>" +
                      $"<td class=num>{E(Fmt.Pct(m.Active))}</td><td class=num{(m.OwnDeaths > 0 ? " style=\"color:var(--bad)\"" : "")}>{E(deaths)}</td></tr>");
        }
        sb.Append($"</table><p class=dim style=\"font-size:13px\">{E(L.T("DPS while alive · boss HP: part of its max HP (loot needs 5 %) · deaths (own ones)", "DPS solange am Leben · Boss-HP: Anteil an seinen max. HP (Loot braucht 5 %) · Tode (eigene)"))}</p>");
    }

    /// <summary>What happened, line by line; a death opens to what hit the player before.</summary>
    private static void Story(StringBuilder sb, PullInfo p)
    {
        sb.Append($"<h3>{E(L.T("What happened", "Was passiert ist"))}</h3><table class=story>");
        foreach (var m in p.Moments)
        {
            var (icon, cls) = m.Kind switch
            {
                MomentKind.Start => ("▶", ""),
                MomentKind.Hp => ("·", ""),
                MomentKind.Mechanic => ("◆", $"m{(int)m.Mechanic switch { 1 => 0, 2 => 1, 3 => 2, _ => 3 }}"),
                MomentKind.Death => ("✕", $"k{(int)m.DeathKind}"),
                MomentKind.Wipe => ("☠", "minus"),
                MomentKind.Kill => ("✔", "plus"),
                _ => ("■", "dim"),
            };
            sb.Append($"<tr{(m.Kind == MomentKind.Hp ? " class=hp" : "")}><td class=t>{E(Fmt.Duration(m.Ms))}</td><td class=\"{cls}\">{icon}</td><td>");
            var text = m.Kind == MomentKind.Hp && m.Detail is { } hp ? m.Text + " · " + hp : m.Text;
            var bold = m.Kind is MomentKind.Death or MomentKind.Wipe or MomentKind.Kill;
            var detail = m.Kind != MomentKind.Hp && m.Detail is { Length: > 0 } d ? $"<span class=d>{E(d)}</span>" : "";
            if (m.Death >= 0 && Recap(p, m) is { Length: > 0 } recap)
                sb.Append($"<details><summary>{(bold ? "<b>" : "")}{E(text)}{(bold ? "</b>" : "")}</summary>{detail}{recap}</details>");
            else
                sb.Append($"{(bold ? "<b>" : "")}{E(text)}{(bold ? "</b>" : "")}{detail}");
            sb.Append("</td></tr>");
        }
        sb.Append("</table>");
    }

    /// <summary>The hits and heals before a death (or every death of the wipe) as a small table.</summary>
    private static string Recap(PullInfo p, PullMoment m)
    {
        var sb = new StringBuilder("<table class=recap>");
        if (m.Kind == MomentKind.Wipe)
            foreach (var d in p.DeathList.Where(d => d.Kind == DeathKind.Wipe))
                sb.Append($"<tr><td class=num>{E(Fmt.Duration(d.Ms))}</td><td>{E(d.Name)}</td><td>{E(d.Cause)}</td><td class=num>{(d.KillingBlow > 0 ? E(Fmt.Compact(d.KillingBlow)) : "")}</td><td class=dim>{E(d.Source)}</td></tr>");
        else if (m.Death < p.DeathList.Count)
        {
            var d = p.DeathList[m.Death];
            if (d.Recap.Count == 0) return "";
            foreach (var l in d.Recap.TakeLast(14))
            {
                var hp = l.Hp >= 0 && l.MaxHp > 0 ? "HP " + Fmt.Pct(Math.Clamp(l.Hp / (double)l.MaxHp, 0, 1)) : "";
                sb.Append($"<tr{(l.Heal ? " class=heal" : "")}><td class=num>−{E((l.BeforeMs / 1000.0).ToString("0.0", L.Culture))} s</td><td>{E(l.Name)}</td>" +
                          $"<td class=dim>{E(l.Source)}</td><td class=num>{(l.Heal ? "+" : "−")}{E(Fmt.Compact(l.Amount))}</td><td class=dim>{E(hp)}</td></tr>");
            }
            if (d.Tip is { } tip) sb.Append($"<tr><td></td><td colspan=4 class=note>→ {E(tip)}</td></tr>");
        }
        return sb.Append("</table>").ToString();
    }

    /// <summary>The known mechanics of the pull: how often, deaths, who was hit.</summary>
    private static void Mechanics(StringBuilder sb, PullInfo p)
    {
        var known = p.Waves.Where(w => w.Known).GroupBy(w => w.Name).Select(g => (Name: g.Key, g.First().Kind, Waves: g.Count(),
                Hits: g.SelectMany(w => w.Hit).GroupBy(n => n).OrderByDescending(n => n.Count()).ToList(), Killed: g.Sum(w => w.Killed.Count)))
            .OrderByDescending(x => x.Killed).ThenByDescending(x => x.Hits.Sum(h => h.Count())).ToList();
        if (known.Count == 0) return;
        sb.Append($"<h3>{E(L.T("Mechanics in this pull", "Mechaniken in diesem Pull"))}</h3><table><tr><th>{E(L.T("Mechanic", "Mechanik"))}</th>" +
                  $"<th>{E(L.T("Times", "Mal"))}</th><th>{E(L.T("Deaths", "Tode"))}</th><th>{E(L.T("Who was hit", "Wer getroffen wurde"))}</th></tr>");
        foreach (var k in known)
            sb.Append($"<tr><td><span style=\"color:{MechColor(k.Kind)}\">◆</span> {E(k.Name)}</td><td class=num>{k.Waves}</td><td class=num>{(k.Killed > 0 ? k.Killed.ToString(L.Culture) : "–")}</td>" +
                      $"<td class=dim>{E(string.Join(", ", k.Hits.Select(h => h.Count() > 1 ? $"{h.Key} {h.Count()}×" : h.Key)))}</td></tr>");
        sb.Append("</table>");
    }

    /// <summary>Progress per pull as bars, damage per second per pull as lines (inline SVG).</summary>
    private static void Charts(StringBuilder sb, RaidReport r)
    {
        var pulls = r.PullList;
        const int w = 1160, h = 170, pad = 24;
        sb.Append($"<h2>{E(L.T("Progress per pull (boss HP taken)", "Fortschritt pro Pull (Boss-HP geschafft)"))}</h2><div class=chart>");
        sb.Append($"<svg viewBox=\"0 0 {w} {h + 20}\" width=\"100%\">");
        var slot = (w - 2.0 * pad) / pulls.Count;
        var bw = Math.Min(40, slot * 0.7);
        for (var i = 0; i < pulls.Count; i++)
        {
            var p = pulls[i];
            var bh = (h - 30) * (1 - p.HpLeft);
            var x = pad + slot * i + (slot - bw) / 2;
            sb.Append($"<rect x=\"{N(x)}\" y=\"{N(h - bh)}\" width=\"{N(bw)}\" height=\"{N(Math.Max(1, bh))}\" rx=\"3\" fill=\"{(p.Kill ? "#78d28c" : "#f0b43c")}\"/>");
            sb.Append($"<text x=\"{N(x + bw / 2)}\" y=\"{N(h - bh - 4)}\" text-anchor=\"middle\">{(p.Kill ? "✔" : E(Fmt.Pct(p.HpLeft)))}</text>");
            sb.Append($"<text x=\"{N(x + bw / 2)}\" y=\"{h + 14}\" text-anchor=\"middle\">{p.N}</text>");
        }
        sb.Append("</svg></div>");

        var members = r.Members.Where(m => m.Participating).ToList();
        var top = Math.Max(1, pulls.SelectMany(p => p.Dps.Values).DefaultIfEmpty(1).Max());
        const int lh = 260;
        sb.Append($"<h2>{E(L.T("Damage per second per pull (while alive)", "Schaden pro Sekunde je Pull (solange am Leben)"))}</h2><div class=chart>");
        sb.Append($"<svg viewBox=\"0 0 {w} {lh + 10}\" width=\"100%\">");
        for (var q = 1; q <= 4; q++)
        {
            var gy = lh - (lh - 20) * q / 4.0;
            sb.Append($"<line x1=\"{pad}\" x2=\"{w - 60}\" y1=\"{N(gy)}\" y2=\"{N(gy)}\" stroke=\"#303542\"/><text x=\"{w - 54}\" y=\"{N(gy + 4)}\">{E(Fmt.Compact(top * q / 4))}</text>");
        }
        double X(int i) => pad + (w - 60 - 2.0 * pad) * i / Math.Max(1, pulls.Count - 1);
        double Y(double v) => lh - (lh - 20) * v / top;
        foreach (var m in members)
        {
            var color = Hex(m.Class);
            var path = new StringBuilder();
            var pen = false;
            for (var i = 0; i < pulls.Count; i++)
            {
                if (!pulls[i].Dps.TryGetValue(m.Name, out var v) || v <= 0)
                {
                    pen = false;
                    continue;
                }
                path.Append(pen ? " L" : " M").Append(N(X(i))).Append(' ').Append(N(Y(v)));
                pen = true;
                sb.Append($"<circle cx=\"{N(X(i))}\" cy=\"{N(Y(v))}\" r=\"2.5\" fill=\"{color}\"/>");
            }
            if (path.Length > 0) sb.Append($"<path d=\"{path}\" fill=\"none\" stroke=\"{color}\" stroke-width=\"2\"/>");
        }
        sb.Append("</svg><div class=legend>");
        foreach (var m in members) sb.Append($"<span><i style=\"background:{Hex(m.Class)}\"></i>{E(m.Name)}</span>");
        sb.Append("</div></div>");
    }
}
