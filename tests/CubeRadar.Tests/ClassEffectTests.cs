using CubeRadar.Core.Protocol;
using DpsMeter.Meter;
using DpsMeter.Protocol;

namespace CubeRadar.Tests;

/// <summary>The Assassin's Bloodlust and Insignia in the meter's buff tables (16.12.26: missing, they sit in the basic
/// attack's range of effect ids) and the server clock their ends come in.</summary>
public class ClassEffectTests
{
    private const uint Zone = 600093, Nuakum = 2320910, Boss = 5000, Me = 11;
    private const long MaxHp = 100_000_000, T0 = 1_000_000;
    /// <summary>Server clock minus capture clock in these tests (the real one was 1.2–1.4 s ahead of the PC on 16.12.).</summary>
    private const long Server = 1_797_416_000_000;

    private static readonly GameData Data = GameData.Load();

    private static MeterEngine Engine(bool heartbeat = true)
    {
        var m = new MeterEngine(Data) { MaxFights = 100, MaxBossFights = 100 };
        m.OnEvent(new ZoneEvent(T0, Zone));
        m.OnEvent(new SelfEvent(T0, Me));
        m.OnEvent(new PlayerEvent(T0, Me, "Me", PlayerFaction.Unknown));
        m.OnEvent(new SpawnEvent(T0, Boss, 0, Nuakum, MaxHp, 0, null));
        if (heartbeat) m.OnServerTime(T0 + Server, T0);
        return m;
    }

    /// <summary>A stack of an effect on the user: <paramref name="sinceFirst"/> after the stack's first start the game
    /// says that plus the full time as the duration; the end in server time is the full time from now.</summary>
    private static BuffEvent Stack(long t, uint buff, long full, long sinceFirst, uint instance, uint source) =>
        new(t, Me, buff, Me, sinceFirst + full, source, instance) { Expiry = t + full + Server };

    /// <summary>The user hits the boss every second from 1 s to 30 s; returns the fight (over).</summary>
    private static Fight Fight(MeterEngine m, Action<long> at)
    {
        var hp = MaxHp;
        for (var t = T0 + 1_000; t <= T0 + 30_000; t += 1_000)
        {
            m.OnEvent(new HitEvent(t, Me, Boss, 13010010, 10_000, HitFlags.None));
            hp -= 10_000;
            m.OnEvent(new HpEvent(t, Boss, hp));
            at(t); // after the hit: the fight runs
        }
        m.Tick(T0 + 90_000);
        return m.AllFights().Single(f => f.HasBoss);
    }

    private static EffectRow Row(MeterEngine m, Fight f, uint buff) =>
        m.Detail(f.Id, Me, null, Mode.BuffsReceived)!.Effects.OfType<EffectRow>().Single(r => r.Buff == buff);

    [Fact]
    public void Bloodlust_is_named_and_its_uptime_ends_where_the_server_says()
    {
        var m = Engine();
        var f = Fight(m, t =>
        {
            // Ambush at 1 s, again at 4 s (the stack says 3 s + 7 s = 10 s), then nothing: up from 1 s to 11 s
            if (t == T0 + 1_000) m.OnEvent(Stack(t, AmbushTracker.IntentBuff, 7_000, 0, 200, 13060007));
            if (t == T0 + 4_000)
            {
                m.OnEvent(Stack(t, AmbushTracker.IntentBuff, 7_000, 3_000, 200, 13060007));
                m.OnEvent(Stack(t, AmbushTracker.IntentBuff, 7_000, 0, 201, 13060007));
            }
        });

        var row = Row(m, f, AmbushTracker.IntentBuff);
        Assert.Equal("Bloodlust", row.Name);
        Assert.Equal(EffectKind.Self, row.Kind);
        Assert.Equal(13060000u, row.Code); // the Ambush icon, not the basic attack's
        var window = f.EndMs(0) - f.StartMs;
        Assert.Equal(10_000.0 / window, row.Uptime, 3); // not 13 s (4 s + 10 s from the duration)
    }

    [Fact]
    public void Without_the_heartbeat_the_duration_counts()
    {
        var m = Engine(heartbeat: false);
        var f = Fight(m, t =>
        {
            if (t == T0 + 1_000) m.OnEvent(Stack(t, AmbushTracker.IntentBuff, 7_000, 0, 200, 13060007));
            if (t == T0 + 4_000) m.OnEvent(Stack(t, AmbushTracker.IntentBuff, 7_000, 3_000, 200, 13060007));
        });
        Assert.Equal(13_000.0 / (f.EndMs(0) - f.StartMs), Row(m, f, AmbushTracker.IntentBuff).Uptime, 3);
    }

    [Fact]
    public void Insignia_Explosion_uses_up_the_Insignia()
    {
        var m = Engine();
        var f = Fight(m, t =>
        {
            // Insignia at 2 s (15 s), Insignia Explosion pressed at 5 s: up 3 s, not 15 s
            if (t == T0 + 2_000) m.OnEvent(Stack(t, AmbushTracker.InsigniaBuff, 15_000, 0, 206, 13720006));
            if (t == T0 + 5_000) m.OnEvent(new CastEvent(t, Me, 13130010, Boss) { Kind = 2 });
        });
        Assert.Equal(3_000.0 / (f.EndMs(0) - f.StartMs), Row(m, f, AmbushTracker.InsigniaBuff).Uptime, 3);
    }

    [Fact]
    public void An_end_from_the_server_never_moves_an_ordinary_buff()
    {
        // a buff whose server end is a few ms off its duration (clock jitter) keeps the duration's end
        var m = Engine();
        var f = Fight(m, t =>
        {
            if (t == T0 + 2_000) m.OnEvent(new BuffEvent(t, Me, 133500081, Me, 3_000, 13350008, 300) { Expiry = t + 2_960 + Server });
        });
        Assert.Equal(3_000.0 / (f.EndMs(0) - f.StartMs), Row(m, f, 133500081).Uptime, 3);
    }

    [Fact]
    public void The_season_one_mark_on_the_boss_stays_out()
    {
        // before season 2 effect 130000011 was the Assassin's mark on the enemy: the old raids keep their debuff tables
        var m = Engine();
        var f = Fight(m, t =>
        {
            if (t == T0 + 2_000) m.OnEvent(new BuffEvent(t, Boss, AmbushTracker.InsigniaBuff, Me, 15_000, 13720006, 400));
        });
        Assert.DoesNotContain(m.Detail(f.Id, Me, null, Mode.Debuffs)!.Effects.OfType<EffectRow>(),
            r => r.Buff == AmbushTracker.InsigniaBuff);
    }

    [Fact]
    public void The_server_clock_takes_the_least_held_up_heartbeat_of_ten_seconds()
    {
        var c = new ServerClock();
        Assert.Null(c.ToCapture(Server));
        c.OnHeartbeat(Server + 1_300, 1_000);
        c.OnHeartbeat(Server + 1_350, 2_550); // held up 1.5 s by a lag spike
        Assert.Equal(Server + 300, c.Offset);
        c.OnHeartbeat(Server + 12_000, 12_100); // the first one is more than 10 s old now
        Assert.Equal(Server - 100, c.Offset);
        Assert.Equal(5_100, c.ToCapture(Server + 5_000));
    }
}
