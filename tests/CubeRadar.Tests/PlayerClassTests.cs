using CubeRadar.Core.Protocol;
using DpsMeter.Meter;
using DpsMeter.Protocol;

namespace CubeRadar.Tests;

/// <summary>A player's class (and so the colour of its row) stays what the player plays: effects of other classes arrive
/// as the player's own (a Gladiator's Predation, a Templar's Guarding Seal, a Chanter's Protection Circle).</summary>
public class PlayerClassTests
{
    private const uint Zone = 600093, Nuakum = 2320910, Boss = 5000, Me = 11, Mate = 12, Summon = 7000;
    private const long T0 = 1_000_000;
    private const uint Assassin = 13010010, Predation = 11340028, GuardingSeal = 12750001, BossArea = 1803235;
    /// <summary>pcId of an Elyos Assassin (job 17..20), race 1 (Elyos) and gender 2 agree with it.</summary>
    private const uint AssassinPcId = 18;

    private static readonly GameData Data = GameData.Load();

    private static MeterEngine Engine()
    {
        var m = new MeterEngine(Data) { MaxFights = 100, MaxBossFights = 100 };
        m.OnEvent(new ZoneEvent(T0, Zone));
        m.OnEvent(new SelfEvent(T0, Me));
        m.OnEvent(new SpawnEvent(T0, Boss, 0, Nuakum, 1_000_000, 0, null));
        return m;
    }

    private static void Hit(MeterEngine m, long t, uint actor, uint skill, uint target = Boss) =>
        m.OnEvent(new HitEvent(t, actor, target, skill, 1_000, HitFlags.None));

    [Fact]
    public void The_record_tells_the_class_and_effects_of_other_classes_do_not_change_it()
    {
        var m = Engine();
        m.OnEvent(new PlayerEvent(T0, Me, "Me", PlayerFaction.Elyos, 0, AssassinPcId));
        Assert.Equal(13, m.EntityTable.Class(Me)); // before any skill
        m.OnEvent(new CastEvent(T0 + 1_000, Me, Predation, Boss));
        Hit(m, T0 + 1_100, Me, Predation);
        Hit(m, T0 + 1_200, Me, GuardingSeal, target: Mate);
        Assert.Equal(13, m.EntityTable.Class(Me));
        Assert.True(m.EntityTable.Players[Me].ClassFromRecord);
    }

    [Fact]
    public void A_record_that_does_not_add_up_tells_nothing()
    {
        Assert.Equal(13, ClassInfo.FromRecord(AssassinPcId, PlayerFaction.Elyos));
        Assert.Equal(0, ClassInfo.FromRecord(AssassinPcId, PlayerFaction.Unknown)); // race or gender did not fit
        Assert.Equal(0, ClassInfo.FromRecord(0, PlayerFaction.Unknown));
    }

    [Fact]
    public void Without_a_record_the_class_used_most_wins()
    {
        var m = Engine();
        for (var i = 0; i < 5; i++) Hit(m, T0 + 1_000 + i * 500, Mate, Assassin);
        Assert.Equal(13, m.EntityTable.Class(Mate));
        // a Gladiator's Predation now and then does not turn the row into a Gladiator
        for (var i = 0; i < 3; i++) m.OnEvent(new CastEvent(T0 + 5_000 + i * 500, Mate, Predation, Boss));
        Assert.Equal(13, m.EntityTable.Class(Mate));
        // a class first taken from an effect gives way once the player's own skills are used more
        var n = Engine();
        n.OnEvent(new CastEvent(T0 + 1_000, Mate, Predation, Boss));
        Assert.Equal(11, n.EntityTable.Class(Mate));
        Hit(n, T0 + 1_500, Mate, Assassin);
        Assert.Equal(11, n.EntityTable.Class(Mate)); // a tie keeps it
        Hit(n, T0 + 2_000, Mate, Assassin);
        Assert.Equal(13, n.EntityTable.Class(Mate));
    }

    [Fact]
    public void Another_character_on_the_same_id_brings_its_own_class()
    {
        var m = Engine();
        m.OnEvent(new PlayerEvent(T0, Mate, "Mate", PlayerFaction.Elyos, 0, AssassinPcId));
        Assert.Equal(13, m.EntityTable.Class(Mate));
        m.OnEvent(new PlayerEvent(T0 + 60_000, Mate, "Other", PlayerFaction.Unknown));
        Assert.False(m.EntityTable.Players[Mate].ClassFromRecord);
        m.OnEvent(new CastEvent(T0 + 61_000, Mate, Predation, Boss));
        Assert.Equal(11, m.EntityTable.Class(Mate));
    }

    [Fact]
    public void A_monster_skill_from_an_id_that_was_a_players_summon_comes_from_the_enemy()
    {
        var m = Engine();
        m.OnEvent(new PlayerEvent(T0, Me, "Me", PlayerFaction.Elyos, 0, AssassinPcId));
        m.OnEvent(new PlayerEvent(T0, Mate, "Mate", PlayerFaction.Elyos, 0, AssassinPcId));
        Hit(m, T0 + 1_000, Me, Assassin);
        Hit(m, T0 + 1_000, Mate, Assassin);
        m.OnEvent(new SpawnEvent(T0 + 1_500, Summon, 0x5F, 1, 0, Me, null)); // the user's summon
        // the boss uses the id for one of its areas, which kills the mate
        m.OnEvent(new HitEvent(T0 + 3_000, Summon, Mate, BossArea, 30_000, HitFlags.None));
        m.OnEvent(new KillEvent(T0 + 3_100, Mate, Summon, null));
        var death = Assert.Single(m.AllFights()[0].DeathLog);
        Assert.Equal(0u, death.SourcePlayer);
        Assert.Equal(L.T("Enemy", "Gegner"), death.Source);
    }
}
