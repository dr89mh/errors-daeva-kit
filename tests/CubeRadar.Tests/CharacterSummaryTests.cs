using DaevaKit;
using DaevaKit.Kit;
using Xunit;

namespace CubeRadar.Tests;

/// <summary>The card of a character (Shugo style): Odyle refill and "full at", what goes to waste, today / this week.</summary>
public sealed class CharacterSummaryTests
{
    // 2026-12-07 is a Monday
    private static DateTime U(int month, int day, int hour, int minute = 0) => new(2026, month, day, hour, minute, 0, DateTimeKind.Utc);

    private static ChecklistBook With(DateTime seen, params (string Name, KitCounter[] Counters)[] chars)
    {
        var book = ChecklistBook.New(seen);
        foreach (var (name, counters) in chars)
            book.TakeCounters(name, counters.ToDictionary(c => c.Id), ChecklistBook.Ms(seen));
        return book;
    }

    [Fact]
    public void EnergyRefillsEveryThreeHoursAndIsFullWhenTheStepsAreDone()
    {
        // as the Shugo app showed it on 07.12. 17:06 local: ≈535 (+2,000)/840, refill in 2h 53m, full Thu 08:00 local
        var at = U(12, 7, 16, 6);
        var book = With(at, ("Hero", [new KitCounter(GameCounters.OdyleEnergy, 535, 2000, 0, 0)]));
        var e = CharacterSummary.Build(book, book.Characters[0], at).Energy!;
        Assert.True(e.Known);
        Assert.Equal(535, e.Count);
        Assert.Equal(2000, e.Bonus);
        Assert.False(e.Estimated);
        Assert.Equal(U(12, 7, 19), e.RefillUtc);
        Assert.Equal(U(12, 10, 7), e.FullUtc); // 21 steps of 15
    }

    [Fact]
    public void FullEnergyGoesToWasteAtTheNextRefill()
    {
        var book = With(U(12, 7, 16, 6), ("Hero", [new KitCounter(GameCounters.OdyleEnergy, 830, 0, 0, 0)]));
        var s = CharacterSummary.Build(book, book.Characters[0], U(12, 7, 22, 30)); // grown at 19:00 and 22:00
        Assert.Equal(840, s.Energy!.Count);
        Assert.True(s.Energy.Estimated);
        Assert.True(s.Energy.Full);
        Assert.Null(s.Energy.FullUtc);
        var waste = Assert.Single(s.Waste);
        Assert.Equal("Odyle energy", waste.Label);
        Assert.Equal(U(12, 8, 1), waste.LostUtc);
        Assert.True(s.AnyEstimated);
    }

    [Fact]
    public void FullTicketsLoseTheDailyRefillAndTheAccountsShowOnce()
    {
        var at = U(12, 7, 20);
        var book = With(at,
            ("Hero", [new KitCounter(GameCounters.ShugoFestival, 21, 0, 0, 0), new KitCounter(GameCounters.Nightmare, 15, 0, 0, 0)]),
            ("Alt", [new KitCounter(GameCounters.Nightmare, 3, 0, 0, 0)]));
        var cards = book.Characters.Select(c => CharacterSummary.Build(book, c, at)).ToList();
        Assert.Equal(2, cards[0].Waste.Count); // Shugo tickets of the account, Nightmare of Hero
        Assert.Single(cards[1].Waste); // only the account's Shugo tickets
        var all = CharacterSummary.AllWaste(cards);
        Assert.Equal(2, all.Count);
        Assert.Contains(all, x => x.Waste.Shared && x.Character is null);
        Assert.Contains(all, x => !x.Waste.Shared && x.Character?.Name == "Hero");
        Assert.All(all, x => Assert.Equal(U(12, 8, 7), x.Waste.LostUtc));
        Assert.Equal(["Nightmare", "Shugo", "Invasion"], cards[0].Tickets.Select(t => t.Label));
        Assert.True(cards[0].Tickets.Single(t => t.Label == "Invasion").Unknown);
    }

    [Fact]
    public void LinesGoToTodayThisWeekAndNotes()
    {
        var at = U(12, 7, 20);
        var book = With(at, ("Hero", [new KitCounter(GameCounters.AscensionTrial, 0, 10, 0, 0)]));
        book.Columns.Add(new ChecklistColumn { Name = "Daily quests", Kind = ColumnKind.DailyCount, Max = 3 });
        book.Columns.Add(new ChecklistColumn { Name = "Gift", Kind = ColumnKind.DailyCheck });
        var ch = book.Characters[0];
        ch.Set(book.Columns.First(c => c.Name == "Daily quests").Id, "3");
        ch.Set(book.Columns.First(c => c.Name == "Corridors").Id, "1");
        ch.Set(book.Columns.First(c => c.Name == "Transcendence runs").Id, "4");
        var s = CharacterSummary.Build(book, ch, at);

        // the game's lines first: not seen yet without the frames of the day
        Assert.Equal(["Duty Missions", "Kinah cap", "Supply: emergency", "Daily quests", "Gift"], s.Today.Select(r => r.Label));
        Assert.All(s.Today.Take(3), r => Assert.True(r.Unknown));
        Assert.Equal(1, s.TodayDone);
        Assert.Contains(s.Week, r => r.Label == "Corridors" && r.Kind == RowKind.Check && r.Done);
        Assert.Contains(s.Week, r => r.Label == "Transcendence runs" && r.Value == "4" && r.Of == "/10" && !r.Done);
        // all entries used: done, the bonus entries shown apart
        Assert.Contains(s.Week, r => r.Label == "Ascension trial" && r.Value == "0" && r.Plus == "(+10)" && r.Of == "/3" && r.Done);
        Assert.Equal(["Notes"], s.Notes.Select(r => r.Label));
        Assert.Equal(s.Today.Count + s.Week.Count - s.TodayDone - s.WeekDone, s.LeftToDo);
        Assert.False(s.AnyEstimated);
    }

    /// <summary>A character at a log-in on 12.12. 22:03 local, as the Shugo app showed it.</summary>
    private static ChecklistBook Played(DateTime at)
    {
        var book = With(at, ("Hero",
        [
            new KitCounter(GameCounters.AscensionTrial, 2, 10, 0, 0),
            new KitCounter(GameCounters.AbyssTime, 0, 0, 25_077_000, 22_838_000),
            new KitCounter(GameCounters.AbyssTimeExtra, 0, 0, 10_800_000, 0),
            new KitCounter(GameCounters.ShugoFestival, 19, 0, 0, 0),
            new KitCounter(GameCounters.DimensionalInvasion, 6, 0, 0, 0),
            new KitCounter(GameCounters.Nightmare, 8, 20, 0, 0),
        ]));
        var ms = ChecklistBook.Ms(at);
        book.TakeDaily("Hero", new KitDaily(KinahToday: 0, KinahMs: ms, AbyssGained: 590_157, AbyssLimit: 5_500_000, AbyssMs: ms,
            DutyDone: 5, DutyMs: ms,
            Supply: [new KitSupply(5402214, 1, 0, ChecklistBook.Ms(U(12, 13, 7)), 10, 1), new KitSupply(5402221, 2, 0, ChecklistBook.Ms(U(12, 16, 7)), 10, 3)],
            SupplyMs: ms));
        return book;
    }

    [Fact]
    public void TheDayFromTheGameAsTheShugoAppShowsIt()
    {
        var at = U(12, 12, 21, 3);
        var book = Played(at);
        var s = CharacterSummary.Build(book, book.Characters[0], at);
        Assert.Equal(0, s.KinahToday);
        Assert.Equal((590_157L, 5_500_000L), s.Abyss);
        string Line(CardRow r) => $"{r.Label} {r.Value}{r.Plus}{r.Of}";
        Assert.Equal(["Duty Missions 5/5", "Kinah cap 0/1,000,000", "Supply: emergency 1/10"], s.Today.Take(3).Select(Line));
        Assert.Equal(["Ascension trial 2(+10)/3", "Abyss time 9h 57m(+6h 20m)/10h", "Supply: weekly 3/10"], s.Week.Take(3).Select(Line));
        Assert.True(s.Today[0].Done);
        Assert.False(s.Today[1].Done);

        // after the daily reset: no Kinah and no missions yet, a new emergency board; the weekly one runs on
        var next = CharacterSummary.Build(book, book.Characters[0], U(12, 13, 9));
        Assert.Equal(["Duty Missions 0/5", "Kinah cap 0/1,000,000", "Supply: emergency 0/10"], next.Today.Take(3).Select(Line));
        Assert.Equal("Supply: weekly 3/10", Line(next.Week[2]));
    }

    [Fact]
    public void TheRefillIsLostWithoutRoomAndFillsUpTheTickets()
    {
        var at = U(12, 12, 21, 3);
        var book = Played(at);
        var s = CharacterSummary.Build(book, book.Characters[0], at);
        // Shugo 19 + 3 > 21: lost; Invasion 6 + 1 = 7: full; Nightmare 8 + 2 < 15: nothing
        Assert.Equal([("Shugo tickets", true), ("Dimension tickets", false)], s.Waste.Select(w => (w.Label, w.Lost)));
        Assert.All(s.Waste, w => Assert.Equal(U(12, 13, 7), w.LostUtc));
        Assert.Equal(["Shugo tickets"], CharacterSummary.AllWaste([s]).Select(x => x.Waste.Label));
    }

    [Theory]
    [InlineData(590_157, "590.16k")]
    [InlineData(5_500_000, "5.5M")]
    [InlineData(1_000_000, "1M")]
    [InlineData(980, "980")]
    public void BigNumbersAreShort(long n, string text) => Assert.Equal(text, CharacterSummary.Compact(n));

    [Fact]
    public void TimesAreShortAsInTheShugoApp()
    {
        Assert.Equal("1d 14h", CharacterSummary.Short(new TimeSpan(1, 14, 20, 0)));
        Assert.Equal("14h 53m", CharacterSummary.Short(new TimeSpan(14, 53, 10)));
        Assert.Equal("53m", CharacterSummary.Short(new TimeSpan(0, 52, 30)));
        Assert.Equal("1m", CharacterSummary.Short(TimeSpan.FromSeconds(10)));
        Assert.Equal("1m", CharacterSummary.Short(TimeSpan.FromMinutes(-5)));
    }
}
