using CubeRadar.Core.Protocol;
using DpsMeter.Meter;
using DpsMeter.Protocol;

namespace CubeRadar.Tests;

/// <summary>The raid analysis tells every member's deaths by cause, whose fault and pull, and it does not take a long
/// pull with resurrections for a wipe. Chanters do not look busy all the time because their mantra pulses.</summary>
public class RaidDeathsTests
{
    internal const uint Zone = 600093, Nuakum = 2320910, Boss = 5000;
    internal const uint A = 11, B = 12, C = 13, D = 14;
    internal const long MaxHp = 100_000_000, T0 = 1_000_000;
    internal const uint Skill = 13010010, TailSwipe = 1803080, RedOrb = 1803204, BossHit = 2320910;

    private static readonly GameData Data = GameData.Load();

    // ----- the cast frame ---------------------------------------------------------------------------------------------

    /// <summary>Real <c>02 38</c> bodies (recording of 26.11.26): a chanter's Sprint and Undefeated Mantra pulsing every
    /// second, a pressed Onslaught (kind 2), a cleric's Healing Light and a templar's Battlefield Banner (pressed, kind 0
    /// without a target position), an assassin's passive Exploit Weakness.</summary>
    [Theory]
    [InlineData("f84100a91915010100f841cd6fb2438f80010100", 8440u, 18160041u, true)]
    [InlineData("f84100d98e15010200f841cd6fb2438f80010100", 8440u, 18190041u, true)]
    [InlineData("f841000add1201f7029c91015cfc6ec1000000c0007c9fc600999647df8f010100", 8440u, 18013450u, false)]
    [InlineData("b4170c6ced0401c400b417b4b47bc2b67a0100028827", 2996u, 17100140u, false)]
    [InlineData("8d2b00f8f8bd0081008d2bb16db042aa7e01f68a03", 5517u, 12450040u, false)]
    [InlineData("b13100ca59d100a200b131b4b38743808c010100", 6321u, 13720010u, true)]
    public void A_cast_frame_tells_a_key_press_from_what_the_game_sets_off(string hex, uint actor, uint skill, bool auto)
    {
        var events = new List<GameEvent>();
        CombatDecoder.Decode(Op.Cast, Convert.FromHexString(hex), T0, events);
        var cast = Assert.IsType<CastEvent>(Assert.Single(events));
        Assert.Equal(actor, cast.Actor);
        Assert.Equal(skill, cast.Skill);
        Assert.Equal(auto, cast.Auto);
    }

    // ----- pulls as the analysis sees them ----------------------------------------------------------------------------

    internal static MeterEngine Engine()
    {
        var m = new MeterEngine(Data) { MaxFights = 100, MaxBossFights = 100 };
        m.OnEvent(new ZoneEvent(T0, Zone));
        m.OnEvent(new SelfEvent(T0, A));
        foreach (var (id, name) in new[] { (A, "Anna"), (B, "Bert"), (C, "Cleo"), (D, "Dana") })
            m.OnEvent(new PlayerEvent(T0, id, name, PlayerFaction.Unknown));
        m.OnEvent(new SpawnEvent(T0, Boss, 0, Nuakum, MaxHp, 0, null));
        return m;
    }

    /// <summary>One pull of <paramref name="seconds"/>: every living player presses a skill and hits the boss each second.
    /// <paramref name="deaths"/>: second → who dies by what; the dead get up again <paramref name="downFor"/> s later.
    /// The pull ends with a wipe by <paramref name="end"/> (the boss goes back to full HP); with <paramref name="lateKills"/>
    /// the kill frames come 1.5 s after the last hit, without a hit of their own.</summary>
    internal static long Pull(MeterEngine m, long start, int seconds, Dictionary<int, (uint Who, uint By)[]> deaths, int downFor,
        uint end, ref long hp, bool lateKills = false)
    {
        var downUntil = new Dictionary<uint, int>();
        var t = start;
        for (var s = 0; s < seconds; s++, t += 1_000)
        {
            foreach (var p in new[] { A, B, C, D })
            {
                if (downUntil.GetValueOrDefault(p, -1) > s) continue;
                m.OnEvent(new CastEvent(t, p, Skill, Boss));
                m.OnEvent(new HitEvent(t + 10, p, Boss, Skill, 10_000, HitFlags.None));
                hp -= 10_000;
                m.OnEvent(new HpEvent(t + 10, Boss, hp));
            }
            // the mantra of a chanter pulses all the time, also while its player is dead: no key press
            m.OnEvent(new CastEvent(t + 500, D, 18190041, D) { Kind = 0 });
            if (!deaths.TryGetValue(s, out var died)) continue;
            foreach (var (who, by) in died)
            {
                m.OnEvent(new HitEvent(t + 600, Boss, who, by, 90_000, HitFlags.None));
                m.OnEvent(new KillEvent(t + 700, who, Boss, null));
                downUntil[who] = s + downFor;
            }
        }
        foreach (var p in new[] { A, B, C, D })
        {
            if (downUntil.GetValueOrDefault(p, -1) > seconds) continue; // still down
            if (lateKills)
            {
                m.OnEvent(new KillEvent(t + 1_500, p, Boss, null));
                continue;
            }
            m.OnEvent(new HitEvent(t, Boss, p, end, 200_000, HitFlags.None));
            m.OnEvent(new KillEvent(t + 100, p, Boss, null));
        }
        m.OnEvent(new HpEvent(t + 1_800, Boss, MaxHp)); // the boss resets
        hp = MaxHp;
        return t + 1_800;
    }

    [Fact]
    public void Deaths_mid_pull_are_own_ones_even_after_most_players_died_once()
    {
        var m = Engine();
        long hp = MaxHp;
        // B, C and D each die once to the tail swipe in the first minute and are back after 5 s; the pull goes on for
        // another two minutes, then a red orb nobody took kills everyone
        var t = Pull(m, T0 + 1_000, 180, new()
        {
            [20] = [(B, TailSwipe)],
            [30] = [(C, TailSwipe)],
            [40] = [(D, TailSwipe)],
            [100] = [(B, BossHit)],
        }, downFor: 5, end: RedOrb, ref hp);
        m.Tick(t + 60_000);

        var report = RaidAnalysis.Analyze(m, m.AllFights());
        Assert.Equal(1, report.Pulls);
        var bert = report.Members.Single(x => x.Name == "Bert");
        // before: from the third first death on (40 s, minus 5 s) everything counted as the wipe
        Assert.Equal(2, bert.Deaths);
        Assert.Equal(3, bert.AllDeaths);
        Assert.Collection(bert.DeathLines,
            l => Assert.Equal((Data.Mechanic(TailSwipe)!.Name, DeathKind.Mistake, 1), (l.Cause, l.Kind, l.Count)),
            l => Assert.Equal(DeathKind.Individual, l.Kind),
            l => Assert.Equal((Data.Mechanic(RedOrb)!.Name, DeathKind.Group, L.T("pull 1", "Pull 1")), (l.Cause, l.Kind, l.PullsText)));
        var dana = report.Members.Single(x => x.Name == "Dana");
        Assert.Equal(DeathKind.Mistake, dana.DeathLines[0].Kind);
        Assert.Equal(1, dana.Deaths);
        // only the red orb is the group's
        Assert.Equal(4, report.WipeDeaths);
    }

    [Fact]
    public void A_real_wipe_is_one_line_and_not_counted()
    {
        var m = Engine();
        long hp = MaxHp;
        // nobody gets up again: from 60 s on three of four are dead at the same time
        var t = Pull(m, T0 + 1_000, 70, new()
        {
            [50] = [(B, TailSwipe)],
            [55] = [(C, BossHit)],
            [60] = [(D, BossHit)],
        }, downFor: 1_000, end: BossHit, ref hp);
        m.Tick(t + 60_000);

        var report = RaidAnalysis.Analyze(m, m.AllFights());
        var bert = report.Members.Single(x => x.Name == "Bert");
        Assert.Equal(DeathKind.Mistake, Assert.Single(bert.DeathLines).Kind); // 50 s: before the wipe (60 s − 5 s)
        var dana = report.Members.Single(x => x.Name == "Dana");
        var wipe = Assert.Single(dana.DeathLines);
        Assert.Equal((DeathKind.Wipe, false), (wipe.Kind, wipe.Counts));
        Assert.Equal(0, dana.Deaths);
        var anna = report.Members.Single(x => x.Name == "Anna");
        Assert.Equal(DeathKind.Wipe, Assert.Single(anna.DeathLines).Kind);
    }

    [Fact]
    public void Everyone_dying_after_the_last_hit_is_a_wipe()
    {
        var m = Engine();
        long hp = MaxHp;
        var t = Pull(m, T0 + 1_000, 60, new(), downFor: 0, end: BossHit, ref hp, lateKills: true);
        m.Tick(t + 60_000);

        var report = RaidAnalysis.Analyze(m, m.AllFights());
        Assert.All(report.Members, x => Assert.Equal((0, 1), (x.Deaths, x.AllDeaths)));
        Assert.All(report.Members, x => Assert.Equal(DeathKind.Wipe, Assert.Single(x.DeathLines).Kind));
    }

    [Fact]
    public void A_pulsing_mantra_is_no_activity_and_does_not_get_a_dead_player_up()
    {
        var m = Engine();
        long hp = MaxHp;
        // Dana (the "chanter") dies at 20 s and stays down; her mantra keeps pulsing
        var t = Pull(m, T0 + 1_000, 120, new() { [20] = [(D, BossHit)] }, downFor: 1_000, end: RedOrb, ref hp);
        m.Tick(t + 60_000);

        var report = RaidAnalysis.Analyze(m, m.AllFights());
        var dana = report.Members.Single(x => x.Name == "Dana");
        var anna = report.Members.Single(x => x.Name == "Anna");
        // alive for 20 of 120 s: her damage per second while alive is as high as Anna's, not a sixth of it
        Assert.InRange(dana.Dps / anna.Dps, 0.9, 1.1);
    }

    // ----- the text ---------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(new[] { 4 }, "pull 4", "Pull 4")]
    [InlineData(new[] { 3, 4, 5 }, "pulls 3, 4, 5", "Pulls 3, 4, 5")]
    [InlineData(new[] { 13, 13 }, "pull 13 (2×)", "Pull 13 (2×)")]
    [InlineData(new[] { 2, 13, 13 }, "pulls 2, 13 (2×)", "Pulls 2, 13 (2×)")]
    public void The_pulls_of_a_death_line(int[] pulls, string en, string de) =>
        Assert.Equal(L.T(en, de), new DeathLine("Cross areas", 1803165, DeathKind.Mistake, pulls, null).PullsText);
}
