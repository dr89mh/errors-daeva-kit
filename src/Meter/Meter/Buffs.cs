namespace DpsMeter.Meter;

/// <summary>Who a buff or debuff went to, seen from the player behind it.</summary>
public enum EffectKind
{
    /// <summary>A player's buff on themselves.</summary>
    Self,
    /// <summary>A player's buff on another player of the party.</summary>
    Party,
    /// <summary>A player's debuff on an enemy.</summary>
    Debuff,
    /// <summary>An enemy's debuff on a player.</summary>
    Enemy,
}

/// <summary>One stretch of a buff or debuff on one entity inside a fight. <see cref="Caster"/> is the player behind it,
/// 0 for an enemy's debuff.</summary>
public sealed class EffectSpan(uint target, uint buff, uint caster, EffectKind kind, long start, long end)
{
    public uint Target { get; } = target;
    public uint Buff { get; } = buff;
    public uint Caster { get; } = caster;
    public EffectKind Kind { get; } = kind;
    public long Start { get; } = start;
    public long End = end;
}

/// <summary>Totals of one buff or debuff (one effect id) in a fight, from the side of the player who gave it or the
/// player who had it.</summary>
public sealed class EffectStats(uint buff, EffectKind kind)
{
    public uint Buff { get; } = buff;
    public EffectKind Kind { get; } = kind;
    public int Applications;
    /// <summary>Damage dealt while it was active: by the party (given) or by its holder (received).</summary>
    public long DamageUnder;
    /// <summary>For an enemy's debuff: the enemy's name.</summary>
    public string? From;
    public readonly HashSet<uint> Targets = new();

    public void Merge(EffectStats o)
    {
        Applications += o.Applications;
        DamageUnder += o.DamageUnder;
        From ??= o.From;
        Targets.UnionWith(o.Targets);
    }
}

/// <summary>One line of the buff tables. <see cref="Uptime"/>: share of the time it was up (party buffs: averaged over
/// the other players, debuffs: on their main target). <see cref="Share"/>: <see cref="DamageUnder"/> against the party's
/// damage (given) or the holder's own damage (received).</summary>
public sealed record EffectRow(uint Buff, string Name, EffectKind Kind, string? From, int Targets, int Applications, double Uptime,
    long DamageUnder, double Share) : IDetailRow
{
    /// <summary>The skill behind the effect (for its icon).</summary>
    public uint Code => ClassEffects.IconSkill(Buff) ?? Buff / 10;

    /// <summary>Debuffs tab: the damage over time of the player's skill behind it (the debuff's own damage; how much more
    /// damage the boss took because of it the game does not say). 0: none, or shown on another debuff of the skill.</summary>
    public long DotDamage { get; init; }

    public bool Periodic => false;
}

/// <summary>Where the debuffs on one enemy count: from <see cref="From"/> to <see cref="To"/> (its first hit to its death
/// or the end of the fight).</summary>
public readonly record struct DebuffWindow(uint Target, long From, long To);

public static class Spans
{
    /// <summary>Debuff uptime over several enemies: per enemy the time inside its window with at least one of
    /// <paramref name="spans"/> on it, added up, and the windows added up.</summary>
    public static (long Covered, long Window) Uptime(IEnumerable<EffectSpan> spans, IReadOnlyList<DebuffWindow> windows)
    {
        var byTarget = spans.ToLookup(s => s.Target);
        long covered = 0, window = 0;
        foreach (var w in windows)
        {
            if (w.To <= w.From) continue;
            window += w.To - w.From;
            covered += Covered(byTarget[w.Target], w.From, w.To);
        }
        return (covered, window);
    }

    /// <summary>The same uptime for each second from <paramref name="start"/> on, in percent (0 where no window is open).</summary>
    public static double[] UptimePerSecond(IEnumerable<EffectSpan> spans, IReadOnlyList<DebuffWindow> windows, long start, int seconds)
    {
        var byTarget = spans.ToLookup(s => s.Target);
        var series = new double[Math.Max(0, seconds)];
        for (var i = 0; i < series.Length; i++)
        {
            var a = start + i * 1000L;
            long covered = 0, window = 0;
            foreach (var w in windows)
            {
                var from = Math.Max(a, w.From);
                var to = Math.Min(a + 1000, w.To);
                if (to <= from) continue;
                window += to - from;
                covered += Covered(byTarget[w.Target], from, to);
            }
            series[i] = window > 0 ? 100.0 * covered / window : 0;
        }
        return series;
    }

    /// <summary>Milliseconds covered by <paramref name="spans"/> (overlaps counted once) inside [from, to).</summary>
    public static long Covered(IEnumerable<EffectSpan> spans, long from, long to)
    {
        if (to <= from) return 0;
        long total = 0, curS = 0, curE = 0;
        var open = false;
        foreach (var s in spans.Select(s => (S: Math.Max(s.Start, from), E: Math.Min(s.End, to))).Where(s => s.E > s.S)
                     .OrderBy(s => s.S))
        {
            if (open && s.S <= curE)
            {
                if (s.E > curE) curE = s.E;
                continue;
            }
            if (open) total += curE - curS;
            (curS, curE, open) = (s.S, s.E, true);
        }
        if (open) total += curE - curS;
        return total;
    }
}
