using DpsMeter.Protocol;

namespace DpsMeter.Meter;

/// <summary>How your damage numbers move: straight up in a stack, up in a stack that bends to the side, up in a stack
/// whose numbers move out to the left and right in turn (a V), or each thrown on its own arc like from a fountain.</summary>
public enum CombatMotion { Stack, Arc, Spread, Fountain }

/// <summary>What pops up (the module's options).</summary>
public readonly record struct CombatTextOptions(bool Heals, bool Taken, bool Ticks, bool Short, bool Icons,
    CombatMotion Motion = CombatMotion.Stack)
{
    public static CombatMotion MotionOf(string? name) => name switch
    {
        "arc" => CombatMotion.Arc,
        "spread" => CombatMotion.Spread,
        "fountain" => CombatMotion.Fountain,
        _ => CombatMotion.Stack,
    };
}

/// <summary>A hit added to a number: it flies out of it as a small "+15.2k" for a moment.</summary>
public readonly record struct CombatChip(long Amount, HitFlags Flags, double Born, int N)
{
    public const double Life = 0.7;
}

/// <summary>One number on screen: the hits of one skill within a moment, added up.</summary>
public sealed class CombatLine
{
    public PopKind Kind;
    public uint Skill;
    public long Amount;
    public int Hits;
    public bool Crit, Periodic, Miss;
    /// <summary>One of the user's biggest hits of late: rays and a flash when it comes (see <see cref="CombatTextState"/>).</summary>
    public bool Big;
    /// <summary>The small hits of a moment together (procs, small ticks): one dim number without an icon.</summary>
    public bool Small;
    public HitFlags Flags;
    /// <summary>How many of its hits were perfect, and double damage (the game's "Wucht").</summary>
    public int Perfects, Doubles;
    /// <summary>The hits added after the first, flying out of the number (the last few).</summary>
    public readonly List<CombatChip> Chips = new();
    /// <summary>Seconds on the overlay's clock: when it came, its last hit, its last added hit (-1: none), and from when
    /// it fades early (too many in its column).</summary>
    public double Born, Last, Pulse = -1, FadeFrom = double.MaxValue;
    /// <summary>When it became a big hit (the flash starts then).</summary>
    public double BigAt;
    /// <summary>Its middle above the bottom of its column, in pixels; it glides to where it belongs.</summary>
    public float Y;
    public bool Placed;
    /// <summary>Running number of the lines: which way it flies (fountain, V).</summary>
    public int Seq;
    /// <summary>Fountain: how far it moved out of the way of older numbers (eased in, the painter's).</summary>
    public float OffX, OffY;
}

/// <summary>The numbers on screen and how they move: new ones at the bottom of their column, the older ones above, every
/// one fading out a moment after its last hit.</summary>
public sealed class CombatTextState
{
    public const int MaxDamage = 5, MaxSide = 4;
    public const double FadeSeconds = 0.35;

    private readonly List<CombatLine> _lines = new();
    /// <summary>The user's last direct hits: what counts as a big one (critical hits are most of them for some classes,
    /// so the flash is for the biggest tenth only).</summary>
    private readonly Queue<long> _recent = new();
    private long[] _sorted = [];
    private int _sinceSort;

    public IReadOnlyList<CombatLine> Lines => _lines;

    /// <summary>A hit among the biggest tenth of the last 300 (and at least twice the middle one).</summary>
    private bool IsBig(long amount)
    {
        if (_sorted.Length < 4) return false;
        var median = _sorted[_sorted.Length / 2];
        // few hits yet: three times the middle one
        if (_sorted.Length < 30) return amount >= 3 * median;
        var p90 = _sorted[(int)(_sorted.Length * 0.9)];
        return amount >= p90 && amount >= 2 * median;
    }

    /// <summary>A hit below a fifth of the big ones: it goes into the line of small hits.</summary>
    private bool IsSmall(long amount) => _sorted.Length >= 30 && amount < _sorted[(int)(_sorted.Length * 0.9)] / 5;

    /// <summary>A hit from before (the preview): only for what counts as big and small.</summary>
    public void Warm(CombatPop p)
    {
        if (p.Kind == PopKind.Damage && !p.Periodic && (p.Flags & HitFlags.Miss) == 0 && p.Amount > 0) Note(p.Amount);
    }

    private void Note(long amount)
    {
        _recent.Enqueue(amount);
        if (_recent.Count > 300) _recent.Dequeue();
        if (++_sinceSort >= 10 || _sorted.Length < 30)
        {
            _sorted = _recent.OrderBy(a => a).ToArray();
            _sinceSort = 0;
        }
    }

    public bool Any => _lines.Count > 0;

    public void Clear() => _lines.Clear();

    /// <summary>How long a number stays after its last hit.</summary>
    public static double Hold(CombatLine l) => l.Big ? 1.7 : l.Crit ? 1.25 : l.Periodic ? 0.9 : l.Kind == PopKind.Damage ? 1.1 : 1.0;

    public void Add(CombatPop p, double now, CombatTextOptions o)
    {
        if (p.Kind == PopKind.Heal && !o.Heals || p.Kind == PopKind.Taken && !o.Taken || p.Periodic && !o.Ticks) return;
        var miss = (p.Flags & HitFlags.Miss) != 0;
        if (p.Amount <= 0 && !miss) return;
        if (p.Kind == PopKind.Heal && miss) return;
        var crit = !miss && (p.Flags & HitFlags.Crit) != 0;
        var big = p.Kind == PopKind.Damage && !p.Periodic && !miss && IsBig(p.Amount);
        var small = p.Kind == PopKind.Damage && !miss && IsSmall(p.Amount);
        if (p.Kind == PopKind.Damage && !p.Periodic && !miss) Note(p.Amount);
        if (small)
        {
            // all small hits of a moment in one dim line
            var bin = _lines.LastOrDefault(l => l.Small && now - l.Last < 0.8 && now - l.Born < 1.5 && l.FadeFrom > now);
            if (bin is not null)
            {
                bin.Amount += p.Amount;
                bin.Hits++;
                bin.Last = now;
                return;
            }
            Push(new CombatLine { Kind = PopKind.Damage, Amount = p.Amount, Hits = 1, Small = true, Born = now, Last = now }, now);
            return;
        }
        // the hits of one skill within a moment are one number (several hits of a skill, ticks of a second)
        var window = p.Periodic ? 1.1 : 0.4;
        var line = _lines.LastOrDefault(l => l.Kind == p.Kind && l.Skill == p.Skill && l.Periodic == p.Periodic && !l.Small &&
                                             l.Miss == miss && now - l.Last < window && now - l.Born < 1.6 && l.FadeFrom > now);
        if (line is not null)
        {
            var gap = now - line.Last;
            line.Amount += Math.Max(0, p.Amount);
            line.Hits++;
            line.Last = now;
            line.Pulse = now;
            line.Flags |= p.Flags;
            line.Crit |= crit;
            Count(line, p.Flags);
            // a skill whose hits come one by one (not all at once): each added hit flies out of the number
            if (!line.Periodic && gap >= 0.09)
            {
                line.Chips.Add(new CombatChip(p.Amount, p.Flags, now, line.Hits));
                if (line.Chips.Count > 4) line.Chips.RemoveAt(0);
            }
            if (big && !line.Big)
            {
                line.Big = true;
                line.BigAt = now;
            }
            return;
        }
        var added = new CombatLine
        {
            Kind = p.Kind, Skill = p.Skill, Amount = Math.Max(0, p.Amount), Hits = 1, Crit = crit, Periodic = p.Periodic, Miss = miss,
            Big = big, BigAt = now, Flags = p.Flags, Born = now, Last = now,
        };
        Count(added, p.Flags);
        Push(added, now);
    }

    private static void Count(CombatLine line, HitFlags flags)
    {
        if ((flags & HitFlags.Perfect) != 0) line.Perfects++;
        if ((flags & HitFlags.Double) != 0) line.Doubles++;
    }

    private int _seq;

    private void Push(CombatLine line, double now)
    {
        line.Seq = _seq++;
        _lines.Add(line);
        // too many in the column: the oldest go now (a big hit that just flashed stays a moment longer)
        var column = _lines.Where(l => l.Kind == line.Kind && l.FadeFrom > now).ToList();
        var max = line.Kind == PopKind.Damage ? MaxDamage : MaxSide;
        var over = column.Count - max;
        foreach (var old in column.Where(l => !(l.Big && now - l.BigAt < 0.6)).Take(Math.Max(0, over))) old.FadeFrom = now;
    }

    /// <summary>0..1: full until a moment after the last hit, then fading (quicker when newer ones pushed it out).</summary>
    public static double Alpha(CombatLine l, double now)
    {
        var natural = l.Last + Hold(l);
        var end = Math.Min(natural, l.FadeFrom);
        var length = l.FadeFrom < natural ? 0.18 : FadeSeconds;
        return now <= end ? 1 : Math.Max(0, 1 - (now - end) / length);
    }

    /// <summary>0 while shown, then up to 1 while fading.</summary>
    public static double Fading(CombatLine l, double now) => 1 - Alpha(l, now);

    /// <summary>The faded ones go, the others glide to their place: the newest at the bottom of its column, every older one
    /// pushed up so nothing overlaps, and the ones above <paramref name="limit"/> fade.</summary>
    public void Update(double now, double dt, Func<CombatLine, float> height, Func<CombatLine, double, float> drift, float limit)
    {
        _lines.RemoveAll(l => Alpha(l, now) <= 0);
        foreach (var l in _lines) l.Chips.RemoveAll(c => now - c.Born >= CombatChip.Life);
        var follow = (float)(1 - Math.Exp(-dt * 22));
        foreach (var kind in new[] { PopKind.Damage, PopKind.Heal, PopKind.Taken })
        {
            float y = 0;
            CombatLine? below = null;
            for (var i = _lines.Count - 1; i >= 0; i--)
            {
                var l = _lines[i];
                if (l.Kind != kind) continue;
                var h = height(l);
                var target = y + h / 2 + drift(l, now);
                if (!l.Placed)
                {
                    l.Y = target;
                    l.Placed = true;
                }
                else l.Y += (target - l.Y) * follow;
                // never into the one below it while gliding
                if (below is not null)
                {
                    var min = below.Y + (height(below) + h) / 2;
                    if (l.Y < min) l.Y = min;
                }
                if (l.Y + h / 2 > limit) l.FadeFrom = Math.Min(l.FadeFrom, now);
                below = l;
                y += h;
            }
        }
    }
}
