using DaevaKit;
using Xunit;

namespace CubeRadar.Tests;

/// <summary>The character checklist: reset times (07:00 UTC, weekly on Wednesday), what a reset clears, saving.</summary>
public sealed class ChecklistTests
{
    private static DateTime U(int month, int day, int hour, int minute = 0) => new(2026, month, day, hour, minute, 0, DateTimeKind.Utc);

    [Fact]
    public void DailyResetIsAtSevenUtc()
    {
        Assert.Equal(U(12, 6, 7), ChecklistBook.LastDaily(U(12, 7, 6, 59)));
        Assert.Equal(U(12, 7, 7), ChecklistBook.LastDaily(U(12, 7, 7)));
        Assert.Equal(U(12, 8, 7), ChecklistBook.NextDaily(U(12, 7, 7)));
    }

    [Fact]
    public void WeeklyResetIsOnWednesday()
    {
        // 2026-12-07 is a Monday, 2026-12-09 a Wednesday
        Assert.Equal(U(12, 2, 7), ChecklistBook.LastWeekly(U(12, 7, 12)));
        Assert.Equal(U(12, 2, 7), ChecklistBook.LastWeekly(U(12, 9, 6, 59)));
        Assert.Equal(U(12, 9, 7), ChecklistBook.LastWeekly(U(12, 9, 7)));
        Assert.Equal(U(12, 9, 7), ChecklistBook.NextWeekly(U(12, 7, 12)));
    }

    private static (ChecklistBook Book, ChecklistCharacter Ch, Dictionary<ColumnKind, string> Ids) Filled(DateTime created)
    {
        var book = new ChecklistBook
        {
            Columns = Enum.GetValues<ColumnKind>().Select(k => new ChecklistColumn { Name = k.ToString(), Kind = k, Max = 10 }).ToList(),
            DailyResetMs = ChecklistBook.Ms(ChecklistBook.LastDaily(created)),
            WeeklyResetMs = ChecklistBook.Ms(ChecklistBook.LastWeekly(created)),
        };
        book.Seen("Hero", 13, 200_000);
        var ch = book.Characters[0];
        var ids = book.Columns.ToDictionary(c => c.Kind, c => c.Id);
        ch.Set(ids[ColumnKind.WeeklyCheck], "1");
        ch.Set(ids[ColumnKind.DailyCheck], "1");
        ch.Set(ids[ColumnKind.WeeklyCount], "4");
        ch.Set(ids[ColumnKind.DailyCount], "2");
        ch.Set(ids[ColumnKind.Number], "2725");
        ch.Set(ids[ColumnKind.Text], "Guard HM");
        return (book, ch, ids);
    }

    [Fact]
    public void NothingClearsBeforeTheNextReset()
    {
        var (book, ch, _) = Filled(U(12, 8, 10));
        Assert.False(book.ApplyResets(U(12, 9, 6, 59)));
        Assert.Equal(6, ch.Values.Count);
    }

    [Fact]
    public void TheDailyResetClearsOnlyDailyColumns()
    {
        var (book, ch, ids) = Filled(U(12, 7, 10));
        Assert.True(book.ApplyResets(U(12, 8, 7, 30)));
        Assert.Equal("", ch.Get(ids[ColumnKind.DailyCheck]));
        Assert.Equal(0, ch.Count(ids[ColumnKind.DailyCount]));
        Assert.Equal("1", ch.Get(ids[ColumnKind.WeeklyCheck]));
        Assert.Equal(4, ch.Count(ids[ColumnKind.WeeklyCount]));
        Assert.Equal("2725", ch.Get(ids[ColumnKind.Number]));
        Assert.False(book.ApplyResets(U(12, 8, 20)));
    }

    [Fact]
    public void TheWeeklyResetClearsChecksAndCountsButKeepsNumbersAndText()
    {
        var (book, ch, ids) = Filled(U(12, 8, 10));
        Assert.True(book.ApplyResets(U(12, 9, 7)));
        Assert.Equal("", ch.Get(ids[ColumnKind.WeeklyCheck]));
        Assert.Equal(0, ch.Count(ids[ColumnKind.WeeklyCount]));
        Assert.Equal("", ch.Get(ids[ColumnKind.DailyCheck]));
        Assert.Equal("2725", ch.Get(ids[ColumnKind.Number]));
        Assert.Equal("Guard HM", ch.Get(ids[ColumnKind.Text]));
    }

    [Fact]
    public void AKitOffForWeeksClearsOnceAtTheNextStart()
    {
        var (book, ch, ids) = Filled(U(11, 20, 10));
        Assert.True(book.ApplyResets(U(12, 7, 12)));
        Assert.Equal("", ch.Get(ids[ColumnKind.WeeklyCheck]));
        Assert.Equal(ChecklistBook.Ms(U(12, 2, 7)), book.WeeklyResetMs);
        Assert.Equal(ChecklistBook.Ms(U(12, 7, 7)), book.DailyResetMs);
    }

    [Fact]
    public void TheLoggedInCharacterIsAddedAndUpdated()
    {
        var book = ChecklistBook.New(U(12, 7, 12));
        Assert.True(book.Seen("Hero", 13, 227_471));
        Assert.False(book.Seen("Hero", 13, 227_471));
        Assert.True(book.Seen("Hero", 0, 230_000)); // unknown class keeps the known one
        Assert.Equal(13, book.Characters.Single().Class);
        Assert.Equal(230_000, book.Characters.Single().Power);
        Assert.False(book.Seen("", 13, 1));
        Assert.True(book.Seen("Alt", 17, 0));
        Assert.Equal(2, book.Characters.Count);
    }

    [Fact]
    public void SavedAndLoadedAgain()
    {
        var path = Path.Combine(Path.GetTempPath(), "checklist_" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var (book, _, ids) = Filled(U(12, 8, 10));
            book.FilePath = path;
            book.Save();
            Assert.Contains("\"WeeklyCount\"", File.ReadAllText(path)); // kinds as words
            var again = ChecklistBook.Load(path);
            Assert.Equal(path, again.FilePath);
            Assert.Equal(Enum.GetValues<ColumnKind>().Length, again.Columns.Count);
            Assert.Equal("Guard HM", again.Characters.Single().Get(ids[ColumnKind.Text]));
            Assert.Equal(book.WeeklyResetMs, again.WeeklyResetMs);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ANewChecklistHasThePresetColumns()
    {
        var book = ChecklistBook.Load(Path.Combine(Path.GetTempPath(), "does-not-exist-" + Guid.NewGuid().ToString("N"), "c.json"));
        Assert.Contains(book.Columns, c => c is { Kind: ColumnKind.WeeklyCount, Max: 10 });
        Assert.Empty(book.Characters);
        Assert.False(book.ApplyResets(DateTime.UtcNow));
    }
}
