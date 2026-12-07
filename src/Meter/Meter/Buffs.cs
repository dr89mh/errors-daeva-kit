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
    public uint Code => Buff / 10;

    public bool Periodic => false;
}

public static class Spans
{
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
