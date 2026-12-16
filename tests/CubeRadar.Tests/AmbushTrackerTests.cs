using DpsMeter.Meter;
using DpsMeter.Protocol;

namespace CubeRadar.Tests;

/// <summary>The Ambush helper: the cooldown frame <c>47 38</c>, Killing Intent and Insignia stacks, the warnings. The
/// times are those of the season 2 recording of 16.12.26 (seconds × 1000).</summary>
public class AmbushTrackerTests
{
    private const uint Self = 1371, Other = 4100;
    private const uint Intent = AmbushTracker.IntentBuff, Insignia = AmbushTracker.InsigniaBuff;

    private static byte[] Hex(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(h => Convert.ToByte(h, 16)).ToArray();

    private static AmbushTracker Tracker()
    {
        var t = new AmbushTracker();
        t.OnEvent(new SelfEvent(0, Self));
        return t;
    }

    private static BuffEvent Buff(long t, uint instance, long duration, uint buff = Intent, uint target = Self,
        uint source = 13060007) => new(t, target, buff, Self, duration, source, instance);

    private static CastEvent Cast(long t, uint skill, byte kind = 2) => new(t, Self, skill, 9999) { Kind = kind };

    [Fact]
    public void Cooldown_frame_from_the_raid_recording_reads()
    {
        // 14.12.26, 58.483 s: six cooldowns at once
        Assert.True(Cooldowns.TryRead(Hex("06 b0 6e c7 00 82 5b 10 59 c8 00 e2 22 f0 7b ca 00 a2 a9 02 20 f1 ca 00 80 e1 01 " +
                                          "30 18 cb 00 da a7 02 b0 50 cc 00 c4 a6 02"), out var list));
        Assert.Equal(6, list.Count);
        Assert.Equal(new SkillCooldown(13070000, 11_650), list[0]); // Shadowstrike
        Assert.Equal(new SkillCooldown(13130000, 4_450), list[1]);  // Insignia Explosion
        Assert.Equal(new SkillCooldown(13390000, 37_700), list[5]); // Swift Contract
        // Quick Slice takes a second off Insignia Explosion: 2,900 ms left
        Assert.True(Cooldowns.TryRead(Hex("01 10 59 c8 00 d4 16"), out var one));
        Assert.Equal(new SkillCooldown(13130000, 2_900), Assert.Single(one));
    }

    [Fact]
    public void Cooldown_frame_that_does_not_end_exactly_is_not_believed()
    {
        Assert.False(Cooldowns.TryRead(Hex("01 10 59 c8 00 d4 16 00"), out _));
        Assert.False(Cooldowns.TryRead(Hex("02 10 59 c8 00 d4 16"), out _));
        Assert.False(Cooldowns.TryRead(Hex("01 01 02 03 00 d4 16"), out _)); // no skill code
    }

    [Fact]
    public void Every_ambush_sets_all_stacks_to_seven_seconds_and_adds_one()
    {
        var t = Tracker();
        Assert.False(t.View(0).Known);
        // 852.091: first stack; 857.941: the game sends 12,851 ms for it (5.85 s gone + 7 s) and a new one
        t.OnEvent(Buff(852_091, 129, 7_000));
        Assert.Equal(1, t.View(853_000).Stacks);
        Assert.Equal(6_091, t.View(853_000).RemainMs);
        t.OnEvent(Buff(857_941, 129, 12_851));
        t.OnEvent(Buff(857_941, 165, 7_000));
        var v = t.View(858_941);
        Assert.True(v.Known);
        Assert.Equal(2, v.Stacks);
        Assert.Equal(6_000, v.RemainMs);   // both end at 864.94
        Assert.Equal(7_000, v.DurationMs); // the bar counts from the refresh
        // 863.800: the third stack
        t.OnEvent(Buff(863_800, 129, 18_700));
        t.OnEvent(Buff(863_800, 165, 12_849));
        t.OnEvent(Buff(863_800, 191, 7_000));
        Assert.Equal(3, t.View(864_000).Stacks);
        Assert.Equal(3, t.View(870_700).Stacks);
        Assert.Equal(0, t.View(870_800).Stacks);
        Assert.True(t.View(870_800).Known);
    }

    [Fact]
    public void A_stack_that_ran_out_before_the_press_is_gone()
    {
        // 844.591: two stacks until 851.591; Ambush only at 851.943
        var t = Tracker();
        t.OnEvent(Buff(843_192, 76, 7_000, source: 13270017)); // Savage Fang gives one too
        t.OnEvent(Buff(844_591, 76, 8_400, source: 13270017));
        t.OnEvent(Buff(844_591, 91, 7_000));
        Assert.Equal(2, t.View(851_500).Stacks);
        Assert.Equal(0, t.View(851_600).Stacks);
        t.OnEvent(Buff(852_091, 129, 7_000));
        Assert.Equal(1, t.View(852_100).Stacks);
    }

    [Fact]
    public void Other_buffs_and_other_players_do_not_count()
    {
        var t = Tracker();
        t.OnEvent(Buff(0, 79, 3_000, buff: 133500081, source: 13350008)); // Heart Gore's own buff
        t.OnEvent(Buff(0, 1, 5_000, buff: 130612471));                    // Ambush's HP Absorption effect
        t.OnEvent(Buff(0, 2, 7_000, target: Other));                       // someone else's Killing Intent
        t.OnEvent(Buff(0, 3, -1));                                         // until removed
        Assert.False(t.View(1_000).Known);
        Assert.Equal(0, t.View(1_000).Stacks);
        Assert.Equal(0, t.View(1_000).Insignia);
    }

    [Fact]
    public void Insignia_counts_up_to_five_and_the_explosion_uses_them_up()
    {
        var t = Tracker();
        // 843.192: Savage Fang gives five at once
        for (uint i = 71; i <= 75; i++) t.OnEvent(Buff(843_192, i, 15_000, Insignia, source: 13270017));
        Assert.Equal(5, t.View(843_300).Insignia);
        Assert.True(t.TakeInsigniaFull(843_300));
        Assert.False(t.TakeInsigniaFull(843_400));
        // 843.691: Insignia Explosion (the press, not the follow-up the game sets off)
        t.OnEvent(Cast(843_793, 13130007, kind: 0));
        Assert.Equal(5, t.View(843_800).Insignia);
        t.OnEvent(Cast(843_691, 13130250));
        Assert.Equal(0, t.View(843_800).Insignia);
        t.OnEvent(Buff(843_890, 87, 15_000, Insignia, source: 13720006));
        Assert.Equal(1, t.View(843_900).Insignia);
        Assert.Equal(0, t.View(858_900).Insignia); // 15 s later
    }

    [Fact]
    public void Insignia_full_sounds_again_after_the_stacks_were_used()
    {
        var t = Tracker();
        for (uint i = 1; i <= 5; i++) t.OnEvent(Buff(0, i, 15_000, Insignia));
        Assert.True(t.TakeInsigniaFull(100));
        t.OnEvent(Cast(200, 13130250));
        Assert.False(t.TakeInsigniaFull(300));
        for (uint i = 6; i <= 10; i++) t.OnEvent(Buff(400, i, 15_000, Insignia));
        Assert.True(t.TakeInsigniaFull(500));
    }

    [Fact]
    public void Early_end_and_a_new_character_clear_the_stacks()
    {
        var t = Tracker();
        t.OnEvent(Buff(0, 1, 7_000));
        t.OnEvent(Buff(0, 2, 7_000));
        t.OnEvent(new BuffEndEvent(1_000, Self, Intent));
        Assert.Equal(0, t.View(1_000).Stacks);
        t.OnEvent(Buff(2_000, 3, 7_000));
        t.OnEvent(Buff(2_000, 4, 15_000, Insignia));
        t.OnEvent(new SelfEvent(2_500, Self + 1));
        Assert.Equal(0, t.View(3_000).Stacks);
        Assert.Equal(0, t.View(3_000).Insignia);
    }

    [Fact]
    public void Warning_comes_once_per_run_out_inside_the_lead()
    {
        var t = Tracker();
        t.OnEvent(Buff(0, 1, 7_000)); // ends at 7 s
        Assert.False(t.TakeWarning(5_000, 1_500));
        Assert.True(t.TakeWarning(5_600, 1_500));
        Assert.False(t.TakeWarning(5_700, 1_500));
        // pressed Ambush again at 6 s: the stack lasts to 13 s (the game says 13,000 ms from its start), a new warning
        t.OnEvent(Buff(6_000, 1, 13_000));
        t.OnEvent(Buff(6_000, 2, 7_000));
        Assert.False(t.TakeWarning(6_100, 1_500));
        Assert.True(t.TakeWarning(11_600, 1_500));
        Assert.False(t.TakeWarning(11_700, 1_500));
    }

    [Fact]
    public void Stacks_ending_together_give_one_warning()
    {
        // 844.591: Savage Fang's stack ends at 851.592, Ambush's at 851.591
        var t = Tracker();
        t.OnEvent(Buff(843_192, 76, 7_000, source: 13270017));
        t.OnEvent(Buff(844_591, 76, 8_400, source: 13270017));
        t.OnEvent(Buff(844_591, 91, 7_000));
        Assert.True(t.TakeWarning(850_091, 1_500));
        Assert.False(t.TakeWarning(850_141, 1_500));
        Assert.False(t.TakeWarning(851_000, 1_500));
    }

    [Fact]
    public void No_warning_for_a_stack_hardly_longer_than_the_lead()
    {
        var t = Tracker();
        t.OnEvent(Buff(0, 1, 1_800));
        Assert.False(t.TakeWarning(500, 1_500));
    }

    [Fact]
    public void Casts_of_others_and_before_the_own_id_count_for_nothing()
    {
        var t = new AmbushTracker();
        t.OnEvent(Cast(0, 13060150)); // own id not known yet
        t.OnEvent(Buff(5, 1, 7_000));  // nor its buffs
        t.OnEvent(new SelfEvent(10, Self));
        t.OnEvent(new CastEvent(100, Other, 13060150, 9999));
        Assert.Equal(0, t.View(200).LastCastMs);
        Assert.Equal(0, t.View(200).Stacks);
        t.OnEvent(Cast(300, 13060150));
        Assert.Equal(300, t.View(400).LastCastMs);
    }
}
