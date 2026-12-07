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

        Assert.Equal(["Daily quests", "Gift"], s.Today.Select(r => r.Label));
        Assert.Equal(1, s.TodayDone);
        Assert.Contains(s.Week, r => r.Label == "Corridors" && r.Kind == RowKind.Check && r.Done);
        Assert.Contains(s.Week, r => r.Label == "Transcendence runs" && r.Value == "4" && r.Of == "/10" && !r.Done);
        // all entries used: done, the bonus entries shown apart
        Assert.Contains(s.Week, r => r.Label == "Ascension trial" && r.Value == "0" && r.Plus == "(+10)" && r.Of == "/3" && r.Done);
        Assert.Equal(["Notes"], s.Notes.Select(r => r.Label));
        Assert.Equal(s.Today.Count + s.Week.Count - s.TodayDone - s.WeekDone, s.LeftToDo);
        Assert.False(s.AnyEstimated);
    }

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
