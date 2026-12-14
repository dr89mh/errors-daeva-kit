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
                          (m.AvoidableHits > 0 && !compact ? $", {L.T("mechanic hits", "Mechanik-Treffer")} {m.AvoidableHits}" : "") +
                          (m.Global.Count > 0 ? $", {L.T("worldwide", "weltweit")} {m.GlobalText}" : ""));
            foreach (var s in m.Strengths.Take(compact ? 2 : 4)) sb.AppendLine($"  + {s.Text}");
            foreach (var w in m.Weaknesses.Take(compact ? 2 : 4)) sb.AppendLine($"  − {w.Text}" + (w.Tip is { } tip ? $" → {tip}" : ""));
            if (m.Strengths.Count == 0 && m.Weaknesses.Count == 0)
                sb.AppendLine("  " + L.T("nothing stands out", "nichts Auffälliges"));
        }
        if (!compact && r.Members.Any(m => m.AllDeaths > 0))
        {
            sb.AppendLine();
            sb.AppendLine(Deaths(r, markdown, head: false));
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>Every death of every member, by cause, whose fault, and in which pulls (the "Copy deaths" button):
    /// <code>
    /// Ranger 1 – Ranger | 8 deaths in 18 pulls · 5 own
    /// - 3× Red orb – group mechanic – pulls 3, 4, 5
    /// - 2× Cross areas – own mistake – pull 13 (2×)
    /// </code></summary>
    public static string Deaths(RaidReport r, bool markdown, bool head = true)
    {
        var sb = new StringBuilder();
        string B(string s) => markdown ? $"**{s}**" : s;
        if (head)
        {
            var title = $"{r.Title}" + (r.Zone.Length > 0 ? $" ({r.Zone})" : "") + L.T(" – deaths", " – Tode");
            sb.AppendLine(markdown ? $"## {title}" : $"=== {title} ===");
            var all = r.Members.Sum(m => m.AllDeaths);
            var own = r.Members.Sum(m => m.Deaths);
            sb.AppendLine(L.T($"{Fmt.Pulls(r.Pulls)}, {all} deaths, {own} of them own", $"{Fmt.Pulls(r.Pulls)}, {all} Tode, davon {own} eigene") +
                          L.T(" (group mechanics and wipes are nobody's own)", " (Gruppen-Mechaniken und Wipes zählen niemandem)"));
        }
        else
        {
            sb.AppendLine(B(L.T("Deaths per member", "Tode pro Mitglied")));
        }
        foreach (var m in Ordered(r))
        {
            sb.AppendLine();
            sb.AppendLine(MemberDeaths(m, markdown));
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>One member's block of <see cref="Deaths"/> (a click on the member's card copies it).</summary>
    public static string MemberDeaths(MemberReport m, bool markdown)
    {
        var sb = new StringBuilder();
        var name = $"{m.Name} – {ClassInfo.Name(m.Class)}";
        sb.AppendLine((markdown ? $"**{name}**" : name) + " | " + Summary(m));
        foreach (var l in m.DeathLines)
            sb.AppendLine($"- {l.Count}× {l.Cause} – {l.KindText} – {l.PullsText}");
        return sb.ToString().TrimEnd();
    }

    /// <summary>One pull for Discord (the pull view's copy button): the result, what happened (without the boss's HP
    /// steps), and every player's numbers.
    /// <code>
    /// ## Pull 7 – Eternal Ludra
    /// 20:38 · 1:28 · wipe, 79.9 % HP left · 15 deaths, 6 own
    /// `0:18` † Ranger 1 died: Stomp and spikes 92.1k – own mistake
    /// </code></summary>
    public static string Pull(RaidReport r, PullInfo p, bool markdown, bool hpSteps = false)
    {
        var sb = new StringBuilder();
        string B(string s) => markdown ? $"**{s}**" : s;
        string T(int ms) => markdown ? $"`{Fmt.Duration(ms),5}`" : $"{Fmt.Duration(ms),5}";
        var title = L.T($"Pull {p.N} – {p.Boss}", $"Pull {p.N} – {p.Boss}") + (r.Zone.Length > 0 ? $" ({r.Zone})" : "");
        sb.AppendLine(markdown ? $"## {title}" : $"=== {title} ===");
        sb.AppendLine(Head(p));
        sb.AppendLine();
        sb.AppendLine(B(L.T("What happened", "Was passiert ist")));
        foreach (var m in p.Moments)
        {
            if (m.Kind == MomentKind.Hp && !hpSteps || m.Kind == MomentKind.Start) continue;
            var mark = m.Kind switch
            {
                MomentKind.Death => "† ",
                MomentKind.Wipe => "☠ ",
                MomentKind.Mechanic => "⚠ ",
                MomentKind.Kill => "✔ ",
                MomentKind.Hp => "· ",
                _ => "■ ",
            };
            var detail = m.Kind switch
            {
                MomentKind.Death => " – " + DeathLine.Label(m.DeathKind),
                MomentKind.Mechanic when m.Detail is { } d => $" ({d})",
                MomentKind.Wipe when m.Detail is { } d => $": {d}",
                _ => "",
            };
            sb.AppendLine($"{T(m.Ms)} {mark}{m.Text}{detail}");
        }
        sb.AppendLine();
        sb.AppendLine(B(L.T("Players", "Spieler")) + " " + L.T("(DPS while alive · boss HP · active · deaths)", "(DPS solange am Leben · Boss-HP · aktiv · Tode)"));
        foreach (var m in p.Members)
            sb.AppendLine($"{m.Name} ({ClassInfo.Name(m.Class)}) {Fmt.Compact(m.Dps)}/s" +
                          (m.Class == 17 && m.Hps > 0 ? $" · HPS {Fmt.Compact(m.Hps)}" : "") +
                          (double.IsNaN(m.BossShare) ? "" : $" · {Fmt.Pct(m.BossShare)}") +
                          $" · {Fmt.Pct(m.Active)}" +
                          (m.Deaths > 0 ? " · " + (m.Deaths == 1 ? L.T("1 death", "1 Tod") : L.T($"{m.Deaths} deaths", $"{m.Deaths} Tode")) +
                                          (m.OwnDeaths != m.Deaths ? L.T($" ({m.OwnDeaths} own)", $" ({m.OwnDeaths} eigene)") : "") : ""));
        return sb.ToString().TrimEnd();
    }

    /// <summary>"20:38 · 1:28 · wipe, 79.9 % HP left · 15 deaths, 6 own".</summary>
    public static string Head(PullInfo p)
    {
        var when = DateTimeOffset.FromUnixTimeMilliseconds(p.StartMs).ToLocalTime().ToString("HH:mm", L.Culture);
        var deaths = p.DeathList.Count == 0 ? L.T("no death", "kein Tod")
            : (p.DeathList.Count == 1 ? L.T("1 death", "1 Tod") : L.T($"{p.DeathList.Count} deaths", $"{p.DeathList.Count} Tode")) +
              L.T($", {p.OwnDeaths} own", $", {p.OwnDeaths} eigene");
        return $"{when} · {Fmt.Duration(p.DurationMs)} · {p.ResultText} · {deaths}";
    }

    /// <summary>The most own deaths first, then the most deaths.</summary>
    public static IEnumerable<MemberReport> Ordered(RaidReport r) =>
        r.Members.OrderByDescending(m => m.Deaths).ThenByDescending(m => m.AllDeaths).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>"8 deaths in 18 pulls · 5 own", "no death in 18 pulls".</summary>
    public static string Summary(MemberReport m)
    {
        if (m.AllDeaths == 0) return L.T($"no death in {Fmt.Pulls(m.Pulls)}", $"kein Tod in {Fmt.Pulls(m.Pulls)}");
        var deaths = m.AllDeaths == 1 ? L.T("1 death", "1 Tod") : L.T($"{m.AllDeaths} deaths", $"{m.AllDeaths} Tode");
        return deaths + L.T($" in {Fmt.Pulls(m.Pulls)}", $" in {Fmt.Pulls(m.Pulls)}") + L.T($" · {m.Deaths} own", $" · {m.Deaths} eigene");
    }
}
