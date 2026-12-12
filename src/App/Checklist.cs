using System.Text.Json;
using System.Text.Json.Serialization;
using DaevaKit.Kit;

namespace DaevaKit;

/// <summary>What a column of the checklist holds and when it clears itself.</summary>
internal enum ColumnKind
{
    /// <summary>A checkmark, cleared at the weekly reset.</summary>
    WeeklyCheck,
    /// <summary>A checkmark, cleared at the daily reset.</summary>
    DailyCheck,
    /// <summary>A count up to <see cref="ChecklistColumn.Max"/>, back to 0 at the weekly reset.</summary>
    WeeklyCount,
    /// <summary>A count up to <see cref="ChecklistColumn.Max"/>, back to 0 at the daily reset.</summary>
    DailyCount,
    /// <summary>A number you type in (energy, tickets); never cleared.</summary>
    Number,
    /// <summary>Free text; never cleared.</summary>
    Text,
    /// <summary>A counter of the game (<see cref="ChecklistColumn.Counter"/>), filled in by the kit, not by hand.</summary>
    Game,
}

internal sealed class ChecklistColumn
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    public ColumnKind Kind { get; set; }
    /// <summary>Counts: the most (e.g. 10 runs). Game counters: the most there can be (0: the known one, if any).</summary>
    public int Max { get; set; }
    /// <summary><see cref="ColumnKind.Game"/>: the id of the game's counter.</summary>
    public uint Counter { get; set; }

    public bool IsCheck => Kind is ColumnKind.WeeklyCheck or ColumnKind.DailyCheck;
    public bool IsCount => Kind is ColumnKind.WeeklyCount or ColumnKind.DailyCount;
    public bool Weekly => Kind is ColumnKind.WeeklyCheck or ColumnKind.WeeklyCount;
    public bool Daily => Kind is ColumnKind.DailyCheck or ColumnKind.DailyCount;

    public static string KindName(ColumnKind k) => k switch
    {
        ColumnKind.WeeklyCheck => "Checkmark, clears weekly",
        ColumnKind.DailyCheck => "Checkmark, clears daily",
        ColumnKind.WeeklyCount => "Counter, clears weekly",
        ColumnKind.DailyCount => "Counter, clears daily",
        ColumnKind.Number => "Number",
        ColumnKind.Game => "From the game",
        _ => "Text",
    };
}

internal sealed class ChecklistCharacter
{
    public string Name { get; set; } = "";
    /// <summary>Class id 11..19 (0 unknown), from the game.</summary>
    public int Class { get; set; }
    /// <summary>Combat power from the game, 0 unknown.</summary>
    public long Power { get; set; }
    /// <summary>Value per column id: "1" for a checkmark, the count, the number or the text.</summary>
    public Dictionary<string, string> Values { get; set; } = new();
    /// <summary>The game's counters of this character as last seen, by counter id.</summary>
    public Dictionary<uint, StoredCounter> Game { get; set; } = new();
    /// <summary>Unix ms up to which the kit had all of the game's counters (the game's whole list at the log-in and every
    /// change after it); 0: unknown. A kit started in the middle of the game gets only the changes, which are newer.</summary>
    public long FullMs { get; set; }
    /// <summary>The pet collection from the last log-in the kit saw: pet id → level and souls; empty if none yet.</summary>
    public Dictionary<uint, StoredPet> Pets { get; set; } = new();
    /// <summary>The pet out at that log-in (0: none) and when the collection came (unix ms, 0: never).</summary>
    public uint ActivePet { get; set; }
    public long PetsMs { get; set; }
    /// <summary>Kinah today, Abyss points, duty missions and supply as the game last sent them.</summary>
    public StoredDaily Daily { get; set; } = new();

    public string Get(string column) => Values.TryGetValue(column, out var v) ? v : "";

    public int Count(string column) => int.TryParse(Get(column), out var n) ? n : 0;

    public void Set(string column, string value)
    {
        if (value.Length == 0) Values.Remove(column);
        else Values[column] = value;
    }
}

/// <summary>
/// The character tracker (%APPDATA%\DaevaKit\characters.json): columns, characters and their values, and the last resets
/// applied. The game resets daily at 07:00 UTC and weekly on Wednesday at 07:00 UTC (Global servers).
/// </summary>
internal sealed class ChecklistBook
{
    public List<ChecklistColumn> Columns { get; set; } = new();
    public List<ChecklistCharacter> Characters { get; set; } = new();
    /// <summary>The game's counters that all characters share (tickets of the account), by counter id.</summary>
    public Dictionary<uint, StoredCounter> Shared { get; set; } = new();
    /// <summary>The last daily / weekly reset already applied (unix ms).</summary>
    public long DailyResetMs { get; set; }
    public long WeeklyResetMs { get; set; }
    /// <summary>Window position and size (0 = default).</summary>
    public int WindowX { get; set; }
    public int WindowY { get; set; }
    public int WindowW { get; set; }
    public int WindowH { get; set; }
    /// <summary>2: the bounds are of the window with the cards (the old table window was much smaller).</summary>
    public int WindowVersion { get; set; }
    /// <summary>The card of the logged-in character on top of the game (like the Shugo app's overlay), and where.</summary>
    public bool Overlay { get; set; } = true;
    /// <summary>The overlay hides in dungeons, raids and other instances.</summary>
    public bool OverlayOutsideInstances { get; set; }
    public int? OverlayX { get; set; }
    public int? OverlayY { get; set; }
    /// <summary>At the Black Cloud Merchant: a list of the pets for sale with your souls, and where.</summary>
    public bool ShopOverlay { get; set; } = true;
    public int? ShopX { get; set; }
    public int? ShopY { get; set; }

    /// <summary>Where it is saved; null: not saved (previews, tests).</summary>
    [JsonIgnore]
    public string? FilePath { get; set; }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static ChecklistBook Load(string path)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<ChecklistBook>(File.ReadAllText(path), Json) is { } book)
            {
                book.FilePath = path;
                return book;
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
        var fresh = New(DateTime.UtcNow);
        fresh.FilePath = path;
        return fresh;
    }

    /// <summary>A new checklist with the preset columns, the resets up to <paramref name="utc"/> counted as done.</summary>
    public static ChecklistBook New(DateTime utc) => new()
    {
        Columns = Preset(), DailyResetMs = Ms(LastDaily(utc)), WeeklyResetMs = Ms(LastWeekly(utc)),
    };

    public void Save()
    {
        if (FilePath is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The columns of a new checklist (taken from a guild member's spreadsheet); every one can be renamed,
    /// changed or deleted.</summary>
    public static List<ChecklistColumn> Preset() =>
    [
        new() { Name = "Odyle energy", Kind = ColumnKind.Game, Counter = GameCounters.OdyleEnergy },
        new() { Name = "Nightmare tickets", Kind = ColumnKind.Game, Counter = GameCounters.Nightmare },
        new() { Name = "Shugo tickets", Kind = ColumnKind.Game, Counter = GameCounters.ShugoFestival },
        new() { Name = "Dimension tickets", Kind = ColumnKind.Game, Counter = GameCounters.DimensionalInvasion },
        new() { Name = "Transcendence runs", Kind = ColumnKind.WeeklyCount, Max = 10 },
        new() { Name = "Corridors", Kind = ColumnKind.WeeklyCheck },
        new() { Name = "Ascension trial", Kind = ColumnKind.Game, Counter = GameCounters.AscensionTrial },
        new() { Name = "FT/Uru", Kind = ColumnKind.WeeklyCheck },
        new() { Name = "Den/Vak", Kind = ColumnKind.WeeklyCheck },
        new() { Name = "Krao", Kind = ColumnKind.WeeklyCheck },
        new() { Name = "Draup", Kind = ColumnKind.WeeklyCheck },
        new() { Name = "Uru", Kind = ColumnKind.WeeklyCheck },
        new() { Name = "Vak", Kind = ColumnKind.WeeklyCheck },
        new() { Name = "FT", Kind = ColumnKind.WeeklyCheck },
        new() { Name = "Den", Kind = ColumnKind.WeeklyCheck },
        new() { Name = "Notes", Kind = ColumnKind.Text },
    ];

    // ----- resets ----------------------------------------------------------------------------------------------------

    public static readonly TimeSpan ResetTime = TimeSpan.FromHours(7); // UTC

    public static long Ms(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();

    /// <summary>The last daily reset at or before <paramref name="utc"/>.</summary>
    public static DateTime LastDaily(DateTime utc)
    {
        var today = utc.Date + ResetTime;
        return utc >= today ? today : today.AddDays(-1);
    }

    /// <summary>The last weekly reset (Wednesday) at or before <paramref name="utc"/>.</summary>
    public static DateTime LastWeekly(DateTime utc)
    {
        var d = LastDaily(utc);
        while (d.DayOfWeek != DayOfWeek.Wednesday) d = d.AddDays(-1);
        return d;
    }

    public static DateTime NextDaily(DateTime utc) => LastDaily(utc).AddDays(1);

    public static DateTime NextWeekly(DateTime utc) => LastWeekly(utc).AddDays(7);

    /// <summary>Clears what a reset since the last call clears. True if anything was due.</summary>
    public bool ApplyResets(DateTime utc)
    {
        var daily = Ms(LastDaily(utc));
        var weekly = Ms(LastWeekly(utc));
        var due = false;
        if (WeeklyResetMs < weekly)
        {
            Clear(c => c.Weekly);
            WeeklyResetMs = weekly;
            due = true;
        }
        if (DailyResetMs < daily)
        {
            Clear(c => c.Daily);
            DailyResetMs = daily;
            due = true;
        }
        return due;
    }

    private void Clear(Func<ChecklistColumn, bool> which)
    {
        foreach (var col in Columns.Where(which))
            foreach (var ch in Characters)
                ch.Values.Remove(col.Id);
    }

    private ChecklistCharacter Character(string name, ref bool changed)
    {
        var ch = Characters.FirstOrDefault(c => c.Name == name);
        if (ch is not null) return ch;
        Characters.Add(ch = new ChecklistCharacter { Name = name });
        changed = true;
        return ch;
    }

    /// <summary>The game's counters of a character (added if new), as the kit got them at <paramref name="seenMs"/>.
    /// Counters of the account go to <see cref="Shared"/>. <paramref name="complete"/>: all of the character's counters
    /// (the game's whole list came for this log-in). True if anything changed.</summary>
    public bool TakeCounters(string name, IReadOnlyDictionary<uint, KitCounter> values, long seenMs, bool complete = true)
    {
        if (name.Length == 0 || values.Count == 0) return false;
        var changed = false;
        var ch = Character(name, ref changed);
        if (complete && seenMs > ch.FullMs)
        {
            ch.FullMs = seenMs;
            changed = true;
        }
        foreach (var c in values.Values)
        {
            var store = GameCounters.IsShared(c.Id) ? Shared : ch.Game;
            if (store.TryGetValue(c.Id, out var old) && old.SeenMs > seenMs) continue; // newer from another character
            if (old is not null && old.Count == c.Count && old.Bonus == c.Bonus && old.TimeMs == c.TimeMs && old.BonusTimeMs == c.BonusTimeMs)
            {
                if (old.SeenMs != seenMs) changed = true;
                old.SeenMs = seenMs;
                continue;
            }
            store[c.Id] = new StoredCounter
            {
                Count = c.Count, Bonus = c.Bonus, TimeMs = c.TimeMs, BonusTimeMs = c.BonusTimeMs, SeenMs = seenMs,
                ChangedMs = old is null ? 0 : seenMs, Before = old?.Count ?? c.Count,
            };
            changed = true;
        }
        return changed;
    }

    /// <summary>Kinah today, Abyss points, duty missions and supply of a character: the parts newer than the kit has.</summary>
    public bool TakeDaily(string name, KitDaily d)
    {
        if (name.Length == 0) return false;
        var changed = false;
        var ch = Character(name, ref changed);
        var s = ch.Daily;
        if (d.KinahMs > s.KinahMs)
        {
            (s.KinahToday, s.KinahMs) = (d.KinahToday, d.KinahMs);
            changed = true;
        }
        if (d.AbyssMs > s.AbyssMs)
        {
            (s.AbyssGained, s.AbyssLimit, s.AbyssMs) = (d.AbyssGained, d.AbyssLimit, d.AbyssMs);
            changed = true;
        }
        if (d.DutyMs > s.DutyMs)
        {
            (s.DutyDone, s.DutyMs) = (d.DutyDone, d.DutyMs);
            changed = true;
        }
        if (d.SupplyMs > s.SupplyMs && d.Supply is { } supply)
        {
            s.Supply = supply.Select(b => new StoredSupply
            {
                Board = b.Board, Kind = b.Kind, EndMs = b.EndMs, Requests = b.Requests, Done = b.Done,
            }).ToList();
            s.SupplyMs = d.SupplyMs;
            changed = true;
        }
        return changed;
    }

    /// <summary>The pet collection of a character from a log-in; an older one than the kit has is left out.</summary>
    public bool TakePets(string name, KitPets pets, long seenMs)
    {
        if (name.Length == 0 || pets.Pets.Count == 0) return false;
        var changed = false;
        var ch = Character(name, ref changed);
        if (seenMs <= ch.PetsMs) return changed;
        ch.Pets = pets.Pets.ToDictionary(p => p.Id, p => new StoredPet { Level = p.Level, Souls = p.Souls });
        ch.ActivePet = pets.Active;
        ch.PetsMs = seenMs;
        return true;
    }

    /// <summary>A counter of a character (or of the account) as last seen, null if never.</summary>
    public StoredCounter? Counter(ChecklistCharacter ch, uint id) =>
        (GameCounters.IsShared(id) ? Shared : ch.Game).TryGetValue(id, out var c) ? c : null;

    /// <summary>The logged-in character: added if new, class and combat power taken over. True if anything changed.</summary>
    public bool Seen(string name, int cls, long power)
    {
        if (name.Length == 0) return false;
        var changed = false;
        var ch = Character(name, ref changed);
        if (cls > 0 && ch.Class != cls)
        {
            ch.Class = cls;
            changed = true;
        }
        if (power > 0 && ch.Power != power)
        {
            ch.Power = power;
            changed = true;
        }
        return changed;
    }
}

/// <summary>A pet of the collection: its level and the souls gathered towards the next one.</summary>
internal sealed class StoredPet
{
    public int Level { get; set; }
    public int Souls { get; set; }
}

/// <summary>A game counter as last seen (<see cref="KitCounter"/>), with when it last changed and what it was before.</summary>
internal sealed class StoredCounter
{
    public long Count { get; set; }
    public long Bonus { get; set; }
    public long TimeMs { get; set; }
    public long BonusTimeMs { get; set; }
    /// <summary>Unix ms when the kit last knew the value.</summary>
    public long SeenMs { get; set; }
    /// <summary>Unix ms of the last change seen (0: none yet) and the count before it.</summary>
    public long ChangedMs { get; set; }
    public long Before { get; set; }
}

/// <summary>Kinah today, Abyss points, duty missions and supply of a character as the game last sent them, each with when
/// (Unix ms, 0: never).</summary>
internal sealed class StoredDaily
{
    public long KinahToday { get; set; }
    public long KinahMs { get; set; }
    public long AbyssGained { get; set; }
    public long AbyssLimit { get; set; }
    public long AbyssMs { get; set; }
    public int DutyDone { get; set; }
    public long DutyMs { get; set; }
    public List<StoredSupply> Supply { get; set; } = new();
    public long SupplyMs { get; set; }
}

/// <summary>A supply board: its kind (1 emergency, 2 weekly), when it ends (Unix ms), its requests and how many are done.</summary>
internal sealed class StoredSupply
{
    public uint Board { get; set; }
    public int Kind { get; set; }
    public long EndMs { get; set; }
    public int Requests { get; set; }
    public int Done { get; set; }
}

/// <summary>What the kit knows about some of the game's counters (from our own captures; the others are listed by id).</summary>
internal static class GameCounters
{
    public const uint OdyleEnergy = 60000001, Nightmare = 4, ShugoFestival = 1, DimensionalInvasion = 8,
        AscensionTrial = 80000001, LudraEntry = 90000002;

    /// <summary>Abyss time of the week: two time budgets (left), the first with a bonus; 10 h a week.</summary>
    public const uint AbyssTime = 3, AbyssTimeExtra = 13;
    public const long AbyssTimeMaxMs = 10 * 3_600_000L;

    /// <summary>What the daily reset adds to a ticket (the most is a week of it).</summary>
    public static int DailyRefill(uint id) => id switch
    {
        Nightmare => 2,
        ShugoFestival => 3,
        DimensionalInvasion => 1,
        _ => 0,
    };

    public sealed record Info(string Name, int Max);

    public static readonly IReadOnlyDictionary<uint, Info> Known = new Dictionary<uint, Info>
    {
        [OdyleEnergy] = new("Odyle energy", 840),
        [Nightmare] = new("Nightmare tickets", 15), // the game shows 8/15 (07.12.2026)
        [ShugoFestival] = new("Shugo Festival tickets", 21),
        [DimensionalInvasion] = new("Dimensional Invasion tickets", 7),
        [AscensionTrial] = new("Ascension trial", 3),
        [LudraEntry] = new("Ludra entry (normal)", 1),
    };

    /// <summary>Counters of the account: the same for every character.</summary>
    public static bool IsShared(uint id) => id is 1 or 8 or 15 or 101 or 60000009;

    /// <summary>Tickets: shown as chips on the card; full ones lose the refill of the daily reset.</summary>
    public static bool IsTicket(uint id) => id is Nightmare or ShugoFestival or DimensionalInvasion;

    /// <summary>Counters the daily reset fills up again (the others are weekly or unknown).</summary>
    public static bool IsDaily(uint id) => false;

    /// <summary>A short name for a ticket chip.</summary>
    public static string ShortName(uint id, string fallback) => id switch
    {
        Nightmare => "Nightmare",
        ShugoFestival => "Shugo",
        DimensionalInvasion => "Invasion",
        _ => fallback,
    };

    public static int MaxOf(uint id) => Known.TryGetValue(id, out var i) ? i.Max : 0;

    public static string NameOf(uint id) => Known.TryGetValue(id, out var i) ? i.Name : $"Counter {id}";

    /// <summary>The count now, from the one last seen: Odyle energy regenerates 15 every 3 hours (01:00, 04:00 … UTC),
    /// Nightmare tickets 2 at every daily reset, each up to its most. Others stay as seen.</summary>
    public static long Estimate(uint id, long count, long seenMs, long nowMs)
    {
        if (nowMs <= seenMs) return count;
        switch (id)
        {
            case OdyleEnergy when count < MaxOf(id):
                return Math.Min(MaxOf(id), count + 15 * Ticks(seenMs, nowMs, TimeSpan.FromHours(3), TimeSpan.FromHours(1)));
            case Nightmare when count < MaxOf(id):
                return Math.Min(MaxOf(id), count + 2 * Ticks(seenMs, nowMs, TimeSpan.FromDays(1), ChecklistBook.ResetTime));
            default:
                return count;
        }
    }

    /// <summary>How many times the clock passed <paramref name="offset"/> + n × <paramref name="every"/> (UTC) after
    /// <paramref name="fromMs"/> up to <paramref name="toMs"/>.</summary>
    public static long Ticks(long fromMs, long toMs, TimeSpan every, TimeSpan offset)
    {
        var step = (long)every.TotalMilliseconds;
        var off = (long)offset.TotalMilliseconds;
        return Math.Max(0, Math.Max(0, toMs - off) / step - Math.Max(0, fromMs - off) / step);
    }

    /// <summary>The value as text: "45", "15 +2000" (with the bonus), "6:58 h" (time budgets).</summary>
    public static string Text(long count, StoredCounter c)
    {
        if (count == 0 && c.Bonus == 0 && (c.TimeMs > 0 || c.BonusTimeMs > 0))
            return Hours(c.TimeMs) + (c.BonusTimeMs > 0 ? " +" + Hours(c.BonusTimeMs) : "");
        return c.Bonus > 0 ? $"{count} +{c.Bonus}" : count.ToString();
    }

    private static string Hours(long ms) => $"{ms / 3_600_000}:{ms / 60_000 % 60:00} h";
}
