namespace DpsMeter.Meter;

/// <summary>A strength or weakness of a raid member, with a weight for the order (bigger = more important).</summary>
public sealed record Finding(string Text, double Weight, string? Tip = null);

/// <summary>Why players died: a mechanic (or skill), how often, and what to do.</summary>
public sealed record CauseRow(string Name, uint Skill, int Deaths, int Players, MechanicKind Kind, string? Tip);

/// <summary>Whose fault a death was. <see cref="Group"/> and <see cref="Wipe"/> are not held against the player.</summary>
public enum DeathKind
{
    /// <summary>A mechanic one can dodge (data/mechanics.json "avoid").</summary>
    Mistake,
    /// <summary>Any other attack: the player's own death, but nobody has said yet how to avoid it.</summary>
    Individual,
    /// <summary>A hit meant for the tank.</summary>
    Tank,
    /// <summary>A mechanic the group failed: it hits everyone (a red orb nobody took).</summary>
    Group,
    /// <summary>In a wipe: most of the raid was dead or dying anyway.</summary>
    Wipe,
}

/// <summary>Deaths of one member by one cause: how many, and in which pulls (a pull twice for two deaths in it).</summary>
public sealed record DeathLine(string Cause, uint Skill, DeathKind Kind, IReadOnlyList<int> Pulls, string? Tip)
{
    public int Count => Pulls.Count;

    public bool Counts => Kind is not (DeathKind.Group or DeathKind.Wipe);

    public string KindText => Label(Kind);

    public static string Label(DeathKind kind) => kind switch
    {
        DeathKind.Mistake => L.T("own mistake", "eigener Fehler"),
        DeathKind.Individual => L.T("individual", "individuell"),
        DeathKind.Tank => L.T("tank hit", "Tank-Schlag"),
        DeathKind.Group => L.T("group mechanic", "Gruppen-Mechanik"),
        _ => L.T("not counted", "zählt nicht"),
    };

    /// <summary>"pull 4", "pulls 3, 4, 5", "pull 13 (2×)", "pulls 2, 13 (2×)".</summary>
    public string PullsText
    {
        get
        {
            var parts = Pulls.GroupBy(p => p).OrderBy(g => g.Key)
                .Select(g => g.Key.ToString(L.Culture) + (g.Count() > 1 ? $" ({g.Count()}×)" : "")).ToList();
            return (parts.Count == 1 ? L.T("pull ", "Pull ") : L.T("pulls ", "Pulls ")) + string.Join(", ", parts);
        }
    }
}

/// <summary>One raid member over the analysed pulls. <see cref="Deaths"/> are the own deaths (not in a wipe, not by a
/// group mechanic); <see cref="AllDeaths"/> counts every death.</summary>
public sealed record MemberReport(string Name, int Class, bool Self, int Pulls, int Kills, long Damage, double Dps,
    double DpsReference, string ReferenceLabel, int DpsRank, double Active, double ActiveReference, int Deaths, int AllDeaths,
    double DeathsReference, int AvoidableHits, double AvoidableReference, double Crit, double Back, double BackReference,
    string? MainBuff, double MainBuffUptime, double SupportShare, double Hps, double Consistency, bool Participating,
    IReadOnlyList<CauseRow> DeathCauses, IReadOnlyList<Finding> Strengths, IReadOnlyList<Finding> Weaknesses)
{
    public bool Tank => Class is 12;

    /// <summary>Every death of the member, by cause and whose fault it was, the most first.</summary>
    public IReadOnlyList<DeathLine> DeathLines { get; init; } = [];

    /// <summary>The member's best kill of each boss against all players worldwide of the class and CP (NotMeter); empty:
    /// no kill, or no board for it.</summary>
    public IReadOnlyList<GlobalRank> Global { get; init; } = [];

    /// <summary>"Ludra 61 %, Ketu 72 %" (worldwide, by boss).</summary>
    public string GlobalText => string.Join(", ", Global.Select(g => $"{g.Boss} {g.Rank.Percent} %"));
}

/// <summary>A member's best kill of a boss placed among all players worldwide (<see cref="DpsRank"/>).</summary>
public sealed record GlobalRank(string Boss, DpsRank Rank);

/// <summary>One pull: when, how long, the boss HP left (0: kill), and every member's damage per second while alive (by
/// the shown name). The rest tells the pull second by second for the pull view.</summary>
public sealed record PullInfo(int N, string Boss, long StartMs, long DurationMs, bool Kill, double HpLeft, int Deaths,
    IReadOnlyDictionary<string, double> Dps)
{
    /// <summary>Length of the timeline: the fight, or longer when the last deaths came after the last hit.</summary>
    public long TimelineMs { get; init; }

    /// <summary>Boss HP left at the end of every second (0..1, from the damage on it); empty: unknown.</summary>
    public IReadOnlyList<double> Hp { get; init; } = [];

    /// <summary>Damage of the whole party in every second.</summary>
    public IReadOnlyList<long> RaidDamage { get; init; } = [];

    /// <summary>Milliseconds into the pull from which the deaths are the wipe's (-1: no wipe).</summary>
    public int WipeMs { get; init; } = -1;

    public IReadOnlyList<PullMember> Members { get; init; } = [];

    /// <summary>Every death of the pull in order.</summary>
    public IReadOnlyList<PullDeath> DeathList { get; init; } = [];

    /// <summary>Known boss mechanics (and attacks that killed someone), one entry per wave.</summary>
    public IReadOnlyList<PullWave> Waves { get; init; } = [];

    /// <summary>What happened, in order: the pull told in lines.</summary>
    public IReadOnlyList<PullMoment> Moments { get; init; } = [];

    public int OwnDeaths => DeathList.Count(d => d.Counts);

    /// <summary>"kill", "wipe, 79.9 % HP left", "79.9 % HP left".</summary>
    public string ResultText => Kill ? L.T("kill", "Kill")
        : (WipeMs >= 0 ? L.T("wipe, ", "Wipe, ") : "") + L.T($"{Fmt.Pct(HpLeft)} HP left", $"{Fmt.Pct(HpLeft)} HP übrig");

    /// <summary>Boss HP left at a moment of the pull (NaN: unknown).</summary>
    public double HpAt(double ms)
    {
        if (Hp.Count == 0) return double.NaN;
        var s = (int)Math.Floor(ms / 1000.0);
        if (s < 0) return 1;
        if (s >= Hp.Count) return Hp[^1];
        // within the second: from the value before to the one at its end
        var before = s == 0 ? 1 : Hp[s - 1];
        return before + (Hp[s] - before) * (ms / 1000.0 - s);
    }

    /// <summary>Damage per second of the party over the <paramref name="window"/> seconds up to <paramref name="second"/>.</summary>
    public double RaidDps(int second, int window = 5)
    {
        long sum = 0;
        var n = 0;
        for (var s = Math.Max(0, second - window + 1); s <= second && s < RaidDamage.Count; s++, n++) sum += RaidDamage[s];
        return n > 0 ? sum / (double)n : 0;
    }
}

/// <summary>One player in one pull. <see cref="Dps"/>: damage per second while alive; <see cref="BossShare"/>: part of
/// the boss's max HP (NaN: no boss HP known); <see cref="MechanicHits"/>: hits by mechanics one can dodge before a wipe.</summary>
public sealed record PullMember(string Name, int Class, bool Self, long Damage, double Dps, double Hps, double BossShare,
    double Active, int Deaths, int OwnDeaths, int MechanicHits)
{
    /// <summary>Per second of the pull: dead (until the next own action), and a key pressed.</summary>
    public IReadOnlyList<bool> Dead { get; init; } = [];
    public IReadOnlyList<bool> Acting { get; init; } = [];

    /// <summary>Every hit by a mechanic one can dodge (a few seconds of the same mechanic are one): when and which.</summary>
    public IReadOnlyList<(int Ms, string Mechanic)> MechanicMs { get; init; } = [];
}

/// <summary>A death in a pull: when, who, by what and whose fault, with the hits and heals of the seconds before it
/// (oldest first).</summary>
public sealed record PullDeath(int Ms, string Name, int Class, string Cause, uint Skill, DeathKind Kind, string Source,
    long KillingBlow, long MaxHp, string? Tip, IReadOnlyList<RecapRow> Recap)
{
    public bool Counts => Kind is not (DeathKind.Group or DeathKind.Wipe);
}

/// <summary>A boss mechanic (or an attack that killed) in a pull: the hits of it on players within a few seconds.</summary>
public sealed record PullWave(int Ms, int EndMs, string Name, uint Skill, MechanicKind Kind, bool Known, IReadOnlyList<string> Hit,
    IReadOnlyList<string> Killed, long Damage);

public enum MomentKind { Start, Hp, Mechanic, Death, Wipe, Kill, End }

/// <summary>A line of "what happened": <see cref="Death"/> is the index in <see cref="PullInfo.DeathList"/> (-1: none),
/// <see cref="Class"/> the class of the player it is about (0: none).</summary>
public sealed record PullMoment(int Ms, MomentKind Kind, string Text, string? Detail = null, int Class = 0, int Death = -1,
    DeathKind DeathKind = DeathKind.Individual, MechanicKind Mechanic = MechanicKind.Other);

/// <summary>The analysis of several pulls (a raid evening, one boss, or a dungeon run).</summary>
public sealed record RaidReport(string Title, string Zone, int Pulls, int Kills, double BestHpLeft, long FightMs,
    IReadOnlyList<MemberReport> Members, IReadOnlyList<CauseRow> Causes, IReadOnlyList<string> Bosses, IReadOnlyList<string> Notes,
    int WipeDeaths)
{
    public IReadOnlyList<PullInfo> PullList { get; init; } = [];
}

/// <summary>
/// Strengths and weaknesses of every member of a raid over its boss pulls. Every member is compared with the others:
/// damage per second while alive with the same class (else with the damage dealers of the raid), active time (seconds
/// with a skill use), own deaths per pull (deaths in a wipe and by group mechanics are the group's), hits by mechanics one
/// can dodge (data/mechanics.json), back attacks for melee, the main party buff of chanters, and how steady the damage is
/// from pull to pull. Only differences that matter make it into the lists, the biggest first.
/// </summary>
public static class RaidAnalysis
{
    /// <summary>Pulls shorter than this (resets, a wrong pull) do not count.</summary>
    public const int MinPullMs = 20_000;

    /// <summary>A wipe: from the moment this part of the raid is dead (minus a few seconds) every death is the group's.</summary>
    private const double WipeShare = 0.7;

    /// <summary>Hits of the same mechanic on the same player within this time are one hit (ticks, several waves).</summary>
    private const int SameHitMs = 3_000;

    /// <summary>Hits of the same mechanic with gaps up to this are one wave of it.</summary>
    private const int WaveGapMs = 3_000;

    /// <summary>A pull while it is analysed: what the pull view needs later, when the shown names are fixed.</summary>
    private sealed class PullAcc(Fight f, bool kill, double left, int wipeAt, Enemy? boss, Dictionary<string, double> dps)
    {
        public readonly Fight F = f;
        public readonly bool Kill = kill;
        public readonly double Left = left;
        public readonly int WipeAt = wipeAt;
        public readonly Enemy? Boss = boss;
        public readonly Dictionary<string, double> Dps = dps;
        /// <summary>Cause and whose fault of every death of a counted member.</summary>
        public readonly Dictionary<DeathRecord, (string Cause, DeathKind Kind, string? Tip)> Why = new();
    }

    private sealed class Acc(string name, int cls, bool self)
    {
        public string Name { get; } = name;
        public int Class = cls;
        public bool Self = self;
        public int Pulls, Kills, Deaths, AllDeaths, EarlyDeaths, AvoidableHits;
        public long Damage, Healing, Support, PartyDamage, AliveMs, ActiveMs, FightMs;
        public int Hits, Crits, Back;
        public readonly List<double> PullDps = new();
        public readonly Dictionary<string, (double Sum, int N)> Buffs = new();
        public readonly Dictionary<string, (uint Skill, int N, MechanicKind Kind, string? Tip)> Causes = new();
        public readonly Dictionary<string, int> AvoidableBy = new();
        public readonly List<(int Pull, string Cause, uint Skill, DeathKind Kind, string? Tip)> DeathList = new();
        /// <summary>Best kill per boss code: damage per second of the whole fight (as NotMeter counts it), and the combat
        /// power at the time.</summary>
        public readonly Dictionary<uint, (string Boss, double Dps, long Power)> BestKill = new();
    }

    /// <summary>Boss pulls of <paramref name="fights"/> (optionally only one boss) analysed. With <paramref name="global"/>
    /// the damage of the kills is compared with all players worldwide of the same class and CP instead of the raid.</summary>
    public static RaidReport Analyze(MeterEngine engine, IReadOnlyList<Fight> fights, string? boss = null, IDpsBenchmarks? global = null)
    {
        var data = engine.Data;
        var pulls = fights.Where(IsPull).Where(f => boss is null || BossName(f) == boss).ToList();
        var members = new Dictionary<string, Acc>();
        var causes = new Dictionary<string, (uint Skill, int N, HashSet<string> Who, MechanicKind Kind, string? Tip)>();
        var kills = 0;
        var wipeDeaths = 0;
        var pullRows = new List<PullAcc>();
        var best = 1.0;
        long total = 0;
        foreach (var f in pulls)
        {
            var bossEnemy = f.Enemies.Values.Where(e => e.Boss && e.MaxHp > 0).MaxBy(e => e.Damage);
            var killed = bossEnemy is { Dead: true };
            if (killed) kills++;
            // from the damage on it (matches the HP it lost, see the report's check): after a wipe the game resets its HP
            var left = bossEnemy is null ? 1 : killed ? 0 : Math.Clamp(1 - bossEnemy.Damage / (double)bossEnemy.MaxHp, 0, 1);
            best = Math.Min(best, left);
            var duration = f.DurationMs(0);
            total += duration;
            var party = f.Players.Values.Sum(c => c.Damage);
            var wipeAt = killed ? int.MaxValue : WipeMoment(f);
            var pullDps = new Dictionary<string, double>();
            var acc = new PullAcc(f, killed, left, wipeAt, bossEnemy, pullDps);
            pullRows.Add(acc);
            var pullNo = pullRows.Count; // as in the pull list (1, 2, …)
            foreach (var c in f.Players.Values)
            {
                if (c.Damage <= 0 && c.Healing <= 0 && c.Casts.Count == 0) continue;
                var real = engine.RealNameOf(c);
                if (!members.TryGetValue(real, out var m)) members[real] = m = new Acc(real, engine.ClassOfPlayer(c), c.IsSelf);
                if (m.Class == 0) m.Class = engine.ClassOfPlayer(c);
                m.Self |= c.IsSelf;
                m.Pulls++;
                if (killed) m.Kills++;
                m.Damage += c.Damage;
                m.Healing += c.Healing;
                m.Support += c.Support;
                m.PartyDamage += party;
                m.FightMs += duration;
                foreach (var s in c.Dealt.Values.Where(s => !s.Periodic))
                {
                    m.Hits += s.Hits;
                    m.Crits += s.Crits;
                    m.Back += s.Back;
                }
                var deaths = f.DeathLog.Where(d => d.Entity == c.Entity).ToList();
                var (alive, active) = Activity(c, deaths, duration);
                m.AliveMs += alive;
                m.ActiveMs += active;
                if (alive >= 15_000) m.PullDps.Add(c.Damage / (alive / 1000.0));
                pullDps[real] = alive > 0 ? c.Damage / (alive / 1000.0) : 0;
                if (killed && bossEnemy is { Code: > 0 } be && c.Damage > 0 && duration > 0)
                {
                    var fightDps = c.Damage / (duration / 1000.0);
                    if (!m.BestKill.TryGetValue(be.Code, out var bk) || fightDps > bk.Dps)
                        m.BestKill[be.Code] = (be.Name ?? "", fightDps, engine.PowerOf(c));
                }
                foreach (var d in deaths)
                {
                    m.AllDeaths++;
                    var mech = d.Skill != 0 ? data.Mechanic(d.Skill) : null;
                    var label = d.Skill != 0 ? engine.SkillLabel(d.Skill, false, Mode.Taken) : L.T("unknown", "unbekannt");
                    var kind = mech?.Kind ?? MechanicKind.Other;
                    if (!causes.TryGetValue(label, out var rc)) rc = (d.Skill, 0, new HashSet<string>(), kind, mech?.Tip);
                    rc.Who.Add(real);
                    causes[label] = rc with { N = rc.N + 1 };
                    // a group mechanic stays one when it wiped the raid (a red orb kills everyone)
                    var why = kind == MechanicKind.Group ? DeathKind.Group
                        : d.FightMs >= wipeAt ? DeathKind.Wipe
                        : kind switch
                        {
                            MechanicKind.Avoidable => DeathKind.Mistake,
                            MechanicKind.Tank => DeathKind.Tank,
                            _ => DeathKind.Individual,
                        };
                    m.DeathList.Add((pullNo, label, d.Skill, why, mech?.Tip));
                    acc.Why[d] = (label, why, mech?.Tip);
                    // the group's deaths: in a wipe, or by a mechanic the group failed
                    if (d.FightMs >= wipeAt || kind == MechanicKind.Group)
                    {
                        wipeDeaths++;
                        continue;
                    }
                    m.Deaths++;
                    if (d.FightMs < 30_000) m.EarlyDeaths++;
                    var cur = m.Causes.GetValueOrDefault(label);
                    m.Causes[label] = (d.Skill, cur.N + 1, kind, mech?.Tip);
                }
                if (m.Class == 18 && engine.Detail(f.Id, c.Entity, null, Mode.Buffs) is { } bd)
                    foreach (var e in bd.Effects.Where(e => e.Kind == EffectKind.Party && !double.IsNaN(e.Uptime) && e.Targets > 1))
                    {
                        var cur = m.Buffs.GetValueOrDefault(e.Name);
                        m.Buffs[e.Name] = (cur.Sum + e.Uptime, cur.N + 1);
                    }
            }
            // dodgeable mechanics: one hit per mechanic and player within a few seconds
            var last = new Dictionary<(uint, string), int>();
            foreach (var h in f.TakenLog)
            {
                if (data.Mechanic(h.Skill) is not { Avoidable: true } mech || h.Ms >= wipeAt || f.Find(h.Victim) is not { } victim) continue;
                if (last.TryGetValue((h.Victim, mech.Name), out var at) && h.Ms - at < SameHitMs) continue;
                last[(h.Victim, mech.Name)] = h.Ms;
                if (!members.TryGetValue(engine.RealNameOf(victim), out var m)) continue;
                m.AvoidableHits++;
                m.AvoidableBy[mech.Name] = m.AvoidableBy.GetValueOrDefault(mech.Name) + 1;
            }
        }

        var list = members.Values.Where(m => m.Pulls > 0).ToList();
        double Dps(Acc m) => m.AliveMs > 0 ? m.Damage / (m.AliveMs / 1000.0) : 0;
        double ActiveOf(Acc m) => m.AliveMs > 0 ? Math.Clamp(m.ActiveMs / (double)m.AliveMs, 0, 1) : 0;
        double PerPull(int n, Acc m) => n / (double)Math.Max(1, m.Pulls);
        // who really took part: busy at least half of the time alive and some damage or healing (else: away, other group)
        var allMedian = Median(list.Select(Dps));
        bool Takes(Acc m) => ActiveOf(m) >= 0.5 && (Dps(m) >= 0.2 * allMedian || m.Class == 17 && m.Healing > 0);
        var part = list.Where(Takes).ToList();
        // damage dealers: not the healers and not the tanks, for the reference without class peers
        var dealers = part.Where(m => m.Class is not (12 or 17)).ToList();
        var dealerMedian = Median(dealers.Select(Dps));
        var activeMedian = Median(part.Select(ActiveOf));
        var deathMedian = Median(part.Select(m => PerPull(m.Deaths, m)));
        var avoidMedian = Median(part.Where(m => m.Class != 12).Select(m => PerPull(m.AvoidableHits, m)));
        var supportMedian = Median(part.Where(m => m.Class is 17 or 18).Select(m => m.PartyDamage > 0 ? m.Support / (double)m.PartyDamage : 0));
        var ranking = part.OrderByDescending(Dps).Select(m => m.Name).ToList();

        var reports = new List<MemberReport>();
        foreach (var m in list)
        {
            var takes = part.Contains(m);
            var peers = part.Where(o => o != m && o.Class == m.Class && o.Class != 0).ToList();
            var reference = peers.Count > 0 ? Median(peers.Select(Dps)) : dealerMedian;
            var refLabel = peers.Count > 0 ? L.T("the class average", "dem Klassenschnitt") : L.T("the raid median", "dem Raid-Median");
            var dps = Dps(m);
            var active = ActiveOf(m);
            var back = m.Hits > 0 ? m.Back / (double)m.Hits : 0;
            var backPeers = peers.Where(o => o.Hits > 50).ToList();
            var backRef = m.Class is 11 or 13 && backPeers.Count > 0 ? Median(backPeers.Select(o => o.Back / (double)o.Hits)) : double.NaN;
            var mainBuff = m.Buffs.Where(kv => kv.Value.N > 0).Select(kv => (kv.Key, Uptime: kv.Value.Sum / kv.Value.N))
                .OrderByDescending(x => x.Uptime).FirstOrDefault();
            var consistency = m.PullDps.Count >= 4 ? Cv(m.PullDps) : double.NaN;
            var supportShare = m.PartyDamage > 0 ? m.Support / (double)m.PartyDamage : 0;
            var display = engine.Display(m.Name, m.Class, m.Self);
            var worldwide = global is null ? [] : m.BestKill
                .Select(kv => global.Board(kv.Key, m.Class, kv.Value.Power) is { } board ? new GlobalRank(kv.Value.Boss, board.Rank(kv.Value.Dps)) : null)
                .OfType<GlobalRank>().OrderByDescending(g => g.Rank.Players).ToList();
            var strengths = new List<Finding>();
            var weaknesses = new List<Finding>();

            if (!takes)
            {
                weaknesses.Add(new Finding(L.T($"Hardly took part: {Pct(active)} active time, {Fmt.Compact(m.Damage)} damage",
                    $"Kaum beteiligt: {Pct(active)} Aktivzeit, {Fmt.Compact(m.Damage)} Schaden"), 50,
                    L.T("away, disconnected, or in the other group?", "weg, Verbindung verloren oder in der anderen Gruppe?")));
            }
            else
            {
                // damage
                var rank = ranking.IndexOf(m.Name) + 1;
                if (rank == 1 && part.Count >= 4)
                    strengths.Add(new Finding(L.T($"Highest damage of the raid ({Fmt.Compact(dps)}/s while alive)",
                        $"Höchster Schaden im Raid ({Fmt.Compact(dps)}/s solange am Leben)"), 60));
                if (worldwide.Count > 0)
                {
                    if (m.Class != 17) GlobalFindings(m.Class, worldwide, strengths, weaknesses);
                }
                else if (reference > 0 && dps > 0 && m.Class != 17 && (peers.Count > 0 || m.Class is not 12))
                {
                    var r = dps / reference - 1;
                    if (r >= 0.10)
                        strengths.Add(new Finding(L.T($"Damage {Pct(r)} above {refLabel}", $"Schaden {Pct(r)} über {refLabel}"), 40 + r * 60));
                    else if (r <= -0.15 && m.Class != 12)
                        weaknesses.Add(new Finding(L.T($"Damage {Pct(-r)} below {refLabel} ({Fmt.Compact(dps)}/s instead of {Fmt.Compact(reference)}/s)",
                                $"Schaden {Pct(-r)} unter {refLabel} ({Fmt.Compact(dps)}/s statt {Fmt.Compact(reference)}/s)"), 40 - r * 60,
                            L.T("compare the rotation tab with a stronger player of the class", "den Rotation-Reiter mit einem stärkeren Spieler der Klasse vergleichen")));
                }
                // active time
                if (!double.IsNaN(activeMedian))
                {
                    if (active >= 0.9 && active >= activeMedian + 0.03)
                        strengths.Add(new Finding(L.T($"Always busy: {Pct(active)} active time", $"Immer in Aktion: {Pct(active)} Aktivzeit"),
                            25 + (active - activeMedian) * 200));
                    else if (active <= activeMedian - 0.07)
                        weaknesses.Add(new Finding(L.T($"Gaps in the rotation: {Pct(active)} active time (raid median {Pct(activeMedian)})",
                                $"Lücken in der Rotation: {Pct(active)} Aktivzeit (Raid-Median {Pct(activeMedian)})"), 30 + (activeMedian - active) * 300,
                            L.T("fewer pauses: use skills while moving, keep the cooldowns rolling", "weniger Pausen: auch beim Laufen Skills nutzen, Abklingzeiten durchziehen")));
                }
                // deaths (own ones)
                var dpp = PerPull(m.Deaths, m);
                if (m.Deaths == 0 && m.Pulls >= 3)
                    strengths.Add(new Finding(L.T($"No own death in {m.Pulls} pulls", $"Kein eigener Tod in {m.Pulls} Pulls"), 45 + m.Pulls));
                else if (m.Deaths >= 3 && dpp >= Math.Max(0.3, deathMedian * 1.5))
                    weaknesses.Add(new Finding(L.T($"Dies often: {m.Deaths} own deaths in {Fmt.Pulls(m.Pulls)} (raid median {Num(deathMedian)} per pull)",
                        $"Stirbt oft: {m.Deaths} eigene Tode in {Fmt.Pulls(m.Pulls)} (Raid-Median {Num(deathMedian)} pro Pull)"), 45 + (dpp - deathMedian) * 40));
                foreach (var cause in m.Causes.Where(kv => kv.Value.Kind == MechanicKind.Avoidable && kv.Value.N >= 2)
                             .OrderByDescending(kv => kv.Value.N).Take(2))
                    weaknesses.Add(new Finding(L.T($"Died {cause.Value.N}× to {cause.Key}", $"{cause.Value.N}× an {cause.Key} gestorben"),
                        35 + cause.Value.N * 6, cause.Value.Tip));
                if (m.EarlyDeaths >= 2)
                    weaknesses.Add(new Finding(L.T($"Dies early: {m.EarlyDeaths}× in the first 30 s of a pull", $"Stirbt früh: {m.EarlyDeaths}× in den ersten 30 s eines Pulls"),
                        28 + m.EarlyDeaths * 4, L.T("the opening is always the same: learn it with the announcer", "die Eröffnung ist immer gleich: mit dem Ansager einüben")));
                // mechanics
                if (m.Class != 12 && !double.IsNaN(avoidMedian))
                {
                    var app = PerPull(m.AvoidableHits, m);
                    if (avoidMedian >= 0.5 && app <= avoidMedian * 0.5 && m.Pulls >= 3)
                        strengths.Add(new Finding(L.T($"Dodges mechanics well: {Num(app)} hits per pull (raid median {Num(avoidMedian)})",
                            $"Weicht Mechaniken gut aus: {Num(app)} Treffer pro Pull (Raid-Median {Num(avoidMedian)})"), 35 + (avoidMedian - app) * 10));
                    else if (m.AvoidableHits >= 3 && app >= Math.Max(1, avoidMedian * 1.4) && app - avoidMedian >= 0.5)
                    {
                        var worst = string.Join(", ", m.AvoidableBy.OrderByDescending(kv => kv.Value).Take(3).Select(kv => $"{kv.Key} {kv.Value}×"));
                        weaknesses.Add(new Finding(L.T($"Often hit by mechanics ({Num(app)} per pull, raid median {Num(avoidMedian)}): {worst}",
                            $"Oft von Mechaniken getroffen ({Num(app)} pro Pull, Raid-Median {Num(avoidMedian)}): {worst}"), 30 + (app - avoidMedian) * 8));
                    }
                }
                // back attacks (melee)
                if (!double.IsNaN(backRef) && m.Hits > 50)
                {
                    if (back >= backRef + 0.10)
                        strengths.Add(new Finding(L.T($"Many back attacks: {Pct(back)} (class average {Pct(backRef)})",
                            $"Viele Rückenangriffe: {Pct(back)} (Klassenschnitt {Pct(backRef)})"), 25 + (back - backRef) * 100));
                    else if (back <= backRef - 0.10)
                        weaknesses.Add(new Finding(L.T($"Few back attacks: {Pct(back)} (class average {Pct(backRef)})",
                                $"Wenig Rückenangriffe: {Pct(back)} (Klassenschnitt {Pct(backRef)})"), 25 + (backRef - back) * 100,
                            L.T("stand behind the boss (mind the tail swipe)", "hinter den Boss stellen (Schwanzschlag beachten)")));
                }
                // chanters: the main party buff should never drop
                if (mainBuff.Key is not null)
                {
                    if (mainBuff.Uptime >= 0.88)
                        strengths.Add(new Finding(L.T($"{mainBuff.Key} almost always up ({Pct(mainBuff.Uptime)})",
                            $"{mainBuff.Key} fast immer aktiv ({Pct(mainBuff.Uptime)})"), 30 + (mainBuff.Uptime - 0.88) * 100));
                    else if (mainBuff.Uptime <= 0.7)
                        weaknesses.Add(new Finding(L.T($"{mainBuff.Key} often down ({Pct(mainBuff.Uptime)} uptime)",
                                $"{mainBuff.Key} oft aus ({Pct(mainBuff.Uptime)} Uptime)"), 35 + (0.7 - mainBuff.Uptime) * 100,
                            L.T("renew it before it runs out, also after a death", "vor dem Ablauf erneuern, auch nach einem Tod")));
                }
                if (m.Class is 17 or 18 && !double.IsNaN(supportMedian) && supportShare >= supportMedian * 1.15 && supportShare >= 0.2)
                    strengths.Add(new Finding(L.T($"Strong buffer: {Pct(supportShare)} of the party damage under the own buffs",
                        $"Starker Buffer: {Pct(supportShare)} des Gruppenschadens unter den eigenen Buffs"), 30 + supportShare * 30));
                // steadiness
                if (!double.IsNaN(consistency))
                {
                    if (consistency <= 0.12)
                        strengths.Add(new Finding(L.T($"Steady: damage varies only {Pct(consistency)} from pull to pull",
                            $"Konstant: Schaden schwankt nur um {Pct(consistency)} von Pull zu Pull"), 20));
                    else if (consistency >= 0.35)
                        weaknesses.Add(new Finding(L.T($"Unsteady: damage varies {Pct(consistency)} from pull to pull",
                            $"Schwankend: Schaden schwankt um {Pct(consistency)} von Pull zu Pull"), 15 + consistency * 20));
                }
            }

            var memberCauses = m.Causes.OrderByDescending(kv => kv.Value.N)
                .Select(kv => new CauseRow(kv.Key, kv.Value.Skill, kv.Value.N, 1, kv.Value.Kind, kv.Value.Tip)).ToList();
            // the own deaths first, then the group's; a wipe is one line (what hit last hardly matters there)
            var deathLines = m.DeathList.GroupBy(d => d.Kind == DeathKind.Wipe ? (Cause: "", d.Kind) : (d.Cause, d.Kind))
                .Select(g => new DeathLine(g.Key.Kind == DeathKind.Wipe ? L.T("Died in a wipe", "Im Wipe gestorben") : g.Key.Cause,
                    g.Key.Kind == DeathKind.Wipe ? 0 : g.First().Skill, g.Key.Kind, g.Select(d => d.Pull).OrderBy(p => p).ToList(),
                    g.Key.Kind == DeathKind.Wipe ? null : g.First().Tip))
                .OrderByDescending(l => l.Counts).ThenBy(l => l.Kind == DeathKind.Wipe).ThenByDescending(l => l.Count)
                .ThenBy(l => l.Kind).ThenBy(l => l.Pulls[0]).ToList();
            reports.Add(new MemberReport(display, m.Class, m.Self, m.Pulls, m.Kills, m.Damage, dps, reference, refLabel,
                takes ? ranking.IndexOf(m.Name) + 1 : 0, active, activeMedian, m.Deaths, m.AllDeaths, deathMedian, m.AvoidableHits,
                avoidMedian, m.Hits > 0 ? m.Crits / (double)m.Hits : 0, back, backRef, mainBuff.Key, mainBuff.Key is null ? double.NaN : mainBuff.Uptime,
                supportShare, m.AliveMs > 0 ? m.Healing / (m.AliveMs / 1000.0) : 0, consistency, takes, memberCauses,
                strengths.OrderByDescending(x => x.Weight).Take(4).ToList(), weaknesses.OrderByDescending(x => x.Weight).Take(4).ToList())
            {
                DeathLines = deathLines,
                Global = worldwide,
            });
        }
        reports.Sort((a, b) => a.Participating != b.Participating ? b.Participating.CompareTo(a.Participating) : b.Dps.CompareTo(a.Dps));

        var bosses = pulls.Select(BossName).Where(n => n.Length > 0).Distinct().ToList();
        var zone = pulls.Select(f => data.ZoneName(f.Zone)).FirstOrDefault(z => z is not null) ?? "";
        var title = boss ?? (bosses.Count == 1 ? bosses[0] : string.Join(", ", bosses.Take(3)) + (bosses.Count > 3 ? " …" : ""));
        var causeRows = causes.OrderByDescending(kv => kv.Value.N)
            .Select(kv => new CauseRow(kv.Key, kv.Value.Skill, kv.Value.N, kv.Value.Who.Count, kv.Value.Kind, kv.Value.Tip)).ToList();
        var notes = new List<string>();
        foreach (var g in causeRows.Where(c => c.Kind == MechanicKind.Group && c.Deaths >= 3).Take(2))
            notes.Add(L.T($"{g.Name}: {g.Deaths} deaths – the whole group has to solve this one", $"{g.Name}: {g.Deaths} Tode – das muss die ganze Gruppe lösen") +
                      (g.Tip is { } tip ? $" ({tip})" : ""));
        var shown = list.ToDictionary(m => m.Name, m => engine.Display(m.Name, m.Class, m.Self));
        var pullList = pullRows.Select((p, i) => PullOf(engine, p, i + 1, shown)).ToList();
        return new RaidReport(title, zone, pulls.Count, kills, best, total, reports, causeRows, bosses, notes, wipeDeaths) { PullList = pullList };
    }

    // ----- one pull ----------------------------------------------------------------------------------------------------

    /// <summary>A pull second by second: boss HP, the party's damage, who was alive and busy, the deaths with what came
    /// before them, the mechanics, and all of it as lines of "what happened".</summary>
    private static PullInfo PullOf(MeterEngine engine, PullAcc p, int n, Dictionary<string, string> shown)
    {
        var f = p.F;
        var data = engine.Data;
        var duration = f.DurationMs(0);
        // the last deaths can come after the last hit that ends the fight
        var span = Math.Max(duration, f.DeathLog.Select(d => (long)d.FightMs + 1_000).DefaultIfEmpty(0).Max());
        var seconds = Math.Max(1, (int)Math.Ceiling(span / 1000.0));
        string Name(Combatant c)
        {
            var real = engine.RealNameOf(c);
            return shown.TryGetValue(real, out var s) ? s : engine.Display(real, engine.ClassOfPlayer(c), c.IsSelf);
        }

        // boss HP from the damage on it (a wiped boss is back at full HP in the game, the damage tells how far it got)
        var hp = new List<double>();
        if (p.Boss is { MaxHp: > 0 } boss)
        {
            long sum = 0;
            var died = p.Kill && boss.DiedMs > f.StartMs ? (int)((boss.DiedMs - f.StartMs) / 1000) : int.MaxValue;
            for (var s = 0; s < seconds; s++)
            {
                if (s < boss.PerSecond.Count) sum += boss.PerSecond[s];
                hp.Add(s >= died ? 0 : Math.Clamp(1 - sum / (double)boss.MaxHp, 0, 1));
            }
            if (p.Kill && hp.Count > 0) hp[^1] = 0;
        }
        var raid = new long[seconds];
        foreach (var c in f.Players.Values)
        {
            var series = c.PerSecond[0];
            for (var s = 0; s < seconds && s < series.Count; s++) raid[s] += series[s];
        }

        // hits by mechanics one can dodge, one per mechanic and player within a few seconds
        var dodge = new Dictionary<uint, List<(int Ms, string Mechanic)>>();
        var lastHit = new Dictionary<(uint, string), int>();
        foreach (var h in f.TakenLog)
        {
            if (data.Mechanic(h.Skill) is not { Avoidable: true } mech) continue;
            if (lastHit.TryGetValue((h.Victim, mech.Name), out var at) && h.Ms - at < SameHitMs) continue;
            lastHit[(h.Victim, mech.Name)] = h.Ms;
            if (!dodge.TryGetValue(h.Victim, out var hits)) dodge[h.Victim] = hits = new();
            hits.Add((h.Ms, mech.Name));
        }

        var members = new List<PullMember>();
        foreach (var c in f.Players.Values)
        {
            if (c.Damage <= 0 && c.Healing <= 0 && c.Casts.Count == 0) continue;
            var deaths = f.DeathLog.Where(d => d.Entity == c.Entity).ToList();
            var (alive, active) = Activity(c, deaths, duration);
            var (dead, acting, _) = Timeline(c, deaths, (long)seconds * 1000);
            var aliveS = alive / 1000.0;
            var share = p.Boss is { MaxHp: > 0 } b ? c.OnEnemy.GetValueOrDefault(b.Entity) / (double)b.MaxHp : double.NaN;
            var hits = dodge.GetValueOrDefault(c.Entity) ?? [];
            members.Add(new PullMember(Name(c), engine.ClassOfPlayer(c), c.IsSelf, c.Damage, aliveS > 0 ? c.Damage / aliveS : 0,
                aliveS > 0 ? c.Healing / aliveS : 0, share, alive > 0 ? Math.Clamp(active / (double)alive, 0, 1) : 0, deaths.Count,
                deaths.Count(d => p.Why.TryGetValue(d, out var w) && w.Kind is not (DeathKind.Group or DeathKind.Wipe)),
                hits.Count(x => x.Ms < p.WipeAt))
            {
                Dead = dead, Acting = acting, MechanicMs = hits,
            });
        }
        members.Sort((a, b) => b.Damage.CompareTo(a.Damage));

        var deathList = new List<PullDeath>();
        foreach (var d in f.DeathLog)
        {
            if (!p.Why.TryGetValue(d, out var why) || f.Find(d.Entity) is not { } who) continue;
            var view = engine.DeathRecap(f, d);
            deathList.Add(new PullDeath(d.FightMs, Name(who), engine.ClassOfPlayer(who), why.Cause, d.Skill, why.Kind, view.Source,
                d.KillingBlow, d.MaxHp, why.Tip, view.Lines));
        }

        var waves = Waves(engine, f, p, deathList, Name);
        var info = new PullInfo(n, BossName(f), f.StartMs, duration, p.Kill, p.Left, f.DeathLog.Count,
            p.Dps.ToDictionary(kv => shown.GetValueOrDefault(kv.Key, kv.Key), kv => kv.Value))
        {
            TimelineMs = (long)seconds * 1000,
            Hp = hp,
            RaidDamage = raid,
            WipeMs = p.WipeAt == int.MaxValue ? -1 : p.WipeAt,
            Members = members,
            DeathList = deathList,
            Waves = waves,
        };
        return info with { Moments = Moments(info, p.Boss is { Dead: true } ? (int)Math.Max(0, p.Boss.DiedMs - f.StartMs) : -1) };
    }

    /// <summary>The hits of a boss's skills on players grouped into waves (gaps of up to a few seconds). Kept are the
    /// known mechanics, and any other attack that killed someone.</summary>
    private static List<PullWave> Waves(MeterEngine engine, Fight f, PullAcc p, List<PullDeath> deaths, Func<Combatant, string> name)
    {
        var data = engine.Data;
        var done = new List<(int Start, int End, string Name, uint Skill, Mechanic? Mech, List<string> Hit, long Damage)>();
        var open = new Dictionary<string, (int Start, int End, string Name, uint Skill, Mechanic? Mech, List<string> Hit, long Damage)>();
        foreach (var h in f.TakenLog)
        {
            if (f.Find(h.Victim) is not { } victim) continue;
            var label = engine.SkillLabel(h.Skill, false, Mode.Taken);
            var who = name(victim);
            if (open.TryGetValue(label, out var w) && h.Ms - w.End <= WaveGapMs)
            {
                if (!w.Hit.Contains(who)) w.Hit.Add(who);
                open[label] = w with { End = h.Ms, Damage = w.Damage + h.Amount };
                continue;
            }
            if (open.Remove(label, out var closed)) done.Add(closed);
            open[label] = (h.Ms, h.Ms, label, h.Skill, data.Mechanic(h.Skill), [who], h.Amount);
        }
        done.AddRange(open.Values);
        var waves = new List<PullWave>();
        foreach (var w in done.OrderBy(w => w.Start))
        {
            var killed = deaths.Where(d => d.Cause == w.Name && d.Ms >= w.Start - 500 && d.Ms <= w.End + 1_500).Select(d => d.Name)
                .Distinct().ToList();
            if (w.Mech is null && killed.Count == 0) continue;
            waves.Add(new PullWave(w.Start, w.End, w.Name, w.Skill, w.Mech?.Kind ?? MechanicKind.Other, w.Mech is not null, w.Hit, killed,
                w.Damage));
        }
        return waves;
    }

    /// <summary>The pull told in lines: the start, the boss every 10 % of its HP, the mechanics that hit someone, every
    /// death (a wipe as one line), and the end. <paramref name="diedMs"/>: when the boss died (-1: it did not).</summary>
    private static List<PullMoment> Moments(PullInfo p, int diedMs)
    {
        var list = new List<PullMoment>();
        var players = p.Members.Count;
        list.Add(new PullMoment(0, MomentKind.Start, L.T($"Pull {p.N}: {players} players on {p.Boss}", $"Pull {p.N}: {players} Spieler gegen {p.Boss}")));
        // the boss every 10 % (from the curve, with the party's damage at that moment)
        if (p.Hp.Count > 0)
        {
            var step = 9;
            for (var s = 0; s < p.Hp.Count && step >= 1; s++)
            {
                if (p.Hp[s] > step / 10.0) continue;
                // more than one step in a second (a kill at the end): only the last one
                while (step >= 1 && p.Hp[s] <= (step - 1) / 10.0) step--;
                if (step < 1 || p.Kill && p.Hp[s] <= 0) break;
                list.Add(new PullMoment(s * 1000, MomentKind.Hp, L.T($"Boss at {step * 10} %", $"Boss bei {step * 10} %"),
                    L.T($"party {Fmt.Compact(p.RaidDps(s, 10))}/s over the last 10 s", $"Gruppe {Fmt.Compact(p.RaidDps(s, 10))}/s in den letzten 10 s")));
                step--;
            }
        }
        // mechanics: the ones one can dodge or the group must solve, the others only when they killed
        foreach (var w in p.Waves.Where(w => w.Known))
        {
            if (w.Kind is not (MechanicKind.Avoidable or MechanicKind.Group) && w.Killed.Count == 0) continue;
            var hit = w.Hit.Count <= 4 ? string.Join(", ", w.Hit) : L.T($"{w.Hit.Count} players", $"{w.Hit.Count} Spieler");
            var text = L.T($"{w.Name} hit {hit}", $"{w.Name} traf {hit}");
            if (w.Killed.Count > 0) text += L.T($" – {w.Killed.Count} died", $" – {w.Killed.Count} tot");
            var detail = w.Hit.Count > 4 ? string.Join(", ", w.Hit) : null;
            list.Add(new PullMoment(w.Ms, MomentKind.Mechanic, text, detail, Mechanic: w.Kind));
        }
        // deaths: each on its own, the wipe as one line
        var wipe = new List<PullDeath>();
        var firstWipe = -1;
        for (var i = 0; i < p.DeathList.Count; i++)
        {
            var d = p.DeathList[i];
            if (d.Kind == DeathKind.Wipe)
            {
                if (wipe.Count == 0) firstWipe = i;
                wipe.Add(d);
                continue;
            }
            var blow = d.KillingBlow > 0 ? " " + Fmt.Compact(d.KillingBlow) : "";
            list.Add(new PullMoment(d.Ms, MomentKind.Death, L.T($"{d.Name} died: {d.Cause}{blow}", $"{d.Name} gestorben: {d.Cause}{blow}"),
                DeathLine.Label(d.Kind) + (Before(d) is { Length: > 0 } before ? "  ·  " + before : ""), d.Class, i, d.Kind));
        }
        if (wipe.Count > 0)
        {
            var causes = string.Join(", ", wipe.GroupBy(d => d.Cause).OrderByDescending(g => g.Count())
                .Select(g => g.Count() > 1 ? $"{g.Key} {g.Count()}×" : g.Key));
            var names = string.Join(", ", wipe.Select(d => d.Name).Distinct());
            list.Add(new PullMoment(wipe[0].Ms, MomentKind.Wipe,
                L.T($"Wipe: {wipe.Count} deaths in {Fmt.Duration(wipe[^1].Ms - wipe[0].Ms + 999)} ({causes})",
                    $"Wipe: {wipe.Count} Tode in {Fmt.Duration(wipe[^1].Ms - wipe[0].Ms + 999)} ({causes})"),
                names, Death: firstWipe, DeathKind: DeathKind.Wipe));
        }
        var end = (int)p.DurationMs;
        list.Add(p.Kill
            ? new PullMoment(diedMs >= 0 ? diedMs : end, MomentKind.Kill, L.T($"Boss dead after {Fmt.Duration(p.DurationMs)}", $"Boss tot nach {Fmt.Duration(p.DurationMs)}"))
            : new PullMoment(end, MomentKind.End, L.T($"Pull over: {Fmt.Pct(p.HpLeft)} boss HP left", $"Pull vorbei: {Fmt.Pct(p.HpLeft)} Boss-HP übrig")));
        return list.OrderBy(m => m.Ms).ThenBy(m => m.Kind is MomentKind.Kill or MomentKind.End).ThenBy(m => m.Kind).ToList();
    }

    /// <summary>What hit the player in the last seconds: "before: Tornado 45.2k (2.1 s), Attack #220 30.0k (0.9 s)", and the
    /// healing in the last five seconds.</summary>
    public static string Before(PullDeath d)
    {
        var hits = d.Recap.Where(r => !r.Heal && r.Amount > 0 && r.BeforeMs > 0).ToList();
        var last = hits.TakeLast(3).Select(r => $"{r.Name} {Fmt.Compact(r.Amount)} ({(r.BeforeMs / 1000.0).ToString("0.0", L.Culture)} s)").ToList();
        var healed = d.Recap.Where(r => r.Heal && r.BeforeMs <= 5_000).Sum(r => r.Amount);
        var text = last.Count > 0 ? L.T("before: ", "davor: ") + string.Join(", ", last) : "";
        if (healed > 0) text += (text.Length > 0 ? "  ·  " : "") + L.T($"healed {Fmt.Compact(healed)} in the last 5 s", $"{Fmt.Compact(healed)} geheilt in den letzten 5 s");
        return text;
    }

    /// <summary>A boss pull: finished, at least <see cref="MinPullMs"/> long, two players or more, and the boss took damage
    /// (not a fight that only came from being hit, or a boss walking by).</summary>
    /// <summary>The damage against all players worldwide: a strength from the best quarter on, a weakness in the lowest.</summary>
    private static void GlobalFindings(int cls, List<GlobalRank> ranks, List<Finding> strengths, List<Finding> weaknesses)
    {
        var percent = (int)Math.Round(ranks.Average(g => g.Rank.Percent));
        var first = ranks[0].Rank;
        var who = L.T($"the {ClassInfo.Name(cls)}s with similar CP worldwide", $"der Spieler der Klasse {ClassInfo.Name(cls)} mit ähnlicher CP weltweit");
        var detail = ranks.Count == 1
            ? L.T($"{ranks[0].Boss}, {first.CpBand}, {first.Players} players, median {Fmt.Compact(first.Median)}/s",
                $"{ranks[0].Boss}, {first.CpBand}, {first.Players} Spieler, Median {Fmt.Compact(first.Median)}/s")
            : string.Join(", ", ranks.Select(g => $"{g.Boss} {g.Rank.Percent} %"));
        if (percent >= 75)
            strengths.Add(new Finding(L.T($"Damage better than {percent} % of {who} (NotMeter: {detail})",
                $"Schaden besser als {percent} % {who} (NotMeter: {detail})"), 40 + (percent - 75) * 1.5));
        else if (percent < 25)
            weaknesses.Add(new Finding(L.T($"Damage better than only {percent} % of {who} (NotMeter: {detail})",
                    $"Schaden besser als nur {percent} % {who} (NotMeter: {detail})"), 40 + (25 - percent) * 1.5,
                L.T("compare the rotation tab with a stronger player of the class", "den Rotation-Reiter mit einem stärkeren Spieler der Klasse vergleichen")));
    }

    public static bool IsPull(Fight f) =>
        !f.Active && f.HasBoss && f.DurationMs(0) >= MinPullMs && f.Players.Count >= 2 && f.Enemies.Values.Any(e => e.Boss && e.Damage > 0);

    /// <summary>Name of the main boss of a fight ("" without one).</summary>
    public static string BossName(Fight f) =>
        f.Enemies.Values.Where(e => e.Boss && e.Name is not null).MaxBy(e => e.Damage)?.Name ?? "";

    /// <summary>Milliseconds into a lost pull from which the deaths are the wipe's: a few seconds before most of the raid
    /// was dead at the same time (int.MaxValue: no wipe). Players got up again in long pulls: who died once early on and
    /// was resurrected does not count towards the wipe.</summary>
    private static int WipeMoment(Fight f)
    {
        var players = f.Players.Values.Where(c => c.Damage > 0 || c.Healing > 0).ToList();
        if (players.Count < 3) return int.MaxValue;
        var need = (int)Math.Ceiling(players.Count * WipeShare);
        // the last deaths can come after the last hit that ends the fight
        var duration = Math.Max(f.DurationMs(0), f.DeathLog.Select(d => (long)d.FightMs + 1_000).DefaultIfEmpty(0).Max());
        var seconds = (int)Math.Ceiling(duration / 1000.0);
        var dead = new int[Math.Max(0, seconds)];
        foreach (var c in players)
        {
            var deaths = f.DeathLog.Where(d => d.Entity == c.Entity).ToList();
            if (deaths.Count == 0) continue;
            var (gone, _, _) = Timeline(c, deaths, duration);
            for (var s = 0; s < seconds; s++)
                if (gone[s]) dead[s]++;
        }
        for (var s = 0; s < seconds; s++)
            if (dead[s] >= need) return Math.Max(0, s * 1000 - 5_000);
        return int.MaxValue;
    }

    /// <summary>Per second of a pull: dead or not, and a skill used (within the last 1.5 s). After a death the player
    /// counts as dead until the next own action (a resurrection is not in the stream). Only key presses count: what the
    /// game sets off by itself (a chanter's mantra pulses every second, passives, procs) would make anyone look busy all
    /// the time and get up right after a death. <c>UseDamage</c>: no cast frames, seconds with own damage instead.</summary>
    private static (bool[] Dead, bool[] Acting, bool UseDamage) Timeline(Combatant c, List<DeathRecord> deaths, long duration)
    {
        var seconds = Math.Max(0, (int)Math.Ceiling(duration / 1000.0));
        var dead = new bool[seconds];
        var acting = new bool[seconds];
        var pressed = c.Casts.Where(x => !x.Auto).ToList();
        foreach (var cast in pressed)
        {
            var s = cast.Ms / 1000;
            if (s < seconds) acting[s] = true;
            if (s + 1 < seconds) acting[s + 1] = true;
        }
        var dmg = c.PerSecond[0];
        var heal = c.PerSecond[1];
        var useDamage = pressed.Count == 0;
        if (useDamage)
            for (var s = 0; s < seconds && s < dmg.Count; s++)
                if (dmg[s] > 0) acting[s] = true;
        foreach (var d in deaths.OrderBy(d => d.FightMs))
        {
            var from = d.FightMs / 1000;
            var to = seconds;
            for (var s = from + 2; s < seconds; s++)
                if (acting[s] || s < heal.Count && heal[s] > 0)
                {
                    to = s;
                    break;
                }
            for (var s = Math.Max(0, from); s < to && s < seconds; s++) dead[s] = true;
        }
        return (dead, acting, useDamage);
    }

    /// <summary>Time alive and time active (a key pressed within the last 1.5 s) of a player in one pull.</summary>
    private static (long Alive, long Active) Activity(Combatant c, List<DeathRecord> deaths, long duration)
    {
        var (dead, acting, _) = Timeline(c, deaths, duration);
        long alive = 0, active = 0;
        for (var s = 0; s < dead.Length; s++)
        {
            if (dead[s]) continue;
            alive++;
            if (acting[s]) active++;
        }
        return (alive * 1000, active * 1000);
    }

    private static double Median(IEnumerable<double> values)
    {
        var v = values.Where(x => !double.IsNaN(x)).OrderBy(x => x).ToList();
        if (v.Count == 0) return double.NaN;
        return v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2;
    }

    /// <summary>Coefficient of variation: the standard deviation as a part of the mean.</summary>
    private static double Cv(List<double> v)
    {
        var mean = v.Average();
        if (mean <= 0) return double.NaN;
        return Math.Sqrt(v.Sum(x => (x - mean) * (x - mean)) / v.Count) / mean;
    }

    /// <summary>Whole percent ("15 %"): findings need no decimals.</summary>
    private static string Pct(double r) => (r * 100).ToString("0", L.Culture) + " %";

    private static string Num(double v) => double.IsNaN(v) ? "–" : v.ToString("0.0", L.Culture);
}
