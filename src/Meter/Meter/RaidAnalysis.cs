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
}

/// <summary>One pull: when, how long, the boss HP left (0: kill), and every member's damage per second while alive (by
/// the shown name).</summary>
public sealed record PullInfo(int N, string Boss, long StartMs, long DurationMs, bool Kill, double HpLeft, int Deaths,
    IReadOnlyDictionary<string, double> Dps);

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
    }

    /// <summary>Boss pulls of <paramref name="fights"/> (optionally only one boss) analysed.</summary>
    public static RaidReport Analyze(MeterEngine engine, IReadOnlyList<Fight> fights, string? boss = null)
    {
        var data = engine.Data;
        var pulls = fights.Where(IsPull).Where(f => boss is null || BossName(f) == boss).ToList();
        var members = new Dictionary<string, Acc>();
        var causes = new Dictionary<string, (uint Skill, int N, HashSet<string> Who, MechanicKind Kind, string? Tip)>();
        var kills = 0;
        var wipeDeaths = 0;
        var pullRows = new List<(Fight F, bool Kill, double Left, Dictionary<string, double> Dps)>();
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
            pullRows.Add((f, killed, left, pullDps));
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
                if (reference > 0 && dps > 0 && m.Class != 17 && (peers.Count > 0 || m.Class is not 12))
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
        var pullList = pullRows.Select((p, i) => new PullInfo(i + 1, BossName(p.F), p.F.StartMs, p.F.DurationMs(0), p.Kill, p.Left,
            p.F.DeathLog.Count, p.Dps.ToDictionary(kv => shown.GetValueOrDefault(kv.Key, kv.Key), kv => kv.Value))).ToList();
        return new RaidReport(title, zone, pulls.Count, kills, best, total, reports, causeRows, bosses, notes, wipeDeaths) { PullList = pullList };
    }

    /// <summary>A boss pull: finished, at least <see cref="MinPullMs"/> long, two players or more, and the boss took damage
    /// (not a fight that only came from being hit, or a boss walking by).</summary>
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
