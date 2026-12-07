using System.Text;
using DpsMeter.Meter;

namespace DpsMeter.App;

/// <summary>The raid analysis as text: for the console, and as Markdown for Discord (copy button). <c>compact</c> keeps
/// it short for a Discord message: the top causes, two strengths and two weaknesses per member.</summary>
public static class RaidText
{
    public static string Format(RaidReport r, bool markdown, bool compact = false)
    {
        var sb = new StringBuilder();
        string B(string s) => markdown ? $"**{s}**" : s;
        var head = $"{r.Title}" + (r.Zone.Length > 0 ? $" ({r.Zone})" : "");
        sb.AppendLine(markdown ? $"## {head}" : $"=== {head} ===");
        sb.AppendLine(L.T($"{Fmt.Pulls(r.Pulls)}, {r.Kills} kills", $"{Fmt.Pulls(r.Pulls)}, {r.Kills} Kills") +
                      (r.Kills == 0 && r.Pulls > 0 ? L.T($", best: {Fmt.Pct(r.BestHpLeft)} HP left", $", bester Versuch: {Fmt.Pct(r.BestHpLeft)} HP übrig") : "") +
                      $", {Fmt.Duration(r.FightMs)} " + L.T("in fights", "im Kampf"));
        if (r.Causes.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine(B(L.T("Deaths by cause", "Tode nach Ursache")));
            foreach (var c in r.Causes.Take(compact ? 5 : 8))
                sb.AppendLine($"- {c.Name}: {c.Deaths}× ({L.T($"{c.Players} players", $"{c.Players} Spieler")})" +
                              (c.Kind == MechanicKind.Group ? L.T(" – group mechanic", " – Gruppen-Mechanik") : "") +
                              (c.Tip is { } t && !compact ? $" → {t}" : ""));
        }
        if (r.WipeDeaths > 0 && !compact)
            sb.AppendLine(L.T($"{r.WipeDeaths} deaths happened in wipes or by group mechanics: they are not held against anyone below.",
                $"{r.WipeDeaths} Tode passierten in Wipes oder durch Gruppen-Mechaniken: sie werden unten niemandem angerechnet."));
        foreach (var n in r.Notes) sb.AppendLine("! " + n);
        foreach (var m in r.Members)
        {
            sb.AppendLine();
            sb.AppendLine(B($"{m.Name} ({ClassInfo.Name(m.Class)})") +
                          $" – {Fmt.Compact(m.Dps)}/s" + (m.DpsRank > 0 ? ", " + L.T($"place {m.DpsRank}", $"Platz {m.DpsRank}") : "") +
                          $", {L.T("active", "aktiv")} {Fmt.Pct(m.Active)}, " +
                          L.T($"own deaths {m.Deaths} in {Fmt.Pulls(m.Pulls)}", $"eigene Tode {m.Deaths} in {Fmt.Pulls(m.Pulls)}") +
                          (m.AvoidableHits > 0 && !compact ? $", {L.T("mechanic hits", "Mechanik-Treffer")} {m.AvoidableHits}" : ""));
            foreach (var s in m.Strengths.Take(compact ? 2 : 4)) sb.AppendLine($"  + {s.Text}");
            foreach (var w in m.Weaknesses.Take(compact ? 2 : 4)) sb.AppendLine($"  − {w.Text}" + (w.Tip is { } tip ? $" → {tip}" : ""));
            if (m.Strengths.Count == 0 && m.Weaknesses.Count == 0)
                sb.AppendLine("  " + L.T("nothing stands out", "nichts Auffälliges"));
        }
        return sb.ToString().TrimEnd();
    }
}
