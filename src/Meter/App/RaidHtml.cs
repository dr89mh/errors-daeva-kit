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
