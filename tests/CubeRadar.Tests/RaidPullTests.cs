using CubeRadar.Core.Protocol;
using DpsMeter.Meter;
using DpsMeter.Protocol;
using static CubeRadar.Tests.RaidDeathsTests;

namespace CubeRadar.Tests;

/// <summary>The pull by pull view: every pull second by second (boss HP, who was alive and busy, the deaths with their
/// cause and fault, the mechanics) and told in lines of "what happened".</summary>
public class RaidPullTests
{
    private static readonly GameData Data = GameData.Load();

    [Fact]
    public void A_wipe_pull_tells_the_own_death_on_its_own_and_the_wipe_as_one_line()
    {
        var m = Engine();
        long hp = MaxHp;
        // Bert dies to the tail swipe at 50 s, then Cleo and Dana to the boss, then Anna at the end: a wipe from 55 s
        var t = Pull(m, T0 + 1_000, 70, new()
        {
            [50] = [(B, TailSwipe)],
            [55] = [(C, BossHit)],
            [60] = [(D, BossHit)],
        }, downFor: 1_000, end: BossHit, ref hp);
        m.Tick(t + 60_000);

        var p = Assert.Single(RaidAnalysis.Analyze(m, m.AllFights()).PullList);
        Assert.Equal(55_000, p.WipeMs);
        Assert.Equal(4, p.DeathList.Count);
        var bert = p.DeathList[0];
        Assert.Equal(("Bert", Data.Mechanic(TailSwipe)!.Name, DeathKind.Mistake), (bert.Name, bert.Cause, bert.Kind));
        Assert.InRange(bert.Ms, 50_600, 50_800); // the kill frame 0.7 s into the second (the fight starts with the first hit)
        Assert.All(p.DeathList.Skip(1), d => Assert.Equal(DeathKind.Wipe, d.Kind));
        Assert.Equal(1, p.OwnDeaths);
        // the killing hit is in the recap
        Assert.Contains(bert.Recap, r => !r.Heal && r.Amount == 90_000);

        // what happened: the start, the mechanic, Bert's death, one line for the wipe, the end
        var kinds = p.Moments.Select(x => x.Kind).ToList();
        Assert.Equal(MomentKind.Start, kinds[0]);
        Assert.Equal(MomentKind.End, kinds[^1]);
        var death = Assert.Single(p.Moments, x => x.Kind == MomentKind.Death);
        Assert.Equal((0, DeathKind.Mistake), (death.Death, death.DeathKind));
        Assert.Contains("Bert", death.Text);
        var wipe = Assert.Single(p.Moments, x => x.Kind == MomentKind.Wipe);
        Assert.Equal(1, wipe.Death);
        Assert.StartsWith(L.T("Wipe: 3 deaths", "Wipe: 3 Tode"), wipe.Text);
        Assert.All(new[] { "Anna", "Cleo", "Dana" }, n => Assert.Contains(n, wipe.Detail));
        var swipe = Assert.Single(p.Moments, x => x.Kind == MomentKind.Mechanic);
        Assert.True(swipe.Ms < death.Ms || swipe.Ms == death.Ms && p.Moments.ToList().IndexOf(swipe) < p.Moments.ToList().IndexOf(death));

        // the lanes: Bert busy before, dead after his death; nobody gets up (downFor 1000 s)
        var lane = p.Members.Single(x => x.Name == "Bert");
        Assert.True(lane.Acting[10]);
        Assert.False(lane.Dead[49]);
        Assert.True(lane.Dead[52]);
        Assert.Equal((1, 1), (lane.Deaths, lane.OwnDeaths));
        Assert.Equal(p.Members.Count, p.Members.Select(x => x.Name).Distinct().Count());
    }

    [Fact]
    public void A_kill_has_the_boss_hp_over_time_and_its_steps()
    {
        const long bossHp = 2_000_000; // four players with 10k per second: 50 s
        var m = new MeterEngine(Data) { MaxFights = 100, MaxBossFights = 100 };
        m.OnEvent(new ZoneEvent(T0, Zone));
        m.OnEvent(new SelfEvent(T0, A));
        foreach (var (id, name) in new[] { (A, "Anna"), (B, "Bert"), (C, "Cleo"), (D, "Dana") })
            m.OnEvent(new PlayerEvent(T0, id, name, PlayerFaction.Unknown));
        m.OnEvent(new SpawnEvent(T0, Boss, 0, Nuakum, bossHp, 0, null));
        var t = T0 + 1_000;
        var hp = bossHp;
        for (var s = 0; s < 50; s++, t += 1_000)
        {
            foreach (var p in new[] { A, B, C, D })
            {
                m.OnEvent(new CastEvent(t, p, Skill, Boss));
                m.OnEvent(new HitEvent(t + 10, p, Boss, Skill, 10_000, HitFlags.None));
                hp -= 10_000;
                m.OnEvent(new HpEvent(t + 10, Boss, Math.Max(0, hp)));
            }
            // Anna stands in the tail swipe twice in a row: one hit of the mechanic
            if (s is 10 or 11) m.OnEvent(new HitEvent(t + 600, Boss, A, TailSwipe, 5_000, HitFlags.None));
        }
        m.OnEvent(new KillEvent(t, Boss, A, null));
        m.Tick(t + 60_000);

        var pull = Assert.Single(RaidAnalysis.Analyze(m, m.AllFights()).PullList);
        Assert.True(pull.Kill);
        Assert.Equal(0, pull.Hp[^1]);
        Assert.InRange(pull.Hp[24], 0.49, 0.51); // half of it after 25 s
        Assert.InRange(pull.HpAt(25_000), 0.49, 0.51);
        Assert.InRange(pull.RaidDps(20), 39_000, 41_000);
        // the boss every 10 %, once each, in order, then the kill
        var steps = pull.Moments.Where(x => x.Kind == MomentKind.Hp).ToList();
        Assert.Equal(9, steps.Count);
        Assert.True(steps.Zip(steps.Skip(1)).All(x => x.First.Ms < x.Second.Ms));
        Assert.InRange(steps.Single(x => x.Text.Contains("50")).Ms, 24_000, 25_000);
        Assert.Equal(MomentKind.Kill, pull.Moments[^1].Kind);
        Assert.Equal(-1, pull.WipeMs);
        // the tail swipe: one hit on Anna's lane, one wave, one line
        var anna = pull.Members.Single(x => x.Name == "Anna");
        Assert.Equal(1, anna.MechanicHits);
        Assert.Single(anna.MechanicMs);
        var wave = Assert.Single(pull.Waves);
        Assert.Equal((Data.Mechanic(TailSwipe)!.Name, MechanicKind.Avoidable, true), (wave.Name, wave.Kind, wave.Known));
        Assert.Equal(["Anna"], wave.Hit);
        Assert.Empty(wave.Killed);
        Assert.Single(pull.Moments, x => x.Kind == MomentKind.Mechanic);
        // a quarter of the boss each
        Assert.All(pull.Members, x => Assert.InRange(x.BossShare, 0.24, 0.26));
    }
}
