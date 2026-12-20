using CubeRadar.Core.Protocol;
using DpsMeter.Meter;
using DpsMeter.Protocol;

namespace CubeRadar.Tests;

/// <summary>The buff alerts: every own buff with its stacks (<see cref="BuffTracker"/>), what the kit learns about them
/// and the suggestions per class. Patterns from the season 2 raids of 17.12.26.</summary>
public class BuffAlertTests
{
    private const uint Self = 818, Other = 596;
    private const uint Judgment = 122400301, Insignia = AmbushTracker.InsigniaBuff, GaleArrow = 141100461;

    private static BuffTracker Tracker(int job = 0)
    {
        var t = new BuffTracker();
        t.OnEvent(new SelfEvent(0, Self));
        if (job > 0) t.OnEvent(new PlayerEvent(0, Self, "Me", PlayerFaction.Elyos, PcId: (uint)job));
        return t;
    }

    private static BuffEvent Buff(long t, uint buff, uint instance, long duration, uint target = Self) =>
        new(t, target, buff, target, duration, buff / 10, instance);

    [Fact]
    public void Stacks_refreshed_together_count_up_to_four()
    {
        // a Templar's Judgment: every hit repeats all stacks (3 s each) and adds one, four at most
        var t = Tracker();
        t.OnEvent(Buff(1_000, Judgment, 1, 3_000));
        t.OnEvent(Buff(1_500, Judgment, 1, 3_500));
        t.OnEvent(Buff(1_500, Judgment, 2, 3_000));
        t.OnEvent(Buff(2_000, Judgment, 1, 4_000));
        t.OnEvent(Buff(2_000, Judgment, 2, 3_500));
        t.OnEvent(Buff(2_000, Judgment, 3, 3_000));
        var v = t.View(Judgment, 2_500);
        Assert.Equal(3, v.Stacks);
        Assert.Equal(2_500, v.RemainMs);
        Assert.Equal(3_000, v.DurationMs);
        Assert.Equal(0, t.View(Judgment, 5_000).Stacks);
    }

    [Fact]
    public void A_stack_the_next_burst_leaves_out_is_gone()
    {
        // 17.12., Insignia: five stacks, then Insignia Explosion takes them (no end frame) and two new ones come
        var t = Tracker();
        for (var i = 1u; i <= 5; i++) t.OnEvent(Buff(10_000, Insignia, i, 15_000));
        Assert.Equal(5, t.View(Insignia, 10_500).Stacks);
        t.OnEvent(Buff(11_000, Insignia, 6, 15_000));
        t.OnEvent(Buff(11_000, Insignia, 7, 15_000));
        Assert.Equal(2, t.View(Insignia, 11_500).Stacks);
    }

    [Fact]
    public void A_burst_is_not_cut_short_while_it_goes_on()
    {
        // the screen asks for the box between two frames of one burst: the old stacks still count
        var t = Tracker();
        t.OnEvent(Buff(1_000, Judgment, 1, 3_000));
        t.OnEvent(Buff(1_000, Judgment, 2, 3_000));
        t.OnEvent(Buff(2_000, Judgment, 1, 4_000));
        Assert.Equal(2, t.View(Judgment, 2_050).Stacks);
        t.OnEvent(Buff(2_000, Judgment, 2, 4_000));
        t.OnEvent(Buff(2_000, Judgment, 3, 3_000));
        Assert.Equal(3, t.View(Judgment, 2_300).Stacks);
    }

    [Fact]
    public void A_single_buff_cast_again_as_a_new_instance_stays_one()
    {
        // Gale Arrow came back with a new instance id while the old one still ran (17.12.: "max 2" before the burst rule)
        var t = Tracker(job: 13); // job 13..16: Ranger
        t.OnEvent(Buff(1_000, GaleArrow, 40, 10_000));
        t.OnEvent(Buff(8_000, GaleArrow, 41, 10_000));
        Assert.Equal(1, t.View(GaleArrow, 8_500).Stacks);
        var seen = Assert.Single(t.Seen());
        Assert.Equal(1, seen.MaxStacks);
    }

    [Fact]
    public void The_kit_learns_the_class_buffs_with_stacks_and_time()
    {
        var t = Tracker(job: 17); // job 17..20: Assassin
        Assert.Equal(13, t.Class);
        t.OnEvent(Buff(1_000, AmbushTracker.IntentBuff, 1, 7_000));
        t.OnEvent(Buff(3_000, AmbushTracker.IntentBuff, 1, 9_000));
        t.OnEvent(Buff(3_000, AmbushTracker.IntentBuff, 2, 7_000));
        var s = Assert.Single(t.Seen());
        Assert.Equal((13, AmbushTracker.IntentBuff, 3, 2, 7_000L, 3_000L), (s.Class, s.Buff, s.Count, s.MaxStacks, s.DurationMs, s.LastMs));
        Assert.True(t.HasSeen(13, AmbushTracker.IntentBuff));
        Assert.True(t.TakeSeenChanged());
        Assert.False(t.TakeSeenChanged());
    }

    [Fact]
    public void Without_a_record_the_class_comes_from_the_own_skills()
    {
        var t = Tracker();
        Assert.Equal(0, t.Class);
        t.OnEvent(new CastEvent(500, Self, 12_240_000, 9999));
        Assert.Equal(12, t.Class);
        t.OnEvent(Buff(1_000, Judgment, 1, 3_000));
        Assert.Equal(12, Assert.Single(t.Seen()).Class);
    }

    [Fact]
    public void Potions_short_effects_and_other_players_are_not_learned()
    {
        var t = Tracker(job: 17);
        t.OnEvent(Buff(0, 20111011, 1, 10_000));          // Life Potion: eight digits
        t.OnEvent(Buff(0, 130800001, 2, 500));             // half a second
        t.OnEvent(Buff(0, Judgment, 3, 3_000, target: Other));
        t.OnEvent(new BuffEvent(0, Self, Judgment, Other, 3_000, 12240030, 4)); // on me, from someone else
        Assert.Empty(t.Seen());
        Assert.Equal(0, t.View(Judgment, 100).Stacks);
    }

    [Fact]
    public void Insignia_explosion_takes_all_insignia()
    {
        var t = Tracker(job: 17);
        for (var i = 1u; i <= 3; i++) t.OnEvent(Buff(1_000, Insignia, i, 15_000));
        t.OnEvent(new CastEvent(2_000, Self, 13130001, 9999) { Kind = 2 });
        Assert.Equal(0, t.View(Insignia, 2_100).Stacks);
    }

    [Fact]
    public void Warnings_per_buff()
    {
        var t = Tracker();
        t.OnEvent(Buff(0, Judgment, 1, 3_000));
        t.OnEvent(Buff(0, GaleArrow, 1, 10_000));
        Assert.True(t.TakeWarning(Judgment, 2_000, 1_000));
        Assert.False(t.TakeWarning(Judgment, 2_100, 1_000));
        Assert.False(t.TakeWarning(GaleArrow, 2_100, 1_000));
        Assert.True(t.TakeWarning(GaleArrow, 8_600, 1_500));
    }

    [Fact]
    public void A_new_character_starts_without_buffs_but_keeps_what_was_learned()
    {
        var t = Tracker(job: 17);
        t.OnEvent(Buff(0, AmbushTracker.IntentBuff, 1, 7_000));
        t.OnEvent(new SelfEvent(1_000, Self + 1));
        Assert.Equal(0, t.View(AmbushTracker.IntentBuff, 1_000).Stacks);
        Assert.Single(t.Seen());
    }

    [Fact]
    public void Seen_buffs_survive_a_restart()
    {
        var path = Path.Combine(Path.GetTempPath(), $"buffs-seen-{Guid.NewGuid():N}.json");
        try
        {
            var t = Tracker(job: 17);
            t.OnEvent(Buff(1_000, AmbushTracker.IntentBuff, 1, 7_000));
            t.SaveSeen(path);
            var u = new BuffTracker();
            u.LoadSeen(path);
            Assert.True(u.HasSeen(13, AmbushTracker.IntentBuff));
            u.LoadSeen(path + ".missing"); // no file: nothing happens
            File.WriteAllText(path, "{ broken");
            new BuffTracker().LoadSeen(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Suggestions_until_the_user_saves_a_list()
    {
        // an Assassin who never opened the list: Bloodlust with the lead the Ambush helper had
        var w = Assert.Single(BuffPresets.WatchesFor(13, null, 2_000));
        Assert.Equal((AmbushTracker.IntentBuff, "Bloodlust", 3, 2_000), (w.Buff, w.Name, w.MaxStacks, w.LeadMs));
        Assert.Equal(Judgment, Assert.Single(BuffPresets.WatchesFor(12, null, 1_500)).Buff);
        var furor = Assert.Single(BuffPresets.WatchesFor(11, null, 1_500)); // Gladiator: from a guild member's seen list
        Assert.Equal((111000071u, "Furor", 2), (furor.Buff, furor.Name, furor.MaxStacks));
        Assert.Equal("Furor", BuffPresets.NameOf(111000071, _ => "Ruinous Blow"));
        Assert.Empty(BuffPresets.WatchesFor(15, null, 1_500)); // Sorcerer: nothing found yet
        // a saved list wins, also an empty one
        var saved = new Dictionary<int, List<WatchedBuff>> { [13] = [], [12] = [new() { Buff = GaleArrow }] };
        Assert.Empty(BuffPresets.WatchesFor(13, saved, 1_500));
        Assert.Equal("Effect 141100461", Assert.Single(BuffPresets.WatchesFor(12, saved, 1_500)).Name);
        Assert.Equal("Bloodlust", BuffPresets.NameOf(AmbushTracker.IntentBuff, _ => "Basic Attack"));
        Assert.Equal("Gale Arrow", BuffPresets.NameOf(GaleArrow, code => code == GaleArrow / 10 ? "Gale Arrow" : null));
    }
}
