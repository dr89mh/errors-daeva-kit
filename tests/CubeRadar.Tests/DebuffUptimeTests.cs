using DpsMeter.Meter;

namespace CubeRadar.Tests;

/// <summary>The debuffs tab of the meter: how long at least one debuff of a player was on the boss.</summary>
public class DebuffUptimeTests
{
    private const uint Boss = 100, Add = 200, Player = 7;

    private static EffectSpan Debuff(uint target, long start, long end, uint buff = 137300071) =>
        new(target, buff, Player, EffectKind.Debuff, start, end);

    [Fact]
    public void Overlapping_debuffs_count_once_and_only_inside_the_boss_window()
    {
        // boss from 1 s to 11 s; poison 0–4 s (before the window: 1–4 s counts), a second debuff 3–6 s overlapping it
        var spans = new[] { Debuff(Boss, 0, 4_000), Debuff(Boss, 3_000, 6_000, 140500001) };
        var (covered, window) = Spans.Uptime(spans, [new DebuffWindow(Boss, 1_000, 11_000)]);
        Assert.Equal(10_000, window);
        Assert.Equal(5_000, covered); // 1–6 s
    }

    [Fact]
    public void Debuffs_on_other_enemies_do_not_count()
    {
        var spans = new[] { Debuff(Add, 0, 10_000), Debuff(Boss, 2_000, 4_000) };
        var (covered, window) = Spans.Uptime(spans, [new DebuffWindow(Boss, 0, 10_000)]);
        Assert.Equal(2_000, covered);
        Assert.Equal(10_000, window);
    }

    [Fact]
    public void Two_bosses_add_up_their_windows()
    {
        // two bosses at once: full uptime on one, none on the other is half
        var spans = new[] { Debuff(Boss, 0, 10_000) };
        var (covered, window) = Spans.Uptime(spans,
            [new DebuffWindow(Boss, 0, 10_000), new DebuffWindow(Boss + 1, 0, 10_000)]);
        Assert.Equal(10_000, covered);
        Assert.Equal(20_000, window);
    }

    [Fact]
    public void Empty_windows_are_skipped()
    {
        var (covered, window) = Spans.Uptime([Debuff(Boss, 0, 5_000)], [new DebuffWindow(Boss, 5_000, 5_000)]);
        Assert.Equal(0, covered);
        Assert.Equal(0, window);
    }

    [Fact]
    public void Per_second_in_percent_and_zero_outside_the_window()
    {
        // fight starts at 0; boss from 1 s to 4 s; debuff 1.5–3 s
        var series = Spans.UptimePerSecond([Debuff(Boss, 1_500, 3_000)], [new DebuffWindow(Boss, 1_000, 4_000)], 0, 5);
        Assert.Equal([0, 50, 100, 0, 0], series);
    }
}
