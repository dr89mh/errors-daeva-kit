using DpsMeter.Protocol;

namespace DpsMeter.Meter;

/// <summary>What a view shows. The first three have skill tables; <see cref="Buffs"/> are the buffs and debuffs a player
/// gave, <see cref="BuffsReceived"/> the ones a player had, <see cref="Debuffs"/> how long a player's debuffs were on the
/// boss. New modes go at the end (the tabs keep their numbers).</summary>
public enum Mode { Damage, Healing, Taken, Buffs, BuffsReceived, Rotation, Deaths, Debuffs }

/// <summary>A cast of a player: milliseconds since the fight began and the skill. <see cref="Auto"/>: the game set it off
/// without a key press (a mantra pulsing every second, a passive, a proc, the follow-up hit of a skill).</summary>
public readonly record struct CastMark(int Ms, uint Skill, bool Auto = false);

/// <summary>An enemy hit on a player (for the analysis: which mechanics hit whom).</summary>
public readonly record struct TakenHit(int Ms, uint Victim, uint Actor, uint Skill, long Amount);

/// <summary>A line of a death recap: what happened to the player shortly before; <see cref="BeforeMs"/> counts back from
/// the death, <see cref="HpAfter"/> is the HP the game sent right after it (-1: none).</summary>
public sealed record RecapLine(int BeforeMs, string Source, uint Skill, long Amount, bool Heal, HitFlags Flags, long HpAfter)
{
    /// <summary>The player behind the action (0: an NPC): the name is looked up when shown, so that the streamer mode and
    /// anonymous images never show a stored real name.</summary>
    public uint Player { get; init; }
    public int PlayerClass { get; init; }
}

/// <summary>A player's death with the last seconds before it.</summary>
public sealed class DeathRecord(uint entity, long timeMs, int fightMs)
{
    public uint Entity { get; } = entity;
    public long TimeMs { get; } = timeMs;
    /// <summary>Milliseconds since the fight began.</summary>
    public int FightMs { get; } = fightMs;
    /// <summary>The skill of the killing blow (0: unknown) and who dealt it.</summary>
    public uint Skill;
    public string Source = "";
    /// <summary>The player behind the killing blow (0: an NPC), see <see cref="RecapLine.Player"/>.</summary>
    public uint SourcePlayer;
    public int SourceClass;
    public long KillingBlow;
    /// <summary>Highest HP the game sent for the player (0: none).</summary>
    public long MaxHp;
    public readonly List<RecapLine> Lines = new();
}

/// <summary>Totals of one skill (a class skill family, or one exact code) of one combatant, direct hits and ticks apart.</summary>
public sealed class SkillStats(uint code, bool periodic)
{
    public uint Code { get; } = code;
    public bool Periodic { get; } = periodic;
    public long Total;
    public long Max;
    public long Min = long.MaxValue;
    public int Hits, Crits, Back, Front, Perfect, Double, Multi, Misses, Blocks, Parries;

    public void Add(long amount, HitFlags f)
    {
        if ((f & HitFlags.Miss) != 0)
        {
            Misses++;
            return;
        }
        Total += amount;
        Hits++;
        if (amount > Max) Max = amount;
        if (amount < Min) Min = amount;
        if ((f & HitFlags.Crit) != 0) Crits++;
        if ((f & HitFlags.Back) != 0) Back++;
        if ((f & HitFlags.Front) != 0) Front++;
        if ((f & HitFlags.Perfect) != 0) Perfect++;
        if ((f & HitFlags.Double) != 0) Double++;
        if ((f & HitFlags.Multi) != 0) Multi++;
        if ((f & HitFlags.Block) != 0) Blocks++;
        if ((f & HitFlags.Parry) != 0) Parries++;
    }

    public void Merge(SkillStats o)
    {
        Total += o.Total;
        Max = Math.Max(Max, o.Max);
        Min = Math.Min(Min, o.Min);
        Hits += o.Hits;
        Crits += o.Crits;
        Back += o.Back;
        Front += o.Front;
        Perfect += o.Perfect;
        Double += o.Double;
        Multi += o.Multi;
        Misses += o.Misses;
        Blocks += o.Blocks;
        Parries += o.Parries;
    }
}

/// <summary>One player of a fight (summons included).</summary>
public sealed class Combatant(uint entity)
{
    public uint Entity { get; } = entity;
    public string? Name;
    public int Class;
    public bool IsSelf;
    public long Damage, Healing, Taken;
    public int Deaths;
    public readonly Dictionary<(uint, bool), SkillStats> Dealt = new();
    public readonly Dictionary<(uint, bool), SkillStats> Healed = new();
    public readonly Dictionary<(uint, bool), SkillStats> Received = new();
    /// <summary>Amount per second of the fight, by mode (damage, healing, taken).</summary>
    public readonly List<long>[] PerSecond = [new(), new(), new()];
    /// <summary>Damage of the party dealt under this player's party buffs or debuffs (each hit once).</summary>
    public long Support;
    public readonly List<long> SupportPerSecond = new();
    /// <summary>Own damage dealt under at least one buff of another player.</summary>
    public long Buffed;
    /// <summary>Buffs and debuffs this player gave, by effect and kind.</summary>
    public readonly Dictionary<(uint Buff, EffectKind Kind), EffectStats> Given = new();
    /// <summary>Buffs and debuffs this player had, by effect and the player behind it (0: an enemy).</summary>
    public readonly Dictionary<(uint Buff, uint Caster), EffectStats> Got = new();
    /// <summary>Every skill use (cast frame) in the fight, in order.</summary>
    public readonly List<CastMark> Casts = new();
    /// <summary>Damage on each enemy (by entity): the part of a boss's HP (loot needs 5 % of it).</summary>
    public readonly Dictionary<uint, long> OnEnemy = new();

    public void AddOn(uint enemy, long amount)
    {
        if (amount > 0) OnEnemy[enemy] = OnEnemy.GetValueOrDefault(enemy) + amount;
    }

    /// <summary>Takes over everything of <paramref name="o"/> (a summon that was taken for a player).</summary>
    public void Absorb(Combatant o)
    {
        foreach (var (enemy, amount) in o.OnEnemy) AddOn(enemy, amount);
        Damage += o.Damage;
        Healing += o.Healing;
        Taken += o.Taken;
        Deaths += o.Deaths;
        for (var k = 0; k < 3; k++)
        {
            var dst = Table((Mode)k);
            foreach (var (key, s) in o.Table((Mode)k))
            {
                if (!dst.TryGetValue(key, out var d)) dst[key] = d = new SkillStats(s.Code, s.Periodic);
                d.Merge(s);
            }
            AddSeries(PerSecond[k], o.PerSecond[k], 0);
        }
        Support += o.Support;
        Buffed += o.Buffed;
        AddSeries(SupportPerSecond, o.SupportPerSecond, 0);
        MergeEffects(o, keepCaster: true);
        if (o.Casts.Count > 0)
        {
            Casts.AddRange(o.Casts);
            Casts.Sort((a, b) => a.Ms.CompareTo(b.Ms));
        }
    }

    /// <summary>Adds the buff tables of <paramref name="o"/>; <paramref name="keepCaster"/> false folds the givers of
    /// received effects together (their entity ids mean nothing across fights).</summary>
    public void MergeEffects(Combatant o, bool keepCaster)
    {
        foreach (var (key, s) in o.Given)
        {
            if (!Given.TryGetValue(key, out var d)) Given[key] = d = new EffectStats(s.Buff, s.Kind);
            d.Merge(s);
        }
        foreach (var (key, s) in o.Got)
        {
            var k = keepCaster ? key : (key.Buff, 0u);
            if (!Got.TryGetValue(k, out var d)) Got[k] = d = new EffectStats(s.Buff, s.Kind);
            d.Merge(s);
        }
    }

    public static void AddSeries(List<long> into, List<long> from, int at)
    {
        while (into.Count < at + from.Count) into.Add(0);
        for (var i = 0; i < from.Count; i++) into[at + i] += from[i];
    }

    public EffectStats GivenOf(uint buff, EffectKind kind)
    {
        if (!Given.TryGetValue((buff, kind), out var s)) Given[(buff, kind)] = s = new EffectStats(buff, kind);
        return s;
    }

    public EffectStats GotOf(uint buff, uint caster, EffectKind kind)
    {
        if (!Got.TryGetValue((buff, caster), out var s)) Got[(buff, caster)] = s = new EffectStats(buff, kind);
        return s;
    }

    public void AddSupport(long amount, int second)
    {
        Support += amount;
        while (SupportPerSecond.Count <= second) SupportPerSecond.Add(0);
        SupportPerSecond[second] += amount;
    }

    public long Value(Mode m) => m switch
    {
        Mode.Damage => Damage,
        Mode.Healing => Healing,
        Mode.Taken => Taken,
        Mode.Buffs => Support,
        _ => Damage,
    };

    /// <summary>The skill table of a mode (the buff modes have none: damage).</summary>
    public Dictionary<(uint, bool), SkillStats> Table(Mode m) => m switch
    {
        Mode.Healing => Healed,
        Mode.Taken => Received,
        _ => Dealt,
    };

    /// <summary>The per-second series of a mode.</summary>
    public List<long> Series(Mode m) => m switch
    {
        Mode.Healing => PerSecond[1],
        Mode.Taken => PerSecond[2],
        Mode.Buffs => SupportPerSecond,
        _ => PerSecond[0],
    };

    public void Add(Mode m, uint skill, long amount, HitFlags f, int second)
    {
        var key = (m == Mode.Taken ? skill : Skills.Family(skill), (f & (HitFlags.Tick | HitFlags.HealTick)) != 0);
        var table = Table(m);
        if (!table.TryGetValue(key, out var s)) table[key] = s = new SkillStats(key.Item1, key.Item2);
        s.Add(amount, f);
        if (amount <= 0) return;
        switch (m)
        {
            case Mode.Damage: Damage += amount; break;
            case Mode.Healing: Healing += amount; break;
            default: Taken += amount; break;
        }
        var series = PerSecond[(int)m];
        while (series.Count <= second) series.Add(0);
        series[second] += amount;
    }
}

/// <summary>An enemy of a fight.</summary>
public sealed class Enemy(uint entity)
{
    public uint Entity { get; } = entity;
    public uint Code;
    public string? Name;
    public bool Boss;
    public long MaxHp;
    public long Hp = -1;
    /// <summary>Damage the counted players dealt to it.</summary>
    public long Damage;
    public bool Dead;
    /// <summary>An enemy player (PvP).</summary>
    public bool Player;
    public long FirstMs;
    public long LastMs;
    public long DiedMs;
    /// <summary>Damage on it per second of the fight (time to kill).</summary>
    public readonly List<long> PerSecond = new();
}

/// <summary>One fight: from the first counted hit to the last; ends when every enemy is dead or it goes quiet.</summary>
public sealed class Fight(int id, long startMs, uint zone)
{
    public int Id { get; } = id;
    public long StartMs { get; } = startMs;
    public uint Zone { get; } = zone;
    public long LastMs = startMs;
    public long LastKillMs;
    /// <summary>The main boss went back to full HP after deaths (a wipe): the fight is over unless the boss still dies
    /// (0 = no reset). The clock stops at the last hit; the next hit starts the next pull.</summary>
    public long ResetMs;
    /// <summary>Started less than a minute after a wipe: without a real pull (a player still alive hitting the boss once
    /// more) it is dropped when it ends.</summary>
    public bool AfterWipe;
    public bool Active = true;
    /// <summary>DPS test on a dummy: its fixed length in seconds (0 = a normal fight).</summary>
    public int TestSeconds;
    public long TestEndMs => StartMs + TestSeconds * 1000L;
    public readonly Dictionary<uint, Combatant> Players = new();
    /// <summary>Players that so far only gave or had buffs: kept apart, so that they do not change who is counted (open
    /// world) or whose a summon is; they move to <see cref="Players"/> as soon as they count.</summary>
    public readonly Dictionary<uint, Combatant> Supporters = new();

    public IEnumerable<Combatant> Everyone => Players.Values.Concat(Supporters.Values);

    public Combatant? Find(uint entity) => Players.GetValueOrDefault(entity) ?? Supporters.GetValueOrDefault(entity);
    public readonly Dictionary<uint, Enemy> Enemies = new();
    /// <summary>Buffs and debuffs of the fight (counted players and their enemies).</summary>
    public readonly List<EffectSpan> Effects = new();
    /// <summary>Deaths of counted players, in order.</summary>
    public readonly List<DeathRecord> DeathLog = new();
    /// <summary>Enemy hits on counted players, in order.</summary>
    public readonly List<TakenHit> TakenLog = new();

    public long EndMs(long now) => StartMs + DurationMs(now);

    public bool HasBoss => Enemies.Values.Any(e => e.Boss);

    public long DurationMs(long now)
    {
        var ms = Math.Max(1000, (Active && ResetMs == 0 ? Math.Max(now, LastMs) : LastMs) - StartMs);
        return TestSeconds > 0 ? Math.Min(ms, TestSeconds * 1000L) : ms;
    }

    public int Second(long t) => (int)Math.Clamp((t - StartMs) / 1000, 0, 36_000);

    public string Title(string fallback)
    {
        var bosses = Enemies.Values.Where(e => e.Boss && e.Name is not null).OrderByDescending(e => e.Damage)
            .Select(e => e.Name!).Distinct().ToList();
        if (bosses.Count > 0) return string.Join(" / ", bosses.Take(2)) + (bosses.Count > 2 ? " …" : "");
        var named = Enemies.Values.Where(e => e.Name is not null && e.Damage > 0).OrderByDescending(e => e.Damage).ToList();
        if (named.Count == 0) return fallback;
        var others = named.Select(e => e.Name).Distinct().Count() - 1;
        return named[0].Name + (others > 0 ? $" +{others}" : "");
    }
}
