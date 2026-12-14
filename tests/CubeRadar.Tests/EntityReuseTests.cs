using DpsMeter.Meter;
using CubeRadar.Core.Protocol;
using DpsMeter.Protocol;

namespace CubeRadar.Tests;

/// <summary>The game reuses entity numbers: what the meter knew of an old one must not stick to the new one.</summary>
public class EntityReuseTests
{
    [Fact]
    public void A_monster_with_the_number_of_a_summon_is_a_monster()
    {
        var e = new Entities();
        e.Spawned(new SpawnEvent(1_000, 777, 0x5F, 0, 0, 42, null));
        Assert.True(e.IsSummon(777));
        // the summon's end was missed; the number comes back as the boss (Eternal Ludra)
        e.Spawned(new SpawnEvent(60_000, 777, 0, 2300290, 342_342_000, 0, null));
        Assert.False(e.IsSummon(777));
        Assert.Equal(2300290u, e.NpcOf(777)?.Code);
    }

    [Fact]
    public void A_new_recording_forgets_who_was_who()
    {
        var e = new Entities();
        e.SetSelf(5);
        e.Named(9, "Mira", PlayerFaction.Unknown, 1313, 17);
        e.Spawned(new SpawnEvent(1_000, 777, 0x5F, 0, 0, 9, null));
        e.Forget();
        Assert.False(e.IsSummon(777));
        Assert.False(e.IsPlayer(9));
        Assert.Equal(0u, e.Self);
    }
}
