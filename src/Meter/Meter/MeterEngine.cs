using CubeRadar.Core.Protocol;
using DpsMeter.Protocol;

namespace DpsMeter.Meter;

public sealed record FightInfo(int Id, string Title, string Zone, long StartMs, long DurationMs, bool Active, bool Boss,
    long Damage, double? BossHp, int Players, BossView? BossBar)
{
    /// <summary>NPC code of the boss (0: no boss), for records and history.</summary>
    public uint BossCode { get; init; }
    /// <summary>DPS test on a dummy: its length in seconds (0 = a normal fight).</summary>
    public int TestSeconds { get; init; }
    public uint ZoneId { get; init; }
}

/// <summary>What a hit was for the user: own damage (with summons), an own heal, or damage the user took.</summary>
public enum PopKind : byte { Damage, Heal, Taken }

/// <summary>A hit of the user as it happens, for the damage numbers on screen (<see cref="MeterEngine.Popped"/>).</summary>
public readonly record struct CombatPop(long TimeMs, PopKind Kind, uint Skill, long Amount, HitFlags Flags)
{
    public bool Periodic => (Flags & (HitFlags.Tick | HitFlags.HealTick)) != 0;
}

/// <summary>A dungeon or raid run: since entering the zone, with the time of every boss kill.</summary>
public sealed record RunView(uint Zone, string ZoneName, long StartMs, long ElapsedMs, int BossesKilled, int BossesTotal,
    IReadOnlyList<RunSplit> Splits, int Wipes);

/// <summary>A boss of a run: killed this long after entering (-1: not yet), after so many pulls.</summary>
public sealed record RunSplit(string Boss, uint Code, long AtMs, long FightMs, int Pulls);

/// <summary>A boss fight for the history (real names, never the streamer aliases).</summary>
public sealed record FightSummary(long StartMs, uint Zone, string ZoneName, uint BossCode, string Boss, bool Kill, long DurationMs,
    double HpLeft, long PartyDamage, IReadOnlyList<PlayerSummary> Players);

public sealed record PlayerSummary(string Name, int Class, bool Self, long Damage, long Healing, long Taken, int Deaths, long Support);

/// <summary>A finished run for the history.</summary>
public sealed record RunSummary(long StartMs, uint Zone, string ZoneName, long DurationMs, int BossesKilled, int BossesTotal,
    int Wipes, IReadOnlyList<RunSplit> Splits)
{
    public bool Complete => BossesTotal > 0 && BossesKilled >= BossesTotal;
}

/// <summary>A death for the views: the killing blow and the lines before it.</summary>
public sealed record DeathView(int FightMs, uint Entity, string Player, int Class, uint Skill, string SkillName, string Source,
    long KillingBlow, long MaxHp, bool Avoidable, string? Tip, IReadOnlyList<RecapRow> Lines);

/// <summary>A row of the death tab: a death (<see cref="Header"/>) or one of the hits and heals before it.</summary>
public sealed record RecapRow(uint Code, string Name, bool Header, int BeforeMs, string Source, long Amount, bool Heal, long Hp,
    long MaxHp, HitFlags Flags) : IDetailRow
{
    public bool Periodic => (Flags & (HitFlags.Tick | HitFlags.HealTick)) != 0;
    public double Share => 0;
}

/// <summary>A skill of the rotation tab: how often and how regularly it was used.</summary>
public sealed record CastRow(uint Code, string Name, int Casts, double PerMinute, double AvgGapS, int FirstMs, long Damage,
    double Share) : IDetailRow
{
    public bool Periodic => false;
}

/// <summary>The boss of a fight: HP left and, while the fight runs, the time the party needs at its current damage on it
/// (<see cref="KillSeconds"/>, null when unknown or nobody hits it).</summary>
public sealed record BossView(string Name, long Hp, long MaxHp, double Fraction, bool Dead, double? KillSeconds, double RecentDps)
{
    /// <summary>Enrage timer of the boss in seconds of the fight (<see cref="EnrageTimers"/>), null = unknown.</summary>
    public int? EnrageSeconds { get; init; }
    /// <summary>Seconds since the fight began (the time in the meter title).</summary>
    public double ElapsedSeconds { get; init; }
    /// <summary>Damage on the boss per second over the last <see cref="MeterEngine.NowSeconds"/> s (NaN: fight over).</summary>
    public double NowDps { get; init; } = double.NaN;
}

public sealed record RowView(uint Entity, string Name, int Class, bool IsSelf, long Value, double PerSec, double Share, int Deaths)
{
    /// <summary>Combat power, 0 = unknown.</summary>
    public long Power { get; init; }
    /// <summary>The player's server, 0 = unknown.</summary>
    public ushort Server { get; init; }
    /// <summary>Damage tab of a boss fight: damage on the boss against the boss's max HP (loot needs 5 %); NaN otherwise.</summary>
    public double BossShare { get; init; } = double.NaN;
    /// <summary>Damage tab of a running fight: damage per second over the last <see cref="MeterEngine.NowSeconds"/> s.</summary>
    public double Now { get; init; } = double.NaN;
}

public sealed record FightView(FightInfo Info, Mode Mode, IReadOnlyList<RowView> Rows, long Total, double PerSec);

public sealed record SkillRow(uint Code, string Name, bool Periodic, long Total, double Share, double PerSec, int Hits,
    int Crits, int Back, int Front, int Perfect, int Double, int Multi, int Misses, int Blocks, int Parries, long Max, long Min)
    : IDetailRow
{
    public double Avg => Hits == 0 ? 0 : Total / (double)Hits;
    public int Attempts => Hits + Misses;
    public double Rate(int n) => Hits == 0 ? 0 : n / (double)Hits;
}

/// <summary>Details of one player. Buff modes: <see cref="Effects"/> instead of <see cref="Skills"/>; for
/// <see cref="Mode.Buffs"/> Total / Share are the party damage under the player's buffs and debuffs, for
/// <see cref="Mode.BuffsReceived"/> the own damage and the part of it under other players' buffs.</summary>
public sealed record DetailView(FightInfo Fight, Mode Mode, uint Entity, string Name, int Class, bool IsSelf, long Total,
    double PerSec, double Share, long Damage, long Healing, long Taken, int Deaths, SkillRow Sum, IReadOnlyList<SkillRow> Skills,
    double[] Series, IReadOnlyList<RowView> Ranking, IReadOnlyList<EffectRow> Effects, long PartyDamage, long Support, long Buffed)
{
    /// <summary>Rotation tab: every cast, and the skills by casts.</summary>
    public IReadOnlyList<CastMark> Casts { get; init; } = [];
    public IReadOnlyList<CastRow> CastRows { get; init; } = [];
    /// <summary>Combat power, 0 = unknown.</summary>
    public long Power { get; init; }
    /// <summary>The player's server, 0 = unknown.</summary>
    public ushort Server { get; init; }
    /// <summary>Death tab: the player's deaths, and their lines for the table.</summary>
    public IReadOnlyList<DeathView> DeathList { get; init; } = [];
    public IReadOnlyList<RecapRow> RecapRows { get; init; } = [];
    /// <summary>Milliseconds since the fight began at which the player died (rotation and chart markers).</summary>
    public IReadOnlyList<int> DeathMarks { get; init; } = [];
}

/// <summary>
/// Game events in, fights out. Counted are the user (with summons) always, every player inside an instance (dungeon or
/// raid: the party), and in the open world other players only on enemies the user's fight already has.
/// A fight starts with the first counted hit (dealt or taken), a boss always gets a fight of its own, and it ends a few
/// seconds after its enemies (or its bosses) are dead, or when it goes quiet. Thread-safe: capture thread writes, UI reads.
/// </summary>
public sealed class MeterEngine(GameData data)
{
    /// <summary>View ids: the running (or last) fight, and all fights since the reset together.</summary>
    public const int Follow = 0, Total = -1;

    private readonly object _gate = new();
    private readonly Entities _e = new();
    private readonly List<Fight> _fights = new();
    private readonly Dictionary<uint, long> _dead = new();
    private Fight? _cur;
    private int _nextId = 1;
    private long _now;

    /// <summary>A buff or debuff that is up now; <see cref="Span"/> is its stretch in <see cref="Fight"/>.</summary>
    private sealed class ActiveEffect
    {
        public uint Caster;
        public EffectKind Kind;
        public long End;
        public Fight? Fight;
        public EffectSpan? Span;
    }

    /// <summary>Buffs and debuffs that are up, by holder and effect id (kept across fights: a buff from before the pull
    /// counts from the first hit on).</summary>
    private readonly Dictionary<uint, Dictionary<uint, ActiveEffect>> _effects = new();
    /// <summary>The server's clock, for the end of a buff in server time (<see cref="BuffEvent.Expiry"/>).</summary>
    private readonly ServerClock _clock = new();
    private readonly HashSet<uint> _covered = new();

    /// <summary>What happened to a player lately (hits, heals, HP), for the death recap.</summary>
    private readonly record struct Recent(long T, uint Actor, uint Skill, long Amount, byte Kind, HitFlags Flags)
    {
        public const byte Hit = 0, Heal = 1, Hp = 2;
    }

    private readonly Dictionary<uint, List<Recent>> _recent = new();
    private readonly Dictionary<uint, long> _maxHp = new();
    /// <summary>The last HP the game sent per player (it sends nothing while the HP stays the same).</summary>
    private readonly Dictionary<uint, long> _lastHp = new();
    private readonly List<(long T, uint Actor, uint Skill, bool Auto)> _preCasts = new();

    /// <summary>A death recap covers this long before the death.</summary>
    public const int RecapMs = 10_000;

    private sealed class Run(uint zone, long startMs)
    {
        public uint Zone { get; } = zone;
        public long StartMs { get; } = startMs;
        public readonly List<RunSplit> Splits = new();
        public readonly Dictionary<string, int> Pulls = new();
        public int Wipes;
        public long LastKillMs;
    }

    private Run? _run;

    /// <summary>A boss fight ended (raised on the capture thread, inside the engine lock: keep it short).</summary>
    public event Action<FightSummary>? FightEnded;

    /// <summary>A run with at least one boss kill ended (zone left).</summary>
    public event Action<RunSummary>? RunFinished;

    /// <summary>Every hit of the user (damage and heals, summons included) and every hit the user takes, as it comes in.
    /// Raised on the capture thread inside the engine's lock: handlers only take a note.</summary>
    public event Action<CombatPop>? Popped;

    private void Pop(PopKind kind, HitEvent h)
    {
        if (Popped is { } popped) popped(new CombatPop(h.TimeMs, kind, h.Skill, h.Amount, h.Flags));
    }

    private bool IsMe(uint entity) => entity != 0 && entity == _e.Self;

    /// <summary>Streamer mode: other players appear as class and number, the user as "You".</summary>
    public bool Streamer { get; set; }

    private readonly Dictionary<string, (int Class, int N)> _aliases = new();
    private readonly Dictionary<int, int> _aliasCount = new();

    /// <summary>Time to kill: the damage on the boss over this many seconds (0: since the pull). Checked with
    /// <c>report --ttk</c> against 15 boss kills: 20 s is far too jumpy (phases, adds), 90..180 s and the whole fight are
    /// about equal (mean error ~28 % of the time left), 120 s was a bit better.</summary>
    public int KillWindowSeconds { get; set; } = 120;

    /// <summary>"Current DPS": the damage of the last this many seconds.</summary>
    public const int NowSeconds = 5;

    /// <summary>Loot: a player needs damage on the boss of at least this part of its max HP.</summary>
    public const double LootShare = 0.05;

    /// <summary>A fight without bosses ends after this long without a counted hit.</summary>
    public long QuietMs { get; set; } = 8_000;

    /// <summary>A boss fight ends after this long without a counted hit (a wipe; phases without damage stay one fight).</summary>
    public long BossQuietMs { get; set; } = 25_000;

    /// <summary>After the last enemy (or boss) died the fight ends this much later unless the next pull comes first.</summary>
    public long KillGraceMs { get; set; } = 3_000;

    /// <summary>A wipe: the main boss goes back to full HP right after the party died (seen in every wipe of the raid
    /// captures, the last death 0..20 s before). Without a death within this time it is a scripted boss (a quest boss
    /// went from 0.3 % to full and died 8 s later), not a wipe.</summary>
    public const long ResetDeathMs = 120_000;

    /// <summary>After a boss reset the fight ends this much later unless the boss still dies (the clock stops at once).</summary>
    public long ResetGraceMs { get; set; } = 15_000;

    /// <summary>A hit this soon after a boss reset means the fight goes on (a boss that refills its HP in a phase); a
    /// later one is the next pull and starts a new fight (in the raid captures the next pull came 30 s or more after
    /// the reset: respawn and the way back).</summary>
    public const long ResetHitMs = 8_000;

    /// <summary>Hits this soon after a boss reset were cast before it: they still count for the wiped pull (seen 50..150 ms
    /// after the reset).</summary>
    public const long InFlightMs = 1_000;

    /// <summary>For this long after a wipe the monsters' hits start no fight (only the players' damage does).</summary>
    public const long AfterWipeMs = 60_000;

    /// <summary>The last boss reset (0: none since the zone was entered).</summary>
    private long _resetMs;

    /// <summary>Diagnosis (wipeprobe): the reset decisions.</summary>
    internal Action<long, string>? ResetTrace;

    /// <summary>Fights without a boss that are kept; boss fights: <see cref="MaxBossFights"/>.</summary>
    public int MaxFights { get; set; } = 60;

    public int MaxBossFights { get; set; } = 200;

    /// <summary>Diagnostic counters (amounts per decision), for the text report.</summary>
    public Dictionary<string, long> Counters { get; } = new();

    /// <summary>Counters also per skill and actor (report).</summary>
    public bool Detailed { get; set; }

    private HitEvent? _hit;

    private void Count(string key, long amount)
    {
        if (Detailed && _hit is { } h && !key.StartsWith("counted"))
        {
            var k = $"{key} · {data.SkillName(h.Skill) ?? "?"} [{h.Skill}] actor {h.Actor}{(_e.IsSummon(h.Actor) ? "s" : "")}";
            Counters[k] = Counters.GetValueOrDefault(k) + amount;
        }
        Counters[key] = Counters.GetValueOrDefault(key) + amount;
        Counters[key + " #"] = Counters.GetValueOrDefault(key + " #") + 1;
    }

    public uint Zone { get { lock (_gate) return _e.Zone; } }

    /// <summary>The raid analysis over the finished fights (one boss, or all with null).</summary>
    public RaidReport Analyze(string? boss, IDpsBenchmarks? global = null)
    {
        lock (_gate) return RaidAnalysis.Analyze(this, _fights.Where(f => !f.Active).ToList(), boss, global);
    }

    /// <summary>The kills of the finished fights for the worldwide comparison: boss code, class and combat power of every
    /// player who dealt damage (what <see cref="IDpsBenchmarks"/> needs).</summary>
    public List<(uint Boss, int Class, long Power)> KillsForBenchmarks()
    {
        lock (_gate)
            return _fights.Where(f => !f.Active && RaidAnalysis.IsPull(f))
                .Select(f => (f, boss: f.Enemies.Values.Where(e => e.Boss && e.MaxHp > 0).MaxBy(e => e.Damage)))
                .Where(x => x.boss is { Dead: true, Code: > 0 })
                .SelectMany(x => x.f.Players.Values.Where(c => c.Damage > 0).Select(c => (x.boss!.Code, ClassOfPlayer(c), _e.Power(c.Entity))))
                .Distinct().ToList();
    }

    /// <summary>The next of several recordings read into this engine begins: the fight that ran is over, and the entities
    /// of the last recording mean nothing any more (the game reuses their numbers after the gap between the files).</summary>
    /// <summary>The heartbeat (<c>00 36</c>): the server's time, to place buff ends the server sends in its own clock.</summary>
    public void OnServerTime(long serverMs, long captureMs)
    {
        lock (_gate) _clock.OnHeartbeat(serverMs, captureMs);
    }

    public void NewRecording()
    {
        lock (_gate)
        {
            End();
            _e.Forget();
            _dead.Clear();
            _effects.Clear();
            _clock.Reset();
            _recent.Clear();
            _lastHp.Clear();
            _preCasts.Clear();
            _party.Clear();
            _resetMs = 0;
        }
    }

    /// <summary>Combat power of a player of a fight, 0 unknown.</summary>
    public long PowerOf(Combatant c) => _e.Power(c.Entity);

    /// <summary>The bosses of the finished fights with their pulls, most pulls first.</summary>
    public List<(string Boss, int Pulls)> AnalysisBosses()
    {
        lock (_gate)
            return _fights.Where(RaidAnalysis.IsPull).GroupBy(RaidAnalysis.BossName).Where(g => g.Key.Length > 0)
                .Select(g => (g.Key, g.Count())).OrderByDescending(x => x.Item2).ToList();
    }

    /// <summary>Names the game told this run (for the name cache of the next start).</summary>
    public List<(uint Entity, string Name, int Class, long Power, ushort Server)> NamedPlayers()
    {
        lock (_gate) return _e.NamedPlayers().ToList();
    }

    /// <summary>Names from the cache: used only for a player without a name of the same class.</summary>
    public void PreloadNames(IEnumerable<(uint Entity, string Name, int Class, long Power, ushort Server)> names)
    {
        lock (_gate)
            foreach (var (entity, name, cls, power, server) in names) _e.Preload(entity, name, cls, power, server);
    }

    public bool SelfKnown { get { lock (_gate) return _e.Self != 0; } }

    /// <summary>The entity table, for diagnosis commands only (not thread-safe).</summary>
    internal Entities EntityTable => _e;

    public bool InFight { get { lock (_gate) return _cur is { Active: true }; } }

    public void OnEvent(GameEvent ev)
    {
        lock (_gate)
        {
            if (ev.TimeMs > _now) _now = ev.TimeMs;
            switch (ev)
            {
                case ZoneEvent z when z.Zone != _e.Zone:
                    End();
                    FinishRun();
                    _e.SetZone(z.Zone);
                    _dead.Clear();
                    _effects.Clear();
                    _recent.Clear();
                    _lastHp.Clear();
                    _preCasts.Clear();
                    _party.Clear();
                    _resetMs = 0;
                    if (GameData.IsInstance(z.Zone)) _run = new Run(z.Zone, z.TimeMs);
                    break;
                case SelfEvent s:
                    _e.SetSelf(s.Entity);
                    break;
                case PlayerEvent p:
                    _e.Named(p.Entity, p.Name, p.Faction, p.Server, ClassInfo.FromRecord(p.PcId, p.Faction));
                    break;
                case PowerEvent pw:
                    _e.SetPower(pw.Entity, pw.Power);
                    break;
                case SpawnEvent s:
                    _e.Spawned(s);
                    _dead.Remove(s.Entity);
                    MergeSummon(s.Entity);
                    break;
                case CastEvent c:
                    _e.Cast(c);
                    RecordCast(c);
                    // Insignia Explosion uses up all Insignia without an end frame
                    if (ClassEffects.UsedUpBy(c.Skill, c.Auto) is { } used && _effects.TryGetValue(c.Actor, out var held) &&
                        held.Remove(used, out var spent)) Cut(spent, c.TimeMs);
                    break;
                case HpEvent h:
                    _e.Hp(h.Entity, h.Hp);
                    if (_e.IsPlayer(h.Entity))
                    {
                        Remember(h.Entity, new Recent(h.TimeMs, 0, 0, h.Hp, Recent.Hp, HitFlags.None));
                        _lastHp[h.Entity] = h.Hp;
                        var max = Math.Max(h.MaxHp, h.Hp);
                        if (max > _maxHp.GetValueOrDefault(h.Entity)) _maxHp[h.Entity] = max;
                    }
                    if (_cur is not null && _cur.Enemies.TryGetValue(h.Entity, out var en))
                    {
                        if (IsReset(_cur, en, h)) BossReset(_cur, en, h.TimeMs);
                        // a wiped boss keeps the HP it had (the meter shows how far the pull got)
                        else if (_cur.ResetMs == 0) en.Hp = h.Hp;
                    }
                    break;
                case KillEvent k:
                    Kill(k);
                    break;
                case HitEvent h:
                    Hit(h);
                    break;
                case BuffEvent b:
                    Buff(b);
                    break;
                case BuffEndEvent x:
                    if (_effects.TryGetValue(x.Target, out var on) && on.Remove(x.Buff, out var gone)) Cut(gone, x.TimeMs);
                    break;
                case MemberEvent m when m.Entity != _e.Self && _e.NpcOf(m.Entity) is null:
                    _party[m.Entity] = (m.TimeMs, m.Force);
                    _maxHp[m.Entity] = Math.Max(_maxHp.GetValueOrDefault(m.Entity), m.HpMax);
                    // the HP of the other members comes only here (the death recap shows it after every line)
                    Remember(m.Entity, new Recent(m.TimeMs, 0, 0, m.Hp, Recent.Hp, HitFlags.None));
                    _lastHp[m.Entity] = m.Hp;
                    break;
            }
            CheckEnd(_now);
        }
    }

    /// <summary>Clock tick without packets (live: wall clock), ends a fight that went quiet.</summary>
    public void Tick(long nowMs)
    {
        lock (_gate)
        {
            if (nowMs > _now) _now = nowMs;
            CheckEnd(_now);
        }
    }

    /// <summary>Forget every fight (the entities stay known).</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _cur = null;
            _fights.Clear();
        }
    }

    /// <summary>End the running fight now (the next hit starts a new one).</summary>
    public void Split()
    {
        lock (_gate) End();
    }

    private int _testArmed;

    /// <summary>A DPS test waiting for the user's first hit: its length in seconds, 0 = none.</summary>
    public int TestArmed { get { lock (_gate) return _testArmed; } }

    /// <summary>A finished DPS test: fight id, length in seconds, the user's class, DPS and combat power (0 unknown).</summary>
    public event Action<int, int, int, double, long>? TestFinished;

    /// <summary>
    /// DPS test on a dummy: ends the running fight; the user's next hit starts a fight of exactly
    /// <paramref name="seconds"/> seconds that counts only the user's damage (with the summons) and does not end
    /// when the user pauses. 0 cancels a waiting or running test.
    /// </summary>
    public void StartTest(int seconds)
    {
        lock (_gate)
        {
            End();
            _testArmed = Math.Max(0, seconds);
        }
    }

    private void FinishTest(Fight f)
    {
        if (!f.Active) return;
        f.LastMs = f.TestEndMs;
        End();
        if (f.Players.TryGetValue(_e.Self, out var me) && me.Damage > 0)
            TestFinished?.Invoke(f.Id, f.TestSeconds, ClassOf(me), me.Damage / (double)f.TestSeconds, _e.Power(_e.Self));
    }

    // ----- events -------------------------------------------------------------------------------------------------

    private void Kill(KillEvent k)
    {
        if (k.Killer != 0 && k.KillerName is { } name) _e.Named(k.Killer, name, PlayerFaction.Unknown);
        if (_effects.Remove(k.Entity, out var effects))
            foreach (var a in effects.Values) Cut(a, k.TimeMs);
        if (_e.IsPlayer(k.Entity))
        {
            if (_cur is { Active: true } f && f.Players.TryGetValue(k.Entity, out var c))
            {
                c.Deaths++;
                Death(f, k);
            }
            return;
        }
        _dead[k.Entity] = k.TimeMs;
        if (_cur is { Active: true } fight && fight.Enemies.TryGetValue(k.Entity, out var en))
        {
            en.Dead = true;
            en.Hp = 0;
            en.DiedMs = k.TimeMs;
            fight.LastKillMs = k.TimeMs;
        }
    }

    private void Hit(HitEvent h)
    {
        _hit = h;
        var src = _e.Source(h.Actor, h.Skill, h.TimeMs, UniqueOfClass, selfTargeted: h.Actor == h.Target);
        if (h.Actor == h.Target)
        {
            // self-casts: only heals count
            if (src is { } self && ((h.Flags & HitFlags.HealTick) != 0 || data.IsHeal(h.Skill)))
            {
                Heal(self, h);
                if (IsMe(self)) Pop(PopKind.Heal, h);
            }
            else Count("ignored: self-cast", h.Amount);
            return;
        }
        var targetPlayer = _e.IsPlayer(h.Target);
        if ((h.Flags & HitFlags.HealTick) != 0)
        {
            if (src is { } healer && _e.NpcOf(h.Target) is null)
            {
                Heal(healer, h);
                if (IsMe(healer)) Pop(PopKind.Heal, h);
            }
            return;
        }
        if (src is { } s)
        {
            if (Skills.IsSpiritLink(h.Skill))
            {
                Count("ignored: spirit link", h.Amount);
                return;
            }
            if (data.IsHeal(h.Skill))
            {
                if (_e.NpcOf(h.Target) is null)
                {
                    Heal(s, h);
                    if (IsMe(s)) Pop(PopKind.Heal, h);
                }
                return;
            }
            if (_e.IsSummon(h.Target))
            {
                Count("ignored: player on summon", h.Amount);
                return;
            }
            if (targetPlayer)
            {
                // no friendly fire: a player skill on a player is PvP only when the factions are known to differ
                if (!Hostile(s, h.Target))
                {
                    Count("ignored: player on player", h.Amount);
                    return;
                }
                if (Friendly(s))
                {
                    if (IsMe(s)) Pop(PopKind.Damage, h);
                    Damage(s, h, pvp: true);
                }
                else if (Friendly(h.Target))
                {
                    if (IsMe(h.Target)) Pop(PopKind.Taken, h);
                    Taken(h.Target, h);
                }
                return;
            }
            if (IsMe(s)) Pop(PopKind.Damage, h);
            Damage(s, h, pvp: false);
            return;
        }
        // not a player's action: a monster hitting someone
        if (targetPlayer && !Skills.IsPlayerSkill(h.Skill))
        {
            if (IsMe(h.Target)) Pop(PopKind.Taken, h);
            Taken(h.Target, h);
        }
        else if (_e.IsSummon(h.Actor) && Skills.IsPlayerSkill(h.Skill)) Count("lost: summon without owner", h.Amount);
        else if (Skills.IsPlayerSkill(h.Skill)) Count("lost: player skill, actor unknown", h.Amount);
        else if (!targetPlayer && !_e.IsSummon(h.Target)) Count("ignored: npc on npc/unknown", h.Amount);
    }

    private bool Instance => GameData.IsInstance(_e.Zone);

    /// <summary>Members of the user's party or force (the game sends their HP), with the last time and whether only as a
    /// force member. Cleared on a zone change; a member not heard of for <see cref="PartyMs"/> is gone.</summary>
    private readonly Dictionary<uint, (long T, bool Force)> _party = new();

    public const long PartyMs = 10 * 60_000;

    private bool InParty(uint entity) => _party.TryGetValue(entity, out var p) && _now - p.T < PartyMs;

    /// <summary>Counted: the user, everyone inside an instance, and in the open world the members of the user's group.</summary>
    private bool Counts(uint player) => player == _e.Self || Instance || InParty(player);

    /// <summary>Other members of the user's party (or force) the game told about lately.</summary>
    public int PartySize
    {
        get
        {
            lock (_gate) return _party.Count(kv => _now - kv.Value.T < PartyMs);
        }
    }

    private void Damage(uint src, HitEvent h, bool pvp)
    {
        var running = _cur is { Active: true } ? _cur : null;
        if (running is { TestSeconds: > 0 } test && h.TimeMs >= test.TestEndMs)
        {
            FinishTest(test);
            running = null;
        }
        if (running is { TestSeconds: > 0 } && src != _e.Self)
        {
            Count("ignored: not the user, dps test", h.Amount);
            return;
        }
        switch (AfterReset(running, h))
        {
            case ResetStep.Ignore:
                Count("ignored: tick after a boss reset", h.Amount);
                return;
            case ResetStep.NextPull:
                ResetTrace?.Invoke(h.TimeMs, $"next pull: hit {h.TimeMs - running!.ResetMs} ms after the reset by {_e.Name(src)}");
                End();
                running = null;
                break;
        }
        if (_testArmed > 0 && src == _e.Self && _e.Self != 0)
        {
            // the first hit of a DPS test: a fight of its own
            End();
            running = Start(h.TimeMs);
            running.TestSeconds = _testArmed;
            _testArmed = 0;
        }
        var known = running is not null && running.Enemies.ContainsKey(h.Target);
        if (!Counts(src) && !known)
        {
            Count("ignored: other player, not our enemy", h.Amount);
            return;
        }
        // ticks on a dead enemy, and hits on it for 10 s, never start or revive anything
        if (!known && _dead.TryGetValue(h.Target, out var died) && (h.Periodic || h.TimeMs - died < 10_000))
        {
            Count("ignored: hit on dead enemy", h.Amount);
            return;
        }
        Count(h.Periodic ? "counted: damage ticks" : "counted: damage hits", h.Amount);

        var npc = _e.NpcOf(h.Target);
        var boss = npc is not null && data.IsBoss(npc.Code);
        if (running is { TestSeconds: 0 } && boss && !known && !running.HasBoss && running.Players.Count > 0)
        {
            End(); // a boss always gets a fight of its own
            running = null;
        }
        var f = running ?? Start(h.TimeMs);
        var en = EnemyOf(f, h.Target, npc, pvp);
        if (en.Dead && !h.Periodic && h.TimeMs - en.LastMs > 10_000) en.Dead = false; // a new monster on the same id
        if (en.FirstMs == 0) en.FirstMs = h.TimeMs;
        en.LastMs = h.TimeMs;
        en.Damage += h.Amount;
        var second = f.Second(h.TimeMs);
        while (en.PerSecond.Count <= second) en.PerSecond.Add(0);
        en.PerSecond[second] += h.Amount;
        var dealer = CombatantOf(f, src);
        dealer.Add(Mode.Damage, h.Skill, h.Amount, h.Flags, second);
        dealer.AddOn(h.Target, h.Amount);
        Credit(f, src, h, second);
        if (!en.Dead && h.TimeMs > f.LastMs) f.LastMs = h.TimeMs;
    }

    private void Taken(uint victim, HitEvent h)
    {
        var running = _cur is { Active: true } ? _cur : null;
        if (!Counts(victim) && running?.Players.ContainsKey(victim) != true) return;
        // after a wipe the monsters finish off the last ones (a boss killed a straggler 17 s after its reset): that is
        // not the next pull, only the players' damage starts it
        if (_resetMs > 0 && h.TimeMs >= _resetMs && h.TimeMs - _resetMs < AfterWipeMs && running is null or { ResetMs: > 0 })
            return;
        // in the open world a party member being hit somewhere else does not start a fight of the user
        if (running is null && victim != _e.Self && !Instance) return;
        if (_dead.ContainsKey(h.Actor) && running?.Enemies.ContainsKey(h.Actor) != true) return;
        var f = running ?? Start(h.TimeMs);
        var en = EnemyOf(f, h.Actor, _e.NpcOf(h.Actor), pvp: _e.IsPlayer(h.Actor));
        if (en.FirstMs == 0) en.FirstMs = h.TimeMs;
        en.LastMs = h.TimeMs;
        CombatantOf(f, victim).Add(Mode.Taken, h.Skill, h.Amount, h.Flags, f.Second(h.TimeMs));
        if (h.Amount > 0)
        {
            f.TakenLog.Add(new TakenHit((int)Math.Max(0, h.TimeMs - f.StartMs), victim, h.Actor, h.Skill, h.Amount));
            Remember(victim, new Recent(h.TimeMs, h.Actor, h.Skill, h.Amount, Recent.Hit, h.Flags));
        }
        if (h.Amount > 0 && h.TimeMs > f.LastMs) f.LastMs = h.TimeMs;
    }

    private void Heal(uint healer, HitEvent h)
    {
        if (_cur is not { Active: true } f)
        {
            Count("ignored: heal outside a fight", h.Amount);
            return; // heals never start a fight
        }
        if (f.ResetMs > 0 && h.TimeMs >= f.ResetMs)
        {
            Count("ignored: heal after a boss reset", h.Amount);
            return; // the party getting back up after a wipe
        }
        Count("counted: heal", h.Amount);
        if (!Counts(healer) && !f.Players.ContainsKey(healer)) return;
        CombatantOf(f, healer).Add(Mode.Healing, h.Skill, h.Amount, h.Flags, f.Second(h.TimeMs));
        if (h.Amount > 0) Remember(h.Target, new Recent(h.TimeMs, healer, h.Skill, h.Amount, Recent.Heal, h.Flags));
    }

    // ----- casts, deaths, runs ----------------------------------------------------------------------------------------

    /// <summary>Skill uses of players for the rotation: in the running fight, or kept a moment for the next one (the opener
    /// comes before the first hit).</summary>
    private void RecordCast(CastEvent c)
    {
        if (!_e.IsPlayer(c.Actor) || Skills.ClassOf(c.Skill) is < 11 or > 19) return;
        if (_cur is { Active: true } f)
        {
            var who = f.Find(c.Actor) ?? (Counts(c.Actor) ? Holder(f, c.Actor) : null);
            who?.Casts.Add(new CastMark((int)Math.Max(0, c.TimeMs - f.StartMs), c.Skill, c.Auto));
            return;
        }
        _preCasts.RemoveAll(p => c.TimeMs - p.T > 4_000);
        if (_preCasts.Count < 64) _preCasts.Add((c.TimeMs, c.Actor, c.Skill, c.Auto));
    }

    private void Remember(uint player, Recent r)
    {
        if (!_recent.TryGetValue(player, out var list)) _recent[player] = list = new List<Recent>();
        list.Add(r);
        if (list.Count > 160 || r.T - list[0].T > RecapMs + 5_000)
            list.RemoveAll(x => r.T - x.T > RecapMs + 2_000);
    }

    /// <summary>A counted player died: the last seconds before it, with the killing blow.</summary>
    private void Death(Fight f, KillEvent k)
    {
        var rec = new DeathRecord(k.Entity, k.TimeMs, (int)Math.Max(0, k.TimeMs - f.StartMs))
        {
            MaxHp = _maxHp.GetValueOrDefault(k.Entity),
        };
        if (_recent.TryGetValue(k.Entity, out var list))
        {
            var items = list.Where(r => r.T >= k.TimeMs - RecapMs && r.T <= k.TimeMs + 100).ToList();
            // the HP before the window: a heal at full HP sends no new HP, then it stays what it was
            var known = list.LastOrDefault(r => r.Kind == Recent.Hp && r.T < k.TimeMs - RecapMs) is { Kind: Recent.Hp } before
                ? before.Amount
                : items.Any(r => r.Kind == Recent.Hp) ? -1 : _lastHp.GetValueOrDefault(k.Entity, -1);
            foreach (var r in items)
            {
                if (r.Kind == Recent.Hp)
                {
                    known = r.Amount;
                    continue;
                }
                var after = items.Where(x => x.Kind == Recent.Hp && x.T >= r.T && x.T - r.T <= 600).Select(x => x.Amount)
                    .DefaultIfEmpty(-1).First();
                if (after < 0 && r.Kind == Recent.Heal) after = known;
                var who = PlayerBehind(r.Actor, r.Skill);
                rec.Lines.Add(new RecapLine((int)Math.Max(0, k.TimeMs - r.T), SourceName(r.Actor, r.Skill), r.Skill, r.Amount,
                    r.Kind == Recent.Heal, r.Flags, after) { Player = who, PlayerClass = who != 0 ? _e.Class(who) : 0 });
            }
            if (rec.Lines.Count > 40) rec.Lines.RemoveRange(0, rec.Lines.Count - 40);
            var hits = items.Where(r => r.Kind == Recent.Hit && r.Amount > 0).ToList();
            var blow = hits.LastOrDefault(r => r.Actor == k.Killer) is { Amount: > 0 } byKiller ? byKiller : hits.LastOrDefault();
            if (blow.Amount > 0)
            {
                rec.Skill = blow.Skill;
                rec.Source = SourceName(blow.Actor, blow.Skill);
                rec.SourcePlayer = PlayerBehind(blow.Actor, blow.Skill);
                rec.SourceClass = rec.SourcePlayer != 0 ? _e.Class(rec.SourcePlayer) : 0;
                rec.KillingBlow = blow.Amount;
            }
        }
        if (rec.Skill == 0 && k.KillerName is { } killer)
        {
            rec.Source = killer;
            rec.SourcePlayer = k.Killer;
            rec.SourceClass = _e.Class(k.Killer);
        }
        f.DeathLog.Add(rec);
    }

    /// <summary>The player behind an action: the player, or the owner of a summon using a player skill (a monster skill
    /// comes from the enemy, even when its entity id was a player's effect before).</summary>
    private uint PlayerBehind(uint actor, uint skill) =>
        actor == 0 ? 0 : _e.IsPlayer(actor) ? actor : Skills.IsPlayerSkill(skill) ? _e.OwnerOf(actor) ?? 0 : 0;

    /// <summary>The name of a player behind an action of a death recap, as shown now: from the fight (streamer alias,
    /// the invented names of the preview images); a player who is not in the fight only by class.</summary>
    private string PlayerShown(Fight f, uint player, int cls, string stored)
    {
        if (player == 0) return stored;
        if (f.Find(player) is { } c) return NameOf(c);
        return cls > 0 ? ClassInfo.Name(cls) : L.T("Player", "Spieler");
    }

    /// <summary>Who an action came from: the NPC's name, a player's name, else its id.</summary>
    private string SourceName(uint actor, uint skill)
    {
        if (actor == 0) return "";
        if (_e.NpcOf(actor) is { } npc)
            return data.NpcName(npc.Code) is { } n0 && !n0.StartsWith('?') && n0 != "None" ? n0 : L.T("Enemy", "Gegner");
        if (_e.IsPlayer(actor)) return _e.Name(actor) is { } n ? Shown(n, _e.Class(actor), actor == _e.Self) : "#" + actor;
        if (Skills.IsPlayerSkill(skill) && _e.OwnerOf(actor) is { } owner && _e.Name(owner) is { } on)
            return Shown(on, _e.Class(owner), owner == _e.Self);
        return L.T("Enemy", "Gegner");
    }

    /// <summary>Boss kills (and wipes) of the running instance, for the run timer.</summary>
    private void RunFight(Fight f)
    {
        if (_run is not { } r || f.Zone != r.Zone || !f.HasBoss) return;
        foreach (var boss in f.Enemies.Values.Where(e => e.Boss && e.Name is not null).GroupBy(e => e.Name!))
        {
            var pulls = r.Pulls[boss.Key] = r.Pulls.GetValueOrDefault(boss.Key) + 1;
            var dead = boss.FirstOrDefault(e => e.Dead && e.DiedMs > 0);
            if (dead is null)
            {
                if (boss.Any(e => e.Damage > 0)) r.Wipes++;
                continue;
            }
            if (r.Splits.Any(s => s.Boss == boss.Key)) continue;
            r.Splits.Add(new RunSplit(boss.Key, dead.Code, dead.DiedMs - r.StartMs, f.DurationMs(_now), pulls));
            r.LastKillMs = Math.Max(r.LastKillMs, dead.DiedMs);
        }
    }

    private void FinishRun()
    {
        if (_run is not { } r) return;
        _run = null;
        if (r.Splits.Count == 0) return;
        RunFinished?.Invoke(new RunSummary(r.StartMs, r.Zone, data.ZoneName(r.Zone) ?? L.T("Instance ", "Instanz ") + r.Zone,
            r.LastKillMs - r.StartMs, r.Splits.Count, data.BossCount(r.Zone), r.Wipes, r.Splits.ToList()));
    }

    /// <summary>The run in the current instance (null in the open world or before the first zone change).</summary>
    public RunView? CurrentRun()
    {
        lock (_gate)
        {
            if (_run is not { } r) return null;
            return new RunView(r.Zone, data.ZoneName(r.Zone) ?? L.T("Instance ", "Instanz ") + r.Zone, r.StartMs,
                Math.Max(0, _now - r.StartMs), r.Splits.Count, data.BossCount(r.Zone), r.Splits.ToList(), r.Wipes);
        }
    }

    // ----- buffs and debuffs ----------------------------------------------------------------------------------------

    /// <summary><c>2A 38</c> / <c>2B 38</c>: class skill effects of players (on themselves, the party or enemies) and
    /// enemy effects on players. Passives, auras without an end and instant markers (duration 0) are left out.</summary>
    private void Buff(BuffEvent b)
    {
        if (b.DurationMs <= 0) return;
        uint caster;
        EffectKind kind;
        var player = _e.IsPlayer(b.Caster) ? b.Caster : _e.OwnerOf(b.Caster);
        if (player is { } p)
        {
            // potions, food, scrolls, resting, shared effects; but the class effects of season 2 in the basic attack's range,
            // on the player who has them (before season 2 effect 130000011 was a mark on the enemy: the old fights stay as
            // they were)
            if (Skills.ClassOf(b.Skill) is < 11 or > 19 && !(ClassEffects.Known(b.Buff) && b.Target == p)) return;
            caster = p;
            if (b.Target == p) kind = EffectKind.Self;
            // an enemy the party is hitting, even when it was taken for a player (a boss whose spawn the meter missed can
            // look like one); a player who deals damage in the fight is never that
            else if (_cur is { Active: true } cur && cur.Enemies.TryGetValue(b.Target, out var foe) && foe.Damage > 0 &&
                     !(cur.Players.TryGetValue(b.Target, out var dealer) && dealer.Damage > 0)) kind = EffectKind.Debuff;
            // player on player: in instances always the party (the faction of a record is not always right)
            else if (_e.IsPlayer(b.Target)) kind = !Instance && Hostile(p, b.Target) ? EffectKind.Debuff : EffectKind.Party;
            else if (_e.NpcOf(b.Target) is not null || _cur?.Enemies.ContainsKey(b.Target) == true) kind = EffectKind.Debuff;
            else return;
        }
        else if (_e.IsPlayer(b.Target) && b.Caster != b.Target && !_e.IsSummon(b.Caster) && !Skills.IsPlayerSkill(b.Skill))
        {
            caster = 0;
            kind = EffectKind.Enemy;
        }
        else return;

        var t = b.TimeMs;
        if (!_effects.TryGetValue(b.Target, out var on)) _effects[b.Target] = on = new Dictionary<uint, ActiveEffect>();
        else if (on.Count > 48)
            foreach (var old in on.Where(kv => kv.Value.End <= t).Select(kv => kv.Key).ToList()) on.Remove(old);
        if (!on.TryGetValue(b.Buff, out var a) || a.End <= t || a.Caster != caster || a.Kind != kind)
            on[b.Buff] = a = new ActiveEffect { Caster = caster, Kind = kind };
        a.End = EndOf(b);
        if (_cur is not { Active: true } f || !EffectCounts(f, caster, b.Target, kind)) return;
        if (a.Fight == f && a.Span is { } span) span.End = a.End;
        else Track(f, b.Target, b.Buff, a, t);
        if (kind is EffectKind.Party or EffectKind.Debuff)
        {
            var given = Holder(f, caster).GivenOf(b.Buff, kind);
            given.Applications++;
            given.Targets.Add(b.Target);
        }
        if (kind != EffectKind.Debuff)
        {
            var got = Holder(f, b.Target).GotOf(b.Buff, caster, kind);
            got.Applications++;
            if (kind == EffectKind.Enemy)
                got.From ??= _e.NpcOf(b.Caster) is { } npc ? data.NpcName(npc.Code) : f.Enemies.GetValueOrDefault(b.Caster)?.Name;
        }
    }

    /// <summary>Where a buff ends: its duration from now. Stacking effects (Bloodlust, Insignia) count their duration from a
    /// stack's first start, so a refresh says more than is left (a 7 s Bloodlust refreshed after 3.6 s: 10,601 ms); their
    /// end in server time is right. Only an end clearly before the duration's is taken from the server, so the jitter of
    /// the clock never moves the ends of the other buffs.</summary>
    private long EndOf(BuffEvent b)
    {
        var end = b.TimeMs + b.DurationMs;
        return _clock.ToCapture(b.Expiry) is { } at && at > b.TimeMs && at < end - 300 ? at : end;
    }

    /// <summary>Same rules as for damage: in instances everyone; in the open world what touches the user or the players
    /// and enemies of the user's fight.</summary>
    private bool EffectCounts(Fight f, uint caster, uint target, EffectKind kind)
    {
        if (Instance) return true;
        bool Ours(uint e) => e == _e.Self || f.Players.ContainsKey(e) || InParty(e);
        return kind switch
        {
            EffectKind.Debuff => f.Enemies.ContainsKey(target) && Ours(caster),
            EffectKind.Party => target == _e.Self || caster == _e.Self || Ours(caster) && Ours(target),
            _ => Ours(target),
        };
    }

    private static void Track(Fight f, uint target, uint buff, ActiveEffect a, long t)
    {
        a.Fight = f;
        a.Span = new EffectSpan(target, buff, a.Caster, a.Kind, t, a.End);
        f.Effects.Add(a.Span);
    }

    private static void Cut(ActiveEffect a, long t)
    {
        if (t < a.End) a.End = t;
        if (a.Span is { } s && t < s.End) s.End = Math.Max(s.Start, t);
    }

    /// <summary>A counted hit: its damage goes to every buff on the attacker and every player debuff on the target that
    /// is up; the givers of party buffs get it once each as support (debuffs are mostly damage over time or taunts, the
    /// game does not say which ones raise damage).</summary>
    private void Credit(Fight f, uint src, HitEvent h, int second)
    {
        if (h.Amount <= 0) return;
        var t = h.TimeMs;
        _covered.Clear();
        var attacker = f.Players[src];
        var buffed = false;
        if (_effects.TryGetValue(src, out var mine))
            foreach (var (buff, a) in mine)
            {
                if (a.End <= t || a.Fight != f) continue;
                attacker.GotOf(buff, a.Caster, a.Kind).DamageUnder += h.Amount;
                if (a.Kind != EffectKind.Party) continue;
                Holder(f, a.Caster).GivenOf(buff, a.Kind).DamageUnder += h.Amount;
                _covered.Add(a.Caster);
                buffed = true;
            }
        if (_effects.TryGetValue(h.Target, out var theirs))
            foreach (var (buff, a) in theirs)
            {
                if (a.End <= t || a.Fight != f || a.Kind != EffectKind.Debuff) continue;
                Holder(f, a.Caster).GivenOf(buff, EffectKind.Debuff).DamageUnder += h.Amount;
            }
        if (buffed) attacker.Buffed += h.Amount;
        foreach (var c in _covered) Holder(f, c).AddSupport(h.Amount, second);
    }

    private bool Friendly(uint player) =>
        player == _e.Self || _e.PlayerInfo(player) is { Faction: not PlayerFaction.Unknown } p &&
        _e.PlayerInfo(_e.Self) is { Faction: not PlayerFaction.Unknown } me && p.Faction == me.Faction;

    private bool Hostile(uint a, uint b) =>
        _e.PlayerInfo(a) is { Faction: not PlayerFaction.Unknown } pa && _e.PlayerInfo(b) is { Faction: not PlayerFaction.Unknown } pb &&
        pa.Faction != pb.Faction;

    /// <summary>The one player of a class in the running fight (for a summon whose owner link is missing). Players with a
    /// name come first: one without could be a monster part taken for a player.</summary>
    private uint? UniqueOfClass(int cls)
    {
        if (_cur is not { Active: true } f) return _e.Self != 0 && _e.Class(_e.Self) == cls ? _e.Self : null;
        uint? named = null, any = null;
        int namedCount = 0, anyCount = 0;
        foreach (var c in f.Players.Values)
        {
            if (_e.Class(c.Entity) != cls) continue;
            anyCount++;
            any = c.Entity;
            if (_e.Name(c.Entity) is null) continue;
            namedCount++;
            named = c.Entity;
        }
        return namedCount == 1 ? named : namedCount == 0 && anyCount == 1 ? any : null;
    }

    /// <summary>A summon whose hits came before its spawn showed whose it is: its numbers go to its player.</summary>
    private void MergeSummon(uint entity)
    {
        if (_cur is null || !_cur.Players.TryGetValue(entity, out var orphan) || _e.OwnerOf(entity) is not { } owner) return;
        _cur.Players.Remove(entity);
        CombatantOf(_cur, owner).Absorb(orphan);
        Count("merged: summon after its spawn", orphan.Damage);
    }

    // ----- fights ---------------------------------------------------------------------------------------------------

    private Fight Start(long t)
    {
        var f = new Fight(_nextId++, t, _e.Zone)
        {
            AfterWipe = _resetMs > 0 && t >= _resetMs && t - _resetMs < AfterWipeMs,
        };
        _cur = f;
        _fights.Add(f);
        // the opener was cast before the first hit
        foreach (var (time, actor, skill, auto) in _preCasts)
            if (t - time <= 3_000 && Counts(actor))
                Holder(f, actor).Casts.Add(new CastMark(0, skill, auto));
        _preCasts.Clear();
        // buffs from before the pull count from the first hit on
        foreach (var (target, on) in _effects)
            foreach (var (buff, a) in on)
                if (a.End > t) Track(f, target, buff, a, t);
        // the oldest go first, but boss fights are kept longer (raid analysis of an evening)
        while (_fights.Count(x => !x.HasBoss) > MaxFights) _fights.RemoveAt(_fights.FindIndex(x => !x.HasBoss));
        while (_fights.Count(x => x.HasBoss) > MaxBossFights) _fights.RemoveAt(_fights.FindIndex(x => x.HasBoss));
        return f;
    }

    private void End()
    {
        if (_cur is not { Active: true } f) return;
        f.Active = false;
        foreach (var span in f.Effects)
            if (span.End > f.LastMs) span.End = Math.Max(span.Start, f.LastMs);
        foreach (var (target, on) in _effects.ToList())
        {
            foreach (var old in on.Where(kv => kv.Value.End <= _now).Select(kv => kv.Key).ToList()) on.Remove(old);
            if (on.Count == 0) _effects.Remove(target);
        }
        foreach (var c in f.Everyone)
        {
            c.Name = _e.Name(c.Entity) ?? c.Name;
            if (_e.Class(c.Entity) is > 0 and var cls) c.Class = cls;
        }
        _cur = null;
        if (Straggler(f))
        {
            Count("dropped: boss hit by a straggler after a wipe", f.Players.Values.Sum(c => c.Damage));
            _fights.Remove(f);
            if (f.Id == _nextId - 1) _nextId--;
            return;
        }
        RunFight(f);
        if (FightEnded is not null && Summary(f) is { } summary) FightEnded.Invoke(summary);
    }

    /// <summary>A boss fight as a history entry (real names).</summary>
    private FightSummary? Summary(Fight f)
    {
        var boss = f.Enemies.Values.Where(e => e.Boss && e.MaxHp > 0).MaxBy(e => e.Damage);
        if (boss is null || boss.Damage <= 0 || f.Players.Count == 0) return null;
        // from the damage on it: after a wipe the game resets its HP before the fight ends
        var hp = boss.Dead ? 0 : Math.Max(0, boss.MaxHp - boss.Damage);
        var players = f.Players.Values.Where(c => c.Damage > 0 || c.Healing > 0 || c.Taken > 0)
            .Select(c => new PlayerSummary(RealName(c), ClassOf(c), c.IsSelf, c.Damage, c.Healing, c.Taken, c.Deaths, c.Support))
            .OrderByDescending(p => p.Damage).ToList();
        return new FightSummary(f.StartMs, f.Zone, data.ZoneName(f.Zone) ?? "", boss.Code, boss.Name ?? "Boss", boss.Dead,
            f.DurationMs(_now), hp / (double)boss.MaxHp, f.Players.Values.Sum(c => c.Damage), players);
    }

    private void CheckEnd(long now)
    {
        if (_cur is not { Active: true } f) return;
        if (f.TestSeconds > 0)
        {
            // a DPS test runs its full time, pauses included
            if (now >= f.TestEndMs) FinishTest(f);
            return;
        }
        var bosses = f.Enemies.Values.Where(e => e.Boss).ToList();
        var done = bosses.Count > 0 ? bosses.All(e => e.Dead) : f.Enemies.Count > 0 && f.Enemies.Values.All(e => e.Dead);
        if (done && now - Math.Max(f.LastKillMs, f.LastMs) >= KillGraceMs) End();
        else if (!done && f.ResetMs > 0 && now - f.ResetMs >= ResetGraceMs) End();
        else if (now - f.LastMs > (bosses.Count > 0 ? BossQuietMs : QuietMs)) End();
    }

    /// <summary>The main boss of the running fight went back to full HP shortly after a counted player died: a wipe.</summary>
    private bool IsReset(Fight f, Enemy en, HpEvent h)
    {
        if (!f.Active || f.TestSeconds > 0 || f.ResetMs > 0 || !en.Boss || en.Dead || en.MaxHp <= 0) return false;
        var before = en.Hp >= 0 ? en.Hp : en.MaxHp - en.Damage;
        if (h.Hp < en.MaxHp - en.MaxHp / 1000 || before > en.MaxHp - en.MaxHp / 100) return false; // full again, from < 99 %
        if (f.DeathLog.Count == 0 || h.TimeMs - f.DeathLog[^1].TimeMs > ResetDeathMs) return false;
        return MainBoss(f) == en;
    }

    private void BossReset(Fight f, Enemy boss, long t)
    {
        Count("boss reset (wipe)", 1);
        ResetTrace?.Invoke(t, "reset");
        f.ResetMs = _resetMs = t;
        _resetBoss = boss;
    }

    /// <summary>The boss of the pending reset (its HP stays where the pull got to).</summary>
    private Enemy? _resetBoss;

    /// <summary>A boss fight right after a wipe that never was a pull: no kill and less than 1 % of the boss's HP.</summary>
    private static bool Straggler(Fight f)
    {
        if (!f.AfterWipe || f.TestSeconds > 0) return false;
        var bosses = f.Enemies.Values.Where(e => e.Boss).ToList();
        return bosses.Count > 0 && bosses.All(e => !e.Dead && e.MaxHp > 0 && e.Damage < e.MaxHp / 100);
    }

    private enum ResetStep { Normal, Ignore, NextPull }

    /// <summary>A player's hit after a boss reset: ticks are left over from the wipe, a hit soon after it means the boss
    /// only refilled its HP (the fight goes on), a later one is the next pull.</summary>
    private ResetStep AfterReset(Fight? f, HitEvent h)
    {
        if (f is not { ResetMs: > 0 } || h.TimeMs < f.ResetMs) return ResetStep.Normal;
        if (h.Periodic) return ResetStep.Ignore;
        var after = h.TimeMs - f.ResetMs;
        if (after < InFlightMs) return ResetStep.Normal; // cast before the reset, landed just after it: still the wiped pull
        if (after >= ResetHitMs) return ResetStep.NextPull;
        Count("boss refilled, no reset", 1);
        ResetTrace?.Invoke(h.TimeMs, $"refilled: hit {after} ms after the reset, actor {h.Actor} {_e.Name(h.Actor)} " +
                                     $"on {h.Target} skill {h.Skill} {data.SkillName(h.Skill)} amount {h.Amount} flags {h.Flags}");
        f.ResetMs = _resetMs = 0;
        // the boss is at full HP now: its next HP update at full is no new reset
        if (_resetBoss is { } boss) boss.Hp = boss.MaxHp;
        return ResetStep.Normal;
    }

    private Enemy EnemyOf(Fight f, uint entity, Entities.Npc? npc, bool pvp)
    {
        if (!f.Enemies.TryGetValue(entity, out var en))
        {
            f.Enemies[entity] = en = new Enemy(entity);
            if (npc is not null)
            {
                en.Code = npc.Code;
                en.Name = data.NpcName(npc.Code);
                en.Boss = data.IsBoss(npc.Code);
                en.MaxHp = npc.MaxHp;
                en.Hp = npc.Hp;
            }
            else if (pvp)
            {
                en.Name = _e.Name(entity);
                en.Player = true;
            }
        }
        return en;
    }

    private Combatant CombatantOf(Fight f, uint entity)
    {
        if (!f.Players.TryGetValue(entity, out var c))
        {
            // a supporter starts to count: its buff numbers come along
            if (!f.Supporters.Remove(entity, out c)) c = new Combatant(entity);
            c.IsSelf = entity == _e.Self;
            f.Players[entity] = c;
        }
        if (_e.Class(entity) is > 0 and var cls) c.Class = cls;
        if (entity == _e.Self) c.IsSelf = true;
        return c;
    }

    /// <summary>The fight's entry of a player for buff numbers: the counted one, else one of the supporters.</summary>
    private Combatant Holder(Fight f, uint entity)
    {
        if (f.Players.TryGetValue(entity, out var c)) return c;
        if (!f.Supporters.TryGetValue(entity, out c))
            f.Supporters[entity] = c = new Combatant(entity) { IsSelf = entity == _e.Self };
        if (_e.Class(entity) is > 0 and var cls) c.Class = cls;
        return c;
    }

    // ----- views (UI thread) -----------------------------------------------------------------------------------------

    public List<FightInfo> Fights()
    {
        lock (_gate)
        {
            var list = new List<FightInfo>(_fights.Count);
            for (var i = _fights.Count - 1; i >= 0; i--) list.Add(Info(_fights[i]));
            return list;
        }
    }

    public FightView? View(int id, Mode mode)
    {
        lock (_gate)
        {
            var f = Resolve(id);
            return f is null ? null : ViewOf(f, mode);
        }
    }

    public DetailView? Detail(int id, uint entity, string? name, Mode mode)
    {
        lock (_gate)
        {
            var f = Resolve(id);
            if (f is null) return null;
            var c = f.Find(entity);
            if (c is null && name is not null) c = f.Everyone.FirstOrDefault(p => NameOf(p) == name);
            if (c is null) return null;
            if (mode is Mode.Buffs or Mode.BuffsReceived or Mode.Debuffs) return BuffDetail(f, c, mode);
            var shown = mode;
            if (mode == Mode.Rotation) mode = Mode.Damage;
            if (mode == Mode.Deaths) mode = Mode.Taken;
            var view = ViewOf(f, mode);
            var info = view.Info;
            var seconds = Math.Max(1.0, info.DurationMs / 1000.0);
            var total = c.Value(mode);
            var rows = new List<SkillRow>();
            var sum = new SkillStats(0, false);
            foreach (var s in c.Table(mode).Values)
            {
                sum.Merge(s);
                rows.Add(Row(s, Label(s.Code, s.Periodic, mode), total, seconds));
            }
            rows.Sort((a, b) => b.Total.CompareTo(a.Total));
            var share = view.Total > 0 ? total / (double)view.Total : 0;
            var detail = new DetailView(info, mode, c.Entity, NameOf(c), ClassOf(c), c.IsSelf, total, total / seconds, share, c.Damage,
                c.Healing, c.Taken, c.Deaths, Row(sum, "", total, seconds), rows, SeriesOf(c.Series(mode), info), view.Rows, [],
                view.Total, c.Support, c.Buffed)
            {
                DeathMarks = f.DeathLog.Where(d => d.Entity == c.Entity).Select(d => d.FightMs).ToList(),
                Power = _e.Power(c.Entity),
                Server = _e.Server(c.Entity),
            };
            return shown switch
            {
                Mode.Rotation => detail with { Mode = Mode.Rotation, Casts = c.Casts.ToList(), CastRows = CastRows(c, seconds) },
                Mode.Deaths => DeathDetail(detail, f, c),
                _ => detail,
            };
        }
    }

    /// <summary>The skills of a player by casts: how often, how regularly, and their damage.</summary>
    private List<CastRow> CastRows(Combatant c, double seconds)
    {
        var total = Math.Max(1, c.Casts.Count);
        var rows = new List<CastRow>();
        foreach (var g in c.Casts.GroupBy(x => Skills.Family(x.Skill)))
        {
            var times = g.Select(x => x.Ms).OrderBy(x => x).ToList();
            var gap = times.Count > 1 ? (times[^1] - times[0]) / 1000.0 / (times.Count - 1) : double.NaN;
            var damage = c.Dealt.Where(kv => kv.Key.Item1 == g.Key).Sum(kv => kv.Value.Total);
            rows.Add(new CastRow(g.Key, Label(g.Key, false, Mode.Damage), times.Count, times.Count / (seconds / 60.0), gap, times[0],
                damage, times.Count / (double)total));
        }
        rows.Sort((a, b) => b.Casts.CompareTo(a.Casts));
        return rows;
    }

    /// <summary>The deaths of a player with the hits and heals before each.</summary>
    private DetailView DeathDetail(DetailView detail, Fight f, Combatant c)
    {
        var deaths = Deaths(f, c.Entity, NameOf(c), ClassOf(c));
        var rows = new List<RecapRow>();
        var n = 0;
        foreach (var d in deaths)
        {
            n++;
            rows.Add(new RecapRow(d.Skill, $"{L.T("Death", "Tod")} {n} · {Fmt.Duration(d.FightMs)} · {d.SkillName}", true, 0, d.Source,
                d.KillingBlow, false, 0, d.MaxHp, HitFlags.None));
            rows.AddRange(d.Lines);
        }
        return detail with { Mode = Mode.Deaths, DeathList = deaths, RecapRows = rows };
    }

    /// <summary>A death of a fight with its killing blow and the lines before it (names as the views show them).</summary>
    public DeathView DeathRecap(Fight f, DeathRecord d)
    {
        lock (_gate)
        {
            var who = f.Find(d.Entity);
            return DeathOf(f, d, who is null ? "" : NameOf(who), who is null ? 0 : ClassOf(who));
        }
    }

    private List<DeathView> Deaths(Fight f, uint entity, string name, int cls) =>
        f.DeathLog.Where(d => d.Entity == entity).Select(d => DeathOf(f, d, name, cls)).ToList();

    private DeathView DeathOf(Fight f, DeathRecord d, string name, int cls)
    {
        var mech = d.Skill != 0 ? data.Mechanic(d.Skill) : null;
        var skill = d.Skill != 0 ? Label(d.Skill, false, Mode.Taken) : L.T("unknown", "unbekannt");
        // oldest first, so the table reads like the fight
        var lines = d.Lines.OrderByDescending(l => l.BeforeMs).Select(l => new RecapRow(l.Skill,
            Label(l.Skill, (l.Flags & (HitFlags.Tick | HitFlags.HealTick)) != 0, l.Heal ? Mode.Healing : Mode.Taken), false,
            l.BeforeMs, PlayerShown(f, l.Player, l.PlayerClass, l.Source), l.Amount, l.Heal, l.HpAfter, d.MaxHp, l.Flags)).ToList();
        return new DeathView(d.FightMs, d.Entity, name, cls, d.Skill, skill, PlayerShown(f, d.SourcePlayer, d.SourceClass, d.Source),
            d.KillingBlow, d.MaxHp, mech?.Avoidable == true, mech?.Tip, lines);
    }

    private static double[] SeriesOf(List<long> series, FightInfo info)
    {
        var length = (int)Math.Max(1, Math.Ceiling(info.DurationMs / 1000.0));
        var arr = new double[Math.Max(length, series.Count)];
        for (var i = 0; i < series.Count; i++) arr[i] = series[i];
        return arr;
    }

    /// <summary>Buffs and debuffs a player gave (<see cref="Mode.Buffs"/>) or had (<see cref="Mode.BuffsReceived"/>), or
    /// only the debuffs given (<see cref="Mode.Debuffs"/>: Total is the time with at least one on the boss, Share that
    /// uptime, the series the uptime per second in percent).</summary>
    private DetailView BuffDetail(Fight f, Combatant c, Mode mode)
    {
        var view = ViewOf(f, mode == Mode.BuffsReceived ? Mode.Damage : mode);
        var info = view.Info;
        var seconds = Math.Max(1.0, info.DurationMs / 1000.0);
        var party = f.Players.Values.Sum(p => p.Damage);
        // all fights: every fight on its own (the spans belong to one fight), then added up
        var parts = PartsOf(f, c);
        var acc = new Dictionary<(uint, EffectKind, string?), EffectAcc>();
        foreach (var (fight, who) in parts) Effects(fight, who, mode, acc);
        var basis = mode == Mode.BuffsReceived ? c.Damage : party;
        var found = acc.Values.Select(a => new EffectRow(a.Buff, EffectName(a.Buff), a.Kind, a.From, a.Targets, a.Applications,
                a.Window > 0 ? Math.Clamp(a.Covered / (double)a.Window, 0, 1) : double.NaN, a.Damage,
                basis > 0 ? a.Damage / (double)basis : 0))
            // applied in the last moment of a fight: nothing to show; the debuffs tab: only what was on the boss
            .Where(r => r.Uptime >= 0.005 || r.DamageUnder > 0 && mode != Mode.Debuffs);
        var rows = (mode == Mode.Debuffs
            ? found.OrderByDescending(r => double.IsNaN(r.Uptime) ? -1 : r.Uptime).ThenByDescending(r => r.DamageUnder)
            : found.OrderByDescending(r => r.DamageUnder).ThenByDescending(r => r.Uptime)).ToList();
        // one skill can carry several effects: number the ones whose names would repeat
        // (1, 2 … in the order of their ids, so the same effect keeps its number from fight to fight)
        foreach (var g in rows.GroupBy(r => (r.Name, r.Kind, r.From)).Where(g => g.Count() > 1).ToList())
        {
            var n = 0;
            foreach (var r in g.OrderBy(r => r.Buff).ToList())
                rows[rows.IndexOf(r)] = r with { Name = $"{r.Name} ({++n})" };
        }
        long total;
        double share;
        double[] series;
        if (mode == Mode.Debuffs)
        {
            // the damage over time of each debuff's skill, once per skill (on its debuff that was up the longest)
            var dotOf = new HashSet<uint>();
            for (var i = 0; i < rows.Count; i++)
                if (c.Dealt.TryGetValue((Skills.Family(rows[i].Code), true), out var dot) && dot.Total > 0 && dotOf.Add(Skills.Family(rows[i].Code)))
                    rows[i] = rows[i] with { DotDamage = dot.Total };
            var (covered, window, perSecond) = DebuffUptime(parts, f.Id == Total);
            total = covered;
            share = window > 0 ? Math.Clamp(covered / (double)window, 0, 1) : 0;
            series = perSecond;
            var length = (int)Math.Max(1, Math.Ceiling(info.DurationMs / 1000.0));
            if (series.Length < length) Array.Resize(ref series, length);
        }
        else
        {
            total = mode == Mode.Buffs ? c.Support : c.Damage;
            share = mode == Mode.Buffs ? party > 0 ? c.Support / (double)party : 0 : c.Damage > 0 ? c.Buffed / (double)c.Damage : 0;
            series = SeriesOf(mode == Mode.Buffs ? c.SupportPerSecond : c.PerSecond[0], info);
        }
        // debuffs: the average line of the chart is the uptime
        var perSec = mode == Mode.Debuffs ? share * 100 : total / seconds;
        return new DetailView(info, mode, c.Entity, NameOf(c), ClassOf(c), c.IsSelf, total, perSec, share, c.Damage, c.Healing,
            c.Taken, c.Deaths, Row(new SkillStats(0, false), "", 0, seconds), [], series, view.Rows, rows, party,
            c.Support, c.Buffed) { Power = _e.Power(c.Entity), Server = _e.Server(c.Entity) };
    }

    /// <summary>The fights behind a player's line: the fight itself, or for all fights every fight the player (by name) was
    /// in, with the player in it.</summary>
    private List<(Fight Fight, Combatant Who)> PartsOf(Fight f, Combatant c)
    {
        if (f.Id != Total) return [(f, c)];
        var name = NameOf(c);
        var parts = new List<(Fight, Combatant)>();
        foreach (var x in _fights)
            if (x.Everyone.FirstOrDefault(p => NameOf(p) == name) is { } who) parts.Add((x, who));
        return parts;
    }

    /// <summary>Where debuffs are measured in a fight: its bosses (else the enemy hit hardest), each from its first hit to
    /// its death or the end of the fight.</summary>
    private List<DebuffWindow> DebuffWindows(Fight f)
    {
        var to = f.EndMs(_now);
        var hit = f.Enemies.Values.Where(e => e.Damage > 0).ToList();
        var on = hit.Where(e => e.Boss).ToList();
        if (on.Count == 0 && hit.MaxBy(e => e.Damage) is { } main) on.Add(main);
        return on.Select(e => new DebuffWindow(e.Entity, Math.Max(f.StartMs, e.FirstMs > 0 ? e.FirstMs : f.StartMs),
                e.Dead && e.DiedMs > 0 ? Math.Min(to, e.DiedMs) : to))
            .Where(w => w.To > w.From).ToList();
    }

    /// <summary>How long at least one debuff of one player was on the boss, added up over <paramref name="parts"/>, the
    /// boss time, and the uptime per second (the fights one after another, as in "all fights" when <paramref name="all"/>).</summary>
    private (long Covered, long Window, double[] PerSecond) DebuffUptime(List<(Fight Fight, Combatant Who)> parts, bool all)
    {
        long covered = 0, window = 0;
        var series = new List<double>();
        // where each fight starts in the series
        var at = new Dictionary<Fight, long>();
        long offset = 0;
        foreach (var x in all ? _fights : parts.Select(p => p.Fight))
        {
            at[x] = offset;
            offset += x.DurationMs(_now);
        }
        foreach (var (x, who) in parts)
        {
            var windows = DebuffWindows(x);
            var spans = x.Effects.Where(s => s.Kind == EffectKind.Debuff && s.Caster == who.Entity).ToList();
            var (a, b) = Spans.Uptime(spans, windows);
            covered += a;
            window += b;
            var first = (int)(at.GetValueOrDefault(x) / 1000);
            var ps = Spans.UptimePerSecond(spans, windows, x.StartMs, (int)Math.Ceiling(x.DurationMs(_now) / 1000.0));
            while (series.Count < first + ps.Length) series.Add(0);
            for (var i = 0; i < ps.Length; i++) series[first + i] = ps[i];
        }
        return (covered, window, series.ToArray());
    }

    /// <summary>Debuffs tab of the meter: the players whose debuffs were on the boss, by the share of its time with at
    /// least one of them up. <see cref="RowView.Value"/> is that share in 1/<see cref="UptimeScale"/> (the bars of this tab
    /// are absolute), <see cref="FightView.Total"/> the longest boss time.</summary>
    private FightView DebuffView(Fight f, FightInfo info)
    {
        // per player (by name, as in all fights): every fight on its own, then added up; one pass over each fight's spans
        var sum = new Dictionary<string, (long Covered, long Window)>();
        IEnumerable<Fight> fights = f.Id == Total ? _fights : [f];
        foreach (var x in fights)
        {
            var windows = DebuffWindows(x);
            if (windows.Count == 0) continue;
            var byCaster = x.Effects.Where(s => s.Kind == EffectKind.Debuff).ToLookup(s => s.Caster);
            foreach (var p in x.Everyone)
            {
                var (a, b) = Spans.Uptime(byCaster[p.Entity], windows);
                var name = NameOf(p);
                var old = sum.GetValueOrDefault(name);
                sum[name] = (old.Covered + a, old.Window + b);
            }
        }
        var rows = new List<RowView>();
        long longest = 0;
        foreach (var c in f.Everyone)
        {
            if (!sum.TryGetValue(NameOf(c), out var u)) continue;
            var (covered, window) = u;
            longest = Math.Max(longest, window);
            if (covered <= 0 || window <= 0) continue;
            var share = Math.Clamp(covered / (double)window, 0, 1);
            rows.Add(new RowView(c.Entity, NameOf(c), ClassOf(c), c.IsSelf, (long)Math.Round(share * UptimeScale), 0, share, c.Deaths)
                { Power = _e.Power(c.Entity), Server = _e.Server(c.Entity) });
        }
        rows.Sort((a, b) => b.Value != a.Value ? b.Value.CompareTo(a.Value) : string.Compare(a.Name, b.Name, StringComparison.CurrentCulture));
        return new FightView(info, Mode.Debuffs, rows, longest, 0);
    }

    /// <summary>The scale of <see cref="RowView.Value"/> in the debuffs tab: 10,000 = up all the time.</summary>
    public const int UptimeScale = 10_000;

    private sealed class EffectAcc(uint buff, EffectKind kind, string? from)
    {
        public uint Buff { get; } = buff;
        public EffectKind Kind { get; } = kind;
        public string? From { get; } = from;
        public int Applications, Targets;
        public long Covered, Window, Damage;
    }

    /// <summary>Adds the effects of one player in one fight: uptime from the spans, the rest from the totals.</summary>
    private void Effects(Fight f, Combatant c, Mode mode, Dictionary<(uint, EffectKind, string?), EffectAcc> acc)
    {
        var from = f.StartMs;
        var to = f.EndMs(_now);
        if (mode is Mode.Buffs or Mode.Debuffs)
        {
            var mine = f.Effects.Where(s => s.Caster == c.Entity).ToLookup(s => (s.Buff, s.Kind));
            List<DebuffWindow>? windows = null;
            foreach (var st in c.Given.Values)
            {
                if (st.Kind is not (EffectKind.Party or EffectKind.Debuff) || mode == Mode.Debuffs && st.Kind != EffectKind.Debuff) continue;
                var spans = mine[(st.Buff, st.Kind)].ToList();
                long covered = 0, window = 0;
                switch (st.Kind)
                {
                    case EffectKind.Party:
                        // averaged over the players who got it (a group buff reaches only its group in a raid)
                        foreach (var o in spans.Select(s => s.Target).Distinct().Where(t => f.Find(t) is not null))
                        {
                            covered += Spans.Covered(spans.Where(s => s.Target == o), from, to);
                            window += to - from;
                        }
                        break;
                    case EffectKind.Debuff when mode == Mode.Debuffs:
                        // the debuffs tab: on the boss, as its ranking (the bosses, else the enemy hit hardest)
                        (covered, window) = Spans.Uptime(spans, windows ??= DebuffWindows(f));
                        break;
                    case EffectKind.Debuff:
                        // on its main target: the enemy that took the most damage, while it was in the fight
                        var main = spans.Select(s => f.Enemies.GetValueOrDefault(s.Target)).OfType<Enemy>().Distinct()
                            .MaxBy(e => e.Damage);
                        if (main is null) break;
                        var a = Math.Max(from, main.FirstMs > 0 ? main.FirstMs : from);
                        var b = main.Dead && main.DiedMs > 0 ? Math.Min(to, main.DiedMs) : to;
                        covered = Spans.Covered(spans.Where(s => s.Target == main.Entity), a, b);
                        window = Math.Max(0, b - a);
                        break;
                }
                var e = Acc(acc, st.Buff, st.Kind, null);
                e.Applications += st.Applications;
                e.Targets = Math.Max(e.Targets, st.Targets.Count);
                e.Covered += covered;
                e.Window += window;
                e.Damage += st.DamageUnder;
            }
            return;
        }
        var held = f.Effects.Where(s => s.Target == c.Entity).ToList();
        foreach (var ((buff, caster), st) in c.Got)
        {
            var spans = held.Where(s => s.Buff == buff && (st.Kind == EffectKind.Enemy ? s.Kind == EffectKind.Enemy : s.Caster == caster));
            var giver = st.Kind switch
            {
                EffectKind.Enemy => st.From is { Length: > 0 } n && !n.StartsWith('?') ? n : L.T("Enemy", "Gegner"),
                EffectKind.Self => L.T("self", "selbst"),
                _ => f.Find(caster) is { } p ? NameOf(p)
                    : _e.Name(caster) is { } n ? Shown(n, _e.Class(caster), caster == _e.Self) : "#" + caster,
            };
            var e = Acc(acc, buff, st.Kind, giver);
            e.Applications += st.Applications;
            e.Targets = 1;
            e.Covered += Spans.Covered(spans, from, to);
            e.Window += to - from;
            e.Damage += st.DamageUnder;
        }
    }

    private static EffectAcc Acc(Dictionary<(uint, EffectKind, string?), EffectAcc> acc, uint buff, EffectKind kind, string? from)
    {
        if (!acc.TryGetValue((buff, kind, from), out var a)) acc[(buff, kind, from)] = a = new EffectAcc(buff, kind, from);
        return a;
    }

    /// <summary>Name of a buff: a class effect's own name (Bloodlust), else its skill (effect id / 10), else the id itself.</summary>
    private string EffectName(uint buff) =>
        ClassEffects.Name(buff) ?? data.SkillName(buff / 10) ?? data.SkillName(buff) ?? "#" + buff;

    public string BuffLabel(uint buff) => EffectName(buff);

    private static SkillRow Row(SkillStats s, string name, long total, double seconds) =>
        new(s.Code, name, s.Periodic, s.Total, total > 0 ? s.Total / (double)total : 0, s.Total / seconds, s.Hits, s.Crits,
            s.Back, s.Front, s.Perfect, s.Double, s.Multi, s.Misses, s.Blocks, s.Parries, s.Max, s.Min == long.MaxValue ? 0 : s.Min);

    private string Label(uint code, bool periodic, Mode mode)
    {
        var name = data.Mechanic(code)?.Name ?? data.SkillName(code)
                   ?? (Skills.IsTheostone(code) ? L.T("Theostone #", "Theostein #") + code % 1000
                       : Skills.IsNpcSkill(code) ? L.T("Attack", "Angriff") + " #" + code % 1000
                       : "Skill #" + code);
        // many boss skills are only called "Attack" in the game data: the number keeps them apart
        if (Skills.IsNpcSkill(code) && name is "Attack" or "Angriff" or "Attacke") name += " #" + code % 1000;
        return periodic ? name + (mode == Mode.Healing ? " (HoT)" : " (DoT)") : name;
    }

    private Fight? Resolve(int id) => id switch
    {
        Follow => _cur ?? (_fights.Count > 0 ? _fights[^1] : null),
        Total => _fights.Count > 0 ? Merged() : null,
        _ => _fights.FirstOrDefault(f => f.Id == id),
    };

    private FightView ViewOf(Fight f, Mode mode)
    {
        var info = Info(f);
        var seconds = Math.Max(1.0, info.DurationMs / 1000.0);
        if (mode == Mode.Debuffs) return DebuffView(f, info);
        if (mode == Mode.BuffsReceived) mode = Mode.Damage;
        var players = mode == Mode.Buffs
            ? f.Everyone.Where(c => c.Support > 0).ToList()
            : f.Players.Values.Where(c => c.Value(mode) > 0 || (mode == Mode.Damage && c.Dealt.Count > 0)).ToList();
        // buffs: the part of the party's damage that was dealt under someone's buffs and debuffs
        var total = mode == Mode.Buffs ? f.Players.Values.Sum(c => c.Damage) : players.Sum(c => c.Value(mode));
        var rows = new List<RowView>();
        long otherValue = 0, otherBoss = 0;
        var others = 0;
        // damage tab: each player's damage on the boss against its max HP (loot), and the damage of the last seconds
        var boss = mode == Mode.Damage && f.Id != Total && f.TestSeconds == 0 ? MainBoss(f) : null;
        var damage = mode == Mode.Damage && f.Id != Total;
        foreach (var c in players)
        {
            var share = total > 0 ? c.Value(mode) / (double)total : 0;
            var onBoss = boss is null ? 0 : c.OnEnemy.GetValueOrDefault(boss.Entity);
            // skill effects whose player is unknown (their cast was not in the stream): one line instead of many
            if (!c.IsSelf && c.Name is null && _e.Name(c.Entity) is null && share < 0.01 && f.Players.Count > 2)
            {
                otherValue += c.Value(mode);
                otherBoss += onBoss;
                others++;
                continue;
            }
            rows.Add(new RowView(c.Entity, NameOf(c), ClassOf(c), c.IsSelf, c.Value(mode), c.Value(mode) / seconds, share, c.Deaths)
            {
                Power = _e.Power(c.Entity), Server = _e.Server(c.Entity),
                BossShare = boss is null ? double.NaN : onBoss / (double)boss.MaxHp,
                Now = damage ? RecentRate(f, c.Series(Mode.Damage), NowSeconds) : double.NaN,
            });
        }
        rows.Sort((a, b) => b.Value != a.Value ? b.Value.CompareTo(a.Value) : string.Compare(a.Name, b.Name, StringComparison.CurrentCulture));
        if (others > 0)
            rows.Add(new RowView(0, L.T($"Others ({others})", $"Sonstige ({others})"), 0, false, otherValue, otherValue / seconds,
                total > 0 ? otherValue / (double)total : 0, 0) { BossShare = boss is null ? double.NaN : otherBoss / (double)boss.MaxHp });
        return new FightView(info, mode, rows, total, total / seconds);
    }

    /// <summary>Amount per second over the last <paramref name="seconds"/> s of a running fight (NaN when it is over).</summary>
    private double RecentRate(Fight f, List<long> series, int seconds)
    {
        if (!f.Active) return double.NaN;
        var first = f.Second(Math.Max(_now - seconds * 1000L, f.StartMs));
        var last = f.Second(_now);
        long sum = 0;
        for (var i = first; i <= last && i < series.Count; i++) sum += series[i];
        var span = (_now - (f.StartMs + first * 1000L)) / 1000.0;
        return span >= 1 ? sum / span : double.NaN;
    }

    private FightInfo Info(Fight f)
    {
        var zone = f.Id == Total ? "" : data.ZoneName(f.Zone)
            ?? (GameData.IsInstance(f.Zone) ? L.T("Instance ", "Instanz ") + f.Zone : L.T("Open world", "Offene Welt"));
        var title = f.Id == Total
            ? L.T("All fights", "Alle Kämpfe") + $" ({_fights.Count})"
            : f.TestSeconds > 0 ? $"DPS test {f.TestSeconds} s"
            : f.Title(L.T("Fight ", "Kampf ") + f.Id);
        var bar = f.Id == Total ? null : BossOf(f);
        if (Streamer && f.Id != Total && !f.HasBoss && f.Enemies.Values.Any(e => e.Player))
            title = L.T("Enemy players", "Gegnerische Spieler");
        var boss = f.Id == Total ? null : f.Enemies.Values.Where(e => e.Boss && e.MaxHp > 0).MaxBy(e => e.Damage);
        return new FightInfo(f.Id, title, zone, f.StartMs, f.DurationMs(_now), f.Active, f.HasBoss, f.Players.Values.Sum(c => c.Damage),
            bar?.Fraction, f.Players.Count, bar) { BossCode = boss?.Code ?? 0, ZoneId = f.Zone, TestSeconds = f.TestSeconds };
    }

    /// <summary>The boss of a fight: the living one the party hit hardest (else the one hit hardest), its HP and the time
    /// to kill it at the damage of the last <see cref="KillWindowSeconds"/> seconds.</summary>
    private BossView? BossOf(Fight f)
    {
        var boss = MainBoss(f);
        if (boss is null) return null;
        // the HP the game sends; before the first update: what the counted damage left
        var hp = boss.Dead ? 0 : boss.Hp >= 0 ? Math.Min(boss.Hp, boss.MaxHp) : Math.Max(0, boss.MaxHp - boss.Damage);
        double? eta = null;
        var rate = 0.0;
        if (f.Active && f.ResetMs == 0 && !boss.Dead && hp > 0 && boss.FirstMs > 0)
        {
            var since = KillWindowSeconds > 0 ? Math.Max(_now - KillWindowSeconds * 1000L, boss.FirstMs) : boss.FirstMs;
            var first = f.Second(since);
            var last = f.Second(_now);
            long sum = 0;
            for (var i = first; i <= last && i < boss.PerSecond.Count; i++) sum += boss.PerSecond[i];
            var span = (_now - (f.StartMs + first * 1000L)) / 1000.0;
            if (span >= 3)
            {
                rate = sum / span;
                if (rate > 0) eta = hp / rate;
            }
        }
        return new BossView(boss.Name ?? "Boss", hp, boss.MaxHp, Math.Clamp(hp / (double)boss.MaxHp, 0, 1), boss.Dead, eta, rate)
        {
            EnrageSeconds = EnrageTimers.Of(boss.Code),
            ElapsedSeconds = f.DurationMs(_now) / 1000.0,
            NowDps = boss.Dead ? double.NaN : RecentRate(f, boss.PerSecond, NowSeconds),
        };
    }

    /// <summary>The boss of a fight: the living one the party hit hardest, else the one hit hardest (null: none with HP).</summary>
    private static Enemy? MainBoss(Fight f)
    {
        var bosses = f.Enemies.Values.Where(e => e.Boss && e.MaxHp > 0).ToList();
        return bosses.Where(e => !e.Dead).MaxBy(e => e.Damage) ?? bosses.MaxBy(e => e.Damage);
    }

    /// <summary>Name to show: the character name (streamer mode: class and number), else "You" or class and id.</summary>
    private string NameOf(Combatant c)
    {
        var name = c.Name ?? _e.Name(c.Entity);
        if (name is not null) return Shown(name, ClassOf(c), c.IsSelf || c.Entity == _e.Self);
        if (c.IsSelf || c.Entity == _e.Self) return L.T("You", "Du");
        return ClassInfo.Name(ClassOf(c)) + " #" + c.Entity;
    }

    /// <summary>The character name without streamer aliases (history, merging fights).</summary>
    private string RealName(Combatant c)
    {
        var name = c.Name ?? _e.Name(c.Entity);
        if (name is not null) return name;
        if (c.IsSelf || c.Entity == _e.Self) return L.T("You", "Du");
        return ClassInfo.Name(ClassOf(c)) + " #" + c.Entity;
    }

    /// <summary>Streamer mode: the same character keeps its alias (class and number) for the whole session.</summary>
    private string Shown(string real, int cls, bool self)
    {
        if (!Streamer) return real;
        if (self) return L.T("You", "Du");
        if (!_aliases.TryGetValue(real, out var a))
        {
            var n = _aliasCount[cls] = _aliasCount.GetValueOrDefault(cls) + 1;
            _aliases[real] = a = (cls, n);
        }
        return $"{ClassInfo.Name(a.Class)} {a.N}";
    }

    /// <summary>A name as the views show it (streamer mode applies).</summary>
    public string Display(string real, int cls, bool self)
    {
        lock (_gate) return Shown(real, cls, self);
    }

    private int ClassOf(Combatant c) => c.Class > 0 ? c.Class : _e.Class(c.Entity);

    /// <summary>All fights as one: players by name, durations added up, the per-second series one after another.</summary>
    private Fight Merged()
    {
        var all = new Fight(Total, 0, 0) { Active = false };
        long offset = 0;
        foreach (var f in _fights)
        {
            var duration = f.DurationMs(_now);
            foreach (var c in f.Everyone)
            {
                var name = RealName(c);
                var m = all.Players.Values.FirstOrDefault(p => p.Name == name);
                if (m is null)
                {
                    m = new Combatant(c.Entity) { Name = name, Class = ClassOf(c), IsSelf = c.IsSelf };
                    all.Players[c.Entity + (uint)all.Players.Count * 10_000_000u] = m;
                }
                m.IsSelf |= c.IsSelf;
                m.Support += c.Support;
                m.Buffed += c.Buffed;
                Combatant.AddSeries(m.SupportPerSecond, c.SupportPerSecond, (int)(offset / 1000));
                m.MergeEffects(c, keepCaster: false);
                foreach (var cast in c.Casts) m.Casts.Add(cast with { Ms = cast.Ms + (int)offset });
                m.Damage += c.Damage;
                m.Healing += c.Healing;
                m.Taken += c.Taken;
                m.Deaths += c.Deaths;
                for (var k = 0; k < 3; k++)
                {
                    var src = c.Table((Mode)k);
                    var dst = m.Table((Mode)k);
                    foreach (var (key, s) in src)
                    {
                        if (!dst.TryGetValue(key, out var d)) dst[key] = d = new SkillStats(s.Code, s.Periodic);
                        d.Merge(s);
                    }
                    Combatant.AddSeries(m.PerSecond[k], c.PerSecond[k], (int)(offset / 1000));
                }
            }
            foreach (var en in f.Enemies.Values)
                all.Enemies[en.Entity + (uint)all.Enemies.Count * 10_000_000u] = en;
            foreach (var d in f.DeathLog)
            {
                var who = f.Find(d.Entity);
                var merged = who is null ? null : all.Players.Values.FirstOrDefault(p => p.Name == RealName(who));
                // the players behind the lines are named now (the merged fight has other keys)
                var copy = new DeathRecord(merged?.Entity ?? d.Entity, d.TimeMs, d.FightMs + (int)offset)
                {
                    Skill = d.Skill, Source = PlayerShown(f, d.SourcePlayer, d.SourceClass, d.Source), KillingBlow = d.KillingBlow,
                    MaxHp = d.MaxHp,
                };
                copy.Lines.AddRange(d.Lines.Select(l => l with { Source = PlayerShown(f, l.Player, l.PlayerClass, l.Source), Player = 0 }));
                all.DeathLog.Add(copy);
            }
            offset += duration;
        }
        all.LastMs = offset;
        return all;
    }

    // ----- offline (report) -----------------------------------------------------------------------------------------

    /// <summary>The fights for the text report; call only when no packets arrive any more. <paramref name="end"/> false
    /// keeps the running fight running (preview of a moment in a fight).</summary>
    public IReadOnlyList<Fight> AllFights(bool end = true)
    {
        lock (_gate)
        {
            if (end) End();
            return _fights.ToList();
        }
    }

    public string PlayerName(Combatant c)
    {
        lock (_gate) return NameOf(c);
    }

    /// <summary>The character name of a combatant, null when the game has not sent one.</summary>
    public string? KnownName(Combatant c)
    {
        lock (_gate) return c.Name ?? _e.Name(c.Entity);
    }

    public string SkillLabel(uint code, bool periodic, Mode mode) => Label(code, periodic, mode);

    /// <summary>The character name without the streamer alias.</summary>
    public string RealNameOf(Combatant c)
    {
        lock (_gate) return RealName(c);
    }

    public int ClassOfPlayer(Combatant c)
    {
        lock (_gate) return ClassOf(c);
    }

    public GameData Data => data;
}
