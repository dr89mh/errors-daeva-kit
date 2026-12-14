using DpsMeter.Meter;
using DpsMeter.Protocol;

namespace CubeRadar.Tests;

/// <summary>The damage numbers: which hits make one number, the big and the small ones, how many stay on screen.</summary>
public class CombatTextTests
{
    private static readonly CombatTextOptions All = new(Heals: true, Taken: true, Ticks: true, Short: true, Icons: true);

    private static CombatPop Hit(uint skill, long amount, HitFlags flags = HitFlags.None, PopKind kind = PopKind.Damage) =>
        new(0, kind, skill, amount, flags);

    private static void Run(CombatTextState s, double now) => s.Update(now, 0.016, _ => 30, (_, _) => 0, 1000);

    [Fact]
    public void Hits_of_one_skill_within_a_moment_are_one_number()
    {
        var s = new CombatTextState();
        s.Add(Hit(1, 10_000), 0.0, All);
        s.Add(Hit(1, 12_000, HitFlags.Crit), 0.2, All);
        s.Add(Hit(1, 11_000), 0.5, All);
        var line = Assert.Single(s.Lines);
        Assert.Equal((33_000L, 3, true), (line.Amount, line.Hits, line.Crit));
        // a pause: a new number; another skill: its own
        s.Add(Hit(1, 9_000), 1.0, All);
        s.Add(Hit(2, 9_000), 1.0, All);
        Assert.Equal(3, s.Lines.Count);
        // a number does not grow for ever
        var t = 1.0;
        for (var i = 0; i < 10; i++) s.Add(Hit(3, 1_000), t += 0.3, All);
        Assert.True(s.Lines.Count(l => l.Skill == 3) >= 2);
    }

    [Fact]
    public void Kinds_of_hits_are_counted_and_slow_hits_fly_out()
    {
        var s = new CombatTextState();
        // a skill whose hits come one by one (like Heart Gore): every added hit flies out of the number
        s.Add(Hit(1, 15_000), 0.0, All);
        s.Add(Hit(1, 15_500, HitFlags.Perfect), 0.18, All);
        s.Add(Hit(1, 16_000, HitFlags.Double | HitFlags.Crit), 0.36, All);
        var line = Assert.Single(s.Lines);
        Assert.Equal((3, 1, 1, true), (line.Hits, line.Perfects, line.Doubles, line.Crit));
        Assert.Equal([HitFlags.Perfect, HitFlags.Double | HitFlags.Crit], line.Chips.Select(c => c.Flags));
        // hits that land all at once: one number, nothing flies out
        s.Add(Hit(2, 9_000), 1.0, All);
        s.Add(Hit(2, 9_000), 1.02, All);
        s.Add(Hit(2, 9_000), 1.04, All);
        Assert.Empty(s.Lines.Single(l => l.Skill == 2).Chips);
        // the flying ones are gone after a moment
        Run(s, 1.2);
        Assert.Empty(s.Lines.Single(l => l.Skill == 1).Chips);
    }

    [Fact]
    public void Options_leave_out_heals_taken_and_ticks()
    {
        var s = new CombatTextState();
        var none = All with { Heals = false, Taken = false, Ticks = false };
        s.Add(Hit(1, 5_000, kind: PopKind.Heal), 0, none);
        s.Add(Hit(1, 5_000, kind: PopKind.Taken), 0, none);
        s.Add(Hit(1, 5_000, HitFlags.Tick), 0, none);
        s.Add(Hit(1, 0), 0, none); // nothing to show
        Assert.Empty(s.Lines);
        s.Add(Hit(1, 0, HitFlags.Miss), 0, none);
        Assert.True(Assert.Single(s.Lines).Miss);
    }

    [Fact]
    public void Big_and_small_hits_from_the_last_ones()
    {
        var s = new CombatTextState();
        // 40 ordinary hits of about 20k
        for (var i = 0; i < 40; i++) s.Warm(Hit(1, 18_000 + i * 100));
        s.Add(Hit(5, 60_000, HitFlags.Crit), 10, All);
        Assert.True(s.Lines[^1].Big);
        s.Add(Hit(6, 20_000), 10, All);
        Assert.False(s.Lines[^1].Big);
        // small hits of several skills together, without an icon
        s.Add(Hit(7, 1_500), 10, All);
        s.Add(Hit(8, 2_000), 10.1, All);
        var small = Assert.Single(s.Lines, l => l.Small);
        Assert.Equal((3_500L, 2, 0u), (small.Amount, small.Hits, small.Skill));
    }

    [Fact]
    public void Older_numbers_go_when_the_column_is_full_and_fade_after_a_while()
    {
        var s = new CombatTextState();
        for (var i = 0; i < 8; i++) s.Add(Hit((uint)(10 + i), 10_000), i * 0.01, All);
        var showing = s.Lines.Count(l => CombatTextState.Alpha(l, 0.2) >= 1);
        Assert.Equal(CombatTextState.MaxDamage, showing);
        Run(s, 0.5);
        Assert.Equal(CombatTextState.MaxDamage, s.Lines.Count);
        // the newest at the bottom, the older ones above it without overlap
        var ys = s.Lines.Select(l => l.Y).ToList();
        Assert.True(ys.Zip(ys.Skip(1)).All(p => p.First > p.Second));
        Run(s, 5);
        Assert.Empty(s.Lines);
    }
}
