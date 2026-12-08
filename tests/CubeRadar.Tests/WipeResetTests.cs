using CubeRadar.Core.Protocol;
using DpsMeter.Meter;
using DpsMeter.Protocol;

namespace CubeRadar.Tests;

/// <summary>A wipe: the boss goes back to full HP after the party died. The meter's clock stops there and the next pull
/// is a fight of its own, even when it comes before the fight would have gone quiet.</summary>
public class WipeResetTests
{
    private const uint Zone = 600093, Nuakum = 2320910, Boss = 5000, Me = 11, Mate = 12;
    private const long MaxHp = 1_000_000, T0 = 1_000_000;
    private const uint Skill = 13010010, BossSkill = 2320910;

    private static readonly GameData Data = GameData.Load();

    private static MeterEngine Engine()
    {
        var m = new MeterEngine(Data) { MaxFights = 100, MaxBossFights = 100 };
        m.OnEvent(new ZoneEvent(T0, Zone));
        m.OnEvent(new SelfEvent(T0, Me));
        m.OnEvent(new PlayerEvent(T0, Me, "Me", PlayerFaction.Unknown));
        m.OnEvent(new PlayerEvent(T0, Mate, "Mate", PlayerFaction.Unknown));
        m.OnEvent(new SpawnEvent(T0, Boss, 0, Nuakum, MaxHp, 0, null));
        return m;
    }

    /// <summary>Both players hit the boss every second from <paramref name="from"/> for <paramref name="seconds"/>.</summary>
    private static long Hits(MeterEngine m, long from, int seconds, ref long hp, long amount = 10_000)
    {
        var t = from;
        for (var i = 0; i < seconds; i++, t += 1_000)
            foreach (var p in new[] { Me, Mate })
            {
                m.OnEvent(new HitEvent(t, p, Boss, Skill, amount, HitFlags.None));
                hp -= amount;
                m.OnEvent(new HpEvent(t, Boss, hp));
                m.OnEvent(new HitEvent(t + 100, Boss, p, BossSkill, 500, HitFlags.None));
            }
        return t;
    }

    private static void Wipe(MeterEngine m, long t)
    {
        m.OnEvent(new KillEvent(t, Mate, Boss, null));
        m.OnEvent(new KillEvent(t + 200, Me, Boss, null));
        m.OnEvent(new HpEvent(t + 300, Boss, MaxHp)); // the boss resets
    }

    [Fact]
    public void A_quick_new_pull_after_a_wipe_is_a_fight_of_its_own()
    {
        var m = Engine();
        long hp = MaxHp;
        var t = Hits(m, T0 + 1_000, 20, ref hp);
        Wipe(m, t);
        // the clock stops at the last hit, not 25 s later
        m.Tick(t + 5_000);
        var running = m.Fights()[0];
        Assert.True(running.Active);
        Assert.Equal(19_100, running.DurationMs); // to the boss's last hit
        // run back and pull again 10 s after the wipe (well inside the 25 s a boss fight needs to go quiet)
        hp = MaxHp;
        var t2 = Hits(m, t + 10_000, 30, ref hp);
        m.OnEvent(new KillEvent(t2, Boss, Me, "Me"));
        m.Tick(t2 + 5_000);

        var fights = m.AllFights().Where(f => f.HasBoss).ToList();
        Assert.Equal(2, fights.Count);
        Assert.False(fights[0].Enemies[Boss].Dead);
        Assert.Equal(19_100, fights[0].DurationMs(0));
        Assert.Equal(400_000, fights[0].Enemies[Boss].Damage);
        Assert.Equal(MaxHp - 400_000, fights[0].Enemies[Boss].Hp); // where the pull got to, not the reset HP
        Assert.Equal(2, fights[0].DeathLog.Count);
        Assert.Equal(t + 10_000, fights[1].StartMs);
        Assert.Equal(600_000, fights[1].Enemies[Boss].Damage);
        Assert.True(fights[1].Enemies[Boss].Dead);
    }

    [Fact]
    public void A_wipe_without_a_new_pull_ends_the_fight_soon()
    {
        var m = Engine();
        long hp = MaxHp;
        var t = Hits(m, T0 + 1_000, 10, ref hp);
        Wipe(m, t);
        m.Tick(t + 300 + m.ResetGraceMs - 100);
        Assert.True(m.InFight);
        m.Tick(t + 300 + m.ResetGraceMs);
        Assert.False(m.InFight); // and not 25 s after the last hit
        Assert.Single(m.AllFights());
    }

    [Fact]
    public void The_boss_killing_a_straggler_after_the_wipe_is_no_new_fight()
    {
        var m = Engine();
        long hp = MaxHp;
        var t = Hits(m, T0 + 1_000, 10, ref hp);
        Wipe(m, t);
        m.Tick(t + 16_000); // the wiped fight is over
        m.OnEvent(new HitEvent(t + 17_000, Boss, Mate, BossSkill, 18_000, HitFlags.None));
        Assert.False(m.InFight);
        // the straggler hits back once and dies: a fight for a moment, dropped when it ends
        m.OnEvent(new HitEvent(t + 17_500, Mate, Boss, Skill, 419, HitFlags.None));
        Assert.True(m.InFight);
        m.OnEvent(new HitEvent(t + 18_000, Boss, Mate, BossSkill, 18_000, HitFlags.None));
        m.OnEvent(new KillEvent(t + 18_000, Mate, Boss, null));
        m.Tick(t + 18_000 + m.BossQuietMs + 1);
        Assert.False(m.InFight);
        Assert.Single(m.Fights());
        // the next pull starts with the players' damage
        hp = MaxHp;
        Hits(m, t + 40_000, 5, ref hp);
        Assert.True(m.InFight);
        var fights = m.AllFights();
        Assert.Equal(2, fights.Count);
        Assert.Equal(t + 40_000, fights[1].StartMs);
    }

    [Fact]
    public void Ticks_and_heals_after_the_reset_do_not_count()
    {
        var m = Engine();
        long hp = MaxHp;
        var t = Hits(m, T0 + 1_000, 10, ref hp);
        Wipe(m, t);
        m.OnEvent(new HitEvent(t + 1_000, Me, Boss, Skill, 3_000, HitFlags.Tick));
        m.OnEvent(new HitEvent(t + 1_500, Mate, Me, 17100010, 5_000, HitFlags.None)); // a heal (family 1710)
        var f = Assert.Single(m.AllFights());
        Assert.Equal(200_000, f.Enemies[Boss].Damage);
        Assert.Equal(0, f.Players[Mate].Healing);
    }

    [Fact]
    public void A_boss_back_at_full_hp_without_deaths_is_no_wipe()
    {
        // a quest boss went from 0.3 % to full HP and died 8 s later without another hit
        var m = Engine();
        long hp = MaxHp;
        var t = Hits(m, T0 + 1_000, 10, ref hp, amount: 49_000);
        m.OnEvent(new HpEvent(t, Boss, MaxHp));
        m.Tick(t + 7_000);
        m.OnEvent(new HpEvent(t + 7_500, Boss, 0));
        m.OnEvent(new KillEvent(t + 7_600, Boss, 0, null));
        m.Tick(t + 12_000);
        var f = Assert.Single(m.AllFights());
        Assert.True(f.Enemies[Boss].Dead);
    }

    [Fact]
    public void A_boss_refilling_its_hp_while_the_party_fights_on_stays_one_fight()
    {
        var m = Engine();
        long hp = MaxHp;
        var t = Hits(m, T0 + 1_000, 10, ref hp);
        m.OnEvent(new KillEvent(t, Mate, Boss, null)); // somebody died a moment ago
        m.OnEvent(new HpEvent(t + 300, Boss, MaxHp));  // a phase: full HP again
        hp = MaxHp;
        var t2 = Hits(m, t + 1_000, 10, ref hp);       // the others keep hitting at once
        m.OnEvent(new KillEvent(t2, Boss, Me, "Me"));
        m.Tick(t2 + 5_000);
        var f = Assert.Single(m.AllFights());
        Assert.True(f.Enemies[Boss].Dead);
        Assert.Equal(400_000, f.Enemies[Boss].Damage);
    }
}
