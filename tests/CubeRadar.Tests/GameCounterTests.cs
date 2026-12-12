using DaevaKit;
using DaevaKit.Kit;

namespace CubeRadar.Tests;

/// <summary>The game's counter frames (<c>0B 61</c> all, <c>0C 61</c> one) and how the checklist keeps them.
/// The frames are from our own captures (raid entry on 26.11.2026, an Odyle energy refill on 07.12.2026).</summary>
public class GameCounterTests
{
    private const string List26Nov =
        "4904010000001403030000008085800100000000f07a5c01000000000804000000070006000000040700000020040800000007010900000080858001" +
        "00000000040a0000000e040b00000002040c0000000e010d00000080cba40000000000040e0000000e040f0000000e0c650000000604046600000007" +
        "04670000000701c9000000808580010000000001ca000000808580010000000001cb000000808580010000000001cc000000808580010000000001cd" +
        "000000808580010000000001ce0000008085800100000000008196980000829698000083969800008496980000859698000086969800008796980000" +
        "889698000089969800008a969800008b969800008c96980008018793038f0f04028793030e04038793030e04048793030e04058793030e0406879303" +
        "1504078793032304088793031c04098793030a040a8793030704658793030e04c987930307044d8b93030704b18b93030e04358f93030704998f9303" +
        "0e041d9393030704819393030e04059793030704699793030704b59b930304049d9f93030404bda29303070421a393030e048daa93030704f1aa9303" +
        "0e0445b693030704a9b6930307042dba9303070415be93030704fdc193030704811d2c04030c01b4c404030904814a5d050400824a5d0504834a5d05" +
        "0404844a5d050604854a5d050404864a5d0502";

    private static byte[] Hex(string h) => Convert.FromHexString(h);

    [Fact]
    public void TheWholeListReads()
    {
        var list = new List<KitCounter>();
        Assert.True(CounterFrames.TryParseList(Hex(List26Nov), list));
        Assert.Equal(73, list.Count);
        var by = list.ToDictionary(c => c.Id);
        Assert.Equal(new KitCounter(GameCounters.OdyleEnergy, 0, 1935, 0, 0), by[GameCounters.OdyleEnergy]); // only the bonus left
        Assert.Equal(new KitCounter(GameCounters.Nightmare, 0, 7, 0, 0), by[GameCounters.Nightmare]);
        Assert.Equal(20, by[GameCounters.ShugoFestival].Count);
        Assert.Equal(7, by[GameCounters.DimensionalInvasion].Count);
        Assert.Equal(new KitCounter(GameCounters.AscensionTrial, 3, 9, 0, 0), by[GameCounters.AscensionTrial]);
        Assert.Equal(0, by[GameCounters.LudraEntry].Count); // used when entering Ludra a minute before
        Assert.Equal(new KitCounter(3, 0, 0, 25_200_000, 22_838_000), by[3]); // two times (ms)
    }

    [Fact]
    public void AShortOrStrangeListIsRefused()
    {
        var list = new List<KitCounter>();
        Assert.False(CounterFrames.TryParseList(Hex(List26Nov)[..200], list));
        Assert.Empty(list);
        Assert.False(CounterFrames.TryParseList(Hex("02" + "f0" + "01000000"), list)); // unknown flags
        Assert.False(CounterFrames.TryParseList([], list));
    }

    [Theory]
    [InlineData("010c018793030fd00f01f0000000", GameCounters.OdyleEnergy, 15, 2000)] // crafted refill: +240 bonus
    [InlineData("000c0187930346ec0903", GameCounters.OdyleEnergy, 70, 1260)] // used: entering Ludra
    [InlineData("00040a0000000e02", 10u, 14, 0)] // regenerated
    [InlineData("0000824a5d0503", GameCounters.LudraEntry, 0, 0)] // the entry used, nothing left
    public void AnUpdateReads(string hex, uint id, long count, long bonus)
    {
        Assert.True(CounterFrames.TryParseUpdate(Hex(hex), out var c));
        Assert.Equal(new KitCounter(id, count, bonus, 0, 0), c);
    }

    [Fact]
    public void TheChecklistKeepsCountersPerCharacterAndSharesAccountTickets()
    {
        var book = ChecklistBook.New(new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc));
        book.TakeCounters("Hero", new Dictionary<uint, KitCounter>
        {
            [GameCounters.OdyleEnergy] = new(GameCounters.OdyleEnergy, 45, 1995, 0, 0),
            [GameCounters.ShugoFestival] = new(GameCounters.ShugoFestival, 18, 0, 0, 0),
        }, 1_000);
        Assert.True(book.TakeCounters("Alt", new Dictionary<uint, KitCounter>
        {
            [GameCounters.OdyleEnergy] = new(GameCounters.OdyleEnergy, 300, 0, 0, 0),
            [GameCounters.ShugoFestival] = new(GameCounters.ShugoFestival, 20, 0, 0, 0),
        }, 2_000));
        var hero = book.Characters.Single(c => c.Name == "Hero");
        var alt = book.Characters.Single(c => c.Name == "Alt");
        Assert.Equal(45, book.Counter(hero, GameCounters.OdyleEnergy)!.Count);
        Assert.Equal(300, book.Counter(alt, GameCounters.OdyleEnergy)!.Count);
        Assert.Equal(20, book.Counter(hero, GameCounters.ShugoFestival)!.Count); // the account's tickets, newest
        // an older list does not overwrite a newer shared value
        book.TakeCounters("Hero", new Dictionary<uint, KitCounter> { [GameCounters.ShugoFestival] = new(GameCounters.ShugoFestival, 18, 0, 0, 0) }, 1_500);
        Assert.Equal(20, book.Counter(alt, GameCounters.ShugoFestival)!.Count);
        // a change is remembered with the value before
        book.TakeCounters("Hero", new Dictionary<uint, KitCounter> { [GameCounters.OdyleEnergy] = new(GameCounters.OdyleEnergy, 5, 1995, 0, 0) }, 3_000);
        var odyle = book.Counter(hero, GameCounters.OdyleEnergy)!;
        Assert.Equal((5L, 45L, 3_000L), (odyle.Count, odyle.Before, odyle.ChangedMs));
        // the same values again change nothing but the time seen
        Assert.True(book.TakeCounters("Hero", new Dictionary<uint, KitCounter> { [GameCounters.OdyleEnergy] = new(GameCounters.OdyleEnergy, 5, 1995, 0, 0) }, 4_000));
        Assert.Equal((4_000L, 3_000L), (odyle.SeenMs, odyle.ChangedMs));
        Assert.False(book.TakeCounters("Hero", new Dictionary<uint, KitCounter> { [GameCounters.OdyleEnergy] = new(GameCounters.OdyleEnergy, 5, 1995, 0, 0) }, 4_000));
    }

    [Fact]
    public void CountersSurviveSaveAndLoad()
    {
        var dir = Path.Combine(Path.GetTempPath(), "checklist-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(dir, "characters.json");
            var book = ChecklistBook.Load(path);
            book.TakeCounters("Hero", new Dictionary<uint, KitCounter>
            {
                [GameCounters.OdyleEnergy] = new(GameCounters.OdyleEnergy, 15, 2000, 0, 0),
                [GameCounters.DimensionalInvasion] = new(GameCounters.DimensionalInvasion, 7, 0, 0, 0),
            }, 5_000);
            book.Save();
            var again = ChecklistBook.Load(path);
            var hero = again.Characters.Single();
            Assert.Equal((15L, 2000L, 5_000L), (again.Counter(hero, GameCounters.OdyleEnergy)!.Count, again.Counter(hero, GameCounters.OdyleEnergy)!.Bonus,
                again.Counter(hero, GameCounters.OdyleEnergy)!.SeenMs));
            Assert.Equal(7, again.Shared[GameCounters.DimensionalInvasion].Count);
            Assert.Contains(again.Columns, c => c is { Kind: ColumnKind.Game, Counter: GameCounters.OdyleEnergy });
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void TheListBelongsToTheCharacterThatFollows()
    {
        var t = new CounterTracker();
        t.OnSelf("Hero", 1);
        t.OnFrame(false, Hex("00040a0000000e02"), 2); // the kit started in the middle: a change counts from now on
        Assert.Equal(("Hero", 1), (t.Current!.Character, t.Current.Values.Count));
        // log-in with another character: the list comes first, a change in between belongs to it as well
        t.OnFrame(true, Hex(List26Nov), 3);
        t.OnFrame(false, Hex("010c018793030fd00f01f0000000"), 4);
        Assert.Equal("Hero", t.Current.Character);
        t.OnSelf("Alt", 5);
        Assert.Equal(("Alt", 73), (t.Current.Character, t.Current.Values.Count));
        Assert.Equal(15, t.Current.Values[GameCounters.OdyleEnergy].Count);
        var version = t.Current.Version;
        t.OnSelf("Alt", 6); // a zone change: the same character, nothing new
        Assert.Equal(version, t.Current.Version);
        t.OnFrame(false, Hex("0000824a5d0503"), 7);
        Assert.Equal((version + 1, 7L), (t.Current.Version, t.Current.SeenMs));
    }

    [Fact]
    public void EveryCharacterKeepsItsLastCountersAndSaysIfTheyAreComplete()
    {
        var t = new CounterTracker();
        t.OnSelf("Hero", 1);
        t.OnFrame(false, Hex("00040a0000000e02"), 2); // started in the middle: only the changes
        Assert.False(t.Current!.Complete);
        t.OnFrame(true, Hex(List26Nov), 3);
        t.OnSelf("Alt", 4); // a quick change of characters: Hero's counters are still there
        t.OnFrame(false, Hex("0000824a5d0503"), 5);
        var all = t.All.ToDictionary(k => k.Character);
        Assert.Equal(2, all.Count);
        Assert.Equal((1, false), (all["Hero"].Values.Count, all["Hero"].Complete));
        Assert.Equal((73, true, 5L), (all["Alt"].Values.Count, all["Alt"].Complete, all["Alt"].SeenMs));
        Assert.Same(t.Current, all["Alt"]);
    }

    [Fact]
    public void ACardSaysWhenOnlySomeValuesAreNew()
    {
        var book = new ChecklistBook { Columns = ChecklistBook.Preset() };
        var energy = new Dictionary<uint, KitCounter> { [GameCounters.OdyleEnergy] = new(GameCounters.OdyleEnergy, 30, 0, 0, 0) };
        var nightmare = new Dictionary<uint, KitCounter> { [GameCounters.Nightmare] = new(GameCounters.Nightmare, 5, 0, 0, 0) };
        book.TakeCounters("Hero", energy, 1_000);
        book.TakeCounters("Hero", nightmare, 2_000);
        var ch = book.Characters[0];
        var s = CharacterSummary.Build(book, ch, DateTime.UnixEpoch.AddSeconds(3));
        Assert.Equal((2_000L, false), (s.SeenMs, s.Partial)); // all values known up to the last change
        // a kit started in the middle of the game gets only a change: the rest is from before
        Assert.True(book.TakeCounters("Hero", energy, 5_000, complete: false));
        s = CharacterSummary.Build(book, ch, DateTime.UnixEpoch.AddSeconds(6));
        Assert.Equal((2_000L, true), (s.SeenMs, s.Partial));
        // the next log-in brings the whole list again
        book.TakeCounters("Hero", energy, 9_000);
        s = CharacterSummary.Build(book, ch, DateTime.UnixEpoch.AddSeconds(10));
        Assert.Equal((9_000L, false), (s.SeenMs, s.Partial));
    }

    [Fact]
    public void ChangesBeforeAnyOwnInfoAreNotGuessed()
    {
        var t = new CounterTracker();
        t.OnFrame(false, Hex("00040a0000000e02"), 1);
        Assert.Null(t.Current);
        t.OnSelf("Hero", 2); // no list yet: nothing to show
        Assert.Null(t.Current);
    }

    private static long Ms(int day, int hour, int minute = 0) =>
        ChecklistBook.Ms(new DateTime(2026, 12, day, hour, minute, 0, DateTimeKind.Utc));

    [Fact]
    public void OdyleEnergyGrowsFifteenEveryThreeHours()
    {
        // seen in a capture: 30 before 19:00 UTC, 45 right after
        Assert.Equal(30, GameCounters.Estimate(GameCounters.OdyleEnergy, 30, Ms(7, 18, 10), Ms(7, 18, 59)));
        Assert.Equal(45, GameCounters.Estimate(GameCounters.OdyleEnergy, 30, Ms(7, 18, 10), Ms(7, 19, 0)));
        Assert.Equal(60, GameCounters.Estimate(GameCounters.OdyleEnergy, 30, Ms(7, 18, 10), Ms(7, 22, 30)));
        // 15 at 17:10 local (16:10 UTC): full on 14.12. at 14:00 local, as the game says
        Assert.Equal(825, GameCounters.Estimate(GameCounters.OdyleEnergy, 15, Ms(7, 16, 10), Ms(14, 12, 59)));
        Assert.Equal(840, GameCounters.Estimate(GameCounters.OdyleEnergy, 15, Ms(7, 16, 10), Ms(14, 13, 0)));
        Assert.Equal(840, GameCounters.Estimate(GameCounters.OdyleEnergy, 15, Ms(7, 16, 10), Ms(30, 13, 0)));
        Assert.Equal(900, GameCounters.Estimate(GameCounters.OdyleEnergy, 900, Ms(7, 16, 10), Ms(8, 13, 0))); // above the cap: as seen
    }

    [Fact]
    public void NightmareTicketsGrowTwoAtEveryDailyReset()
    {
        Assert.Equal(2, GameCounters.Estimate(GameCounters.Nightmare, 2, Ms(4, 21, 50), Ms(5, 6, 59)));
        Assert.Equal(8, GameCounters.Estimate(GameCounters.Nightmare, 2, Ms(4, 21, 50), Ms(7, 16, 10)));
        Assert.Equal(15, GameCounters.Estimate(GameCounters.Nightmare, 2, Ms(4, 21, 50), Ms(20, 7, 0)));
        Assert.Equal(3, GameCounters.Estimate(GameCounters.AscensionTrial, 3, Ms(4, 21, 50), Ms(20, 7, 0))); // others: as seen
    }

    [Fact]
    public void ValuesReadLikeInTheGame()
    {
        Assert.Equal("15 +2000", GameCounters.Text(15, new StoredCounter { Count = 15, Bonus = 2000 }));
        Assert.Equal("7", GameCounters.Text(7, new StoredCounter { Count = 7 }));
        Assert.Equal("6:58 h +6:20 h", GameCounters.Text(0, new StoredCounter { TimeMs = 25_099_000, BonusTimeMs = 22_838_000 }));
    }
}
