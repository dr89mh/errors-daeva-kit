namespace DaevaKit;

/// <summary>
/// What the card of a character shows, like the Shugo app: Odyle energy with its refill, the tickets, what goes to waste
/// at the next refill, and what is left to do today and this week. Built from the checklist and the game's counters at
/// a given time; nothing here draws.
/// </summary>
internal sealed class CharacterSummary
{
    public required ChecklistCharacter Character { get; init; }
    public DateTime NowUtc { get; init; }
    public DateTime DailyResetUtc { get; init; }
    public DateTime WeeklyResetUtc { get; init; }
    /// <summary>Odyle energy, null if the checklist has no row for it.</summary>
    public EnergyInfo? Energy { get; init; }
    public List<TicketInfo> Tickets { get; } = new();
    public List<WasteInfo> Waste { get; } = new();
    public List<CardRow> Today { get; } = new();
    public List<CardRow> Week { get; } = new();
    public List<CardRow> Notes { get; } = new();
    /// <summary>Kinah gained today towards the daily cap, null if never seen.</summary>
    public long? KinahToday { get; init; }
    public const long KinahCap = 1_000_000;
    /// <summary>Abyss points gained and their cap, null if never seen.</summary>
    public (long Gained, long Limit)? Abyss { get; init; }
    /// <summary>When the kit last got the game's counters of this character (unix ms, 0: never): the time it last had all
    /// of them when it knows that, else the newest value.</summary>
    public long SeenMs { get; init; }
    /// <summary>Some values are newer than <see cref="SeenMs"/>: the kit started in the middle of the game and got only the
    /// changes since (a change of characters or a dungeon brings the whole list).</summary>
    public bool Partial { get; init; }

    public int TodayDone => Today.Count(r => r.Done);
    public int WeekDone => Week.Count(r => r.Done);
    public int LeftToDo => Today.Count(r => !r.Done) + Week.Count(r => !r.Done);
    /// <summary>A value shown is grown since it was seen (≈).</summary>
    public bool AnyEstimated => Energy is { Estimated: true } || Tickets.Any(t => t.Estimated) || Today.Concat(Week).Any(r => r.Estimated);

    /// <summary>Odyle energy regenerates 15 every 3 hours, at 01:00, 04:00 … 22:00 UTC.</summary>
    public static readonly TimeSpan EnergyEvery = TimeSpan.FromHours(3), EnergyAt = TimeSpan.FromHours(1);
    public const int EnergyStep = 15;

    public static CharacterSummary Build(ChecklistBook book, ChecklistCharacter ch, DateTime utc)
    {
        var now = ChecklistBook.Ms(utc);
        var daily = ChecklistBook.NextDaily(utc);
        var energyCol = book.Columns.FirstOrDefault(c => c.Kind == ColumnKind.Game && c.Counter == GameCounters.OdyleEnergy);
        var energy = energyCol is null ? null : EnergyOf(book, ch, energyCol, utc);
        var lastDaily = ChecklistBook.Ms(ChecklistBook.LastDaily(utc));
        var day = ch.Daily;
        var s = new CharacterSummary
        {
            Character = ch, NowUtc = utc, DailyResetUtc = daily, WeeklyResetUtc = ChecklistBook.NextWeekly(utc), Energy = energy,
            SeenMs = ch.FullMs > 0 ? ch.FullMs : ch.Game.Count > 0 ? ch.Game.Values.Max(c => c.SeenMs) : 0,
            Partial = ch.FullMs > 0 && ch.Game.Values.Any(c => c.SeenMs > ch.FullMs),
            // seen before today's reset: nothing gained since
            KinahToday = day.KinahMs <= 0 ? null : day.KinahMs < lastDaily ? 0 : day.KinahToday,
            Abyss = day.AbyssMs <= 0 ? null : (day.AbyssGained, day.AbyssLimit),
        };
        if (energy is { Known: true, Full: true, RefillUtc: { } refill })
            s.Waste.Add(new WasteInfo("Odyle energy", $"{energy.Count}/{energy.Max}", false, refill, $"{EnergyStep} are lost every 3 h"));

        // from the game, before your own lines: today the duty missions, the Kinah cap and the emergency supply; this week
        // the Abyss time and the weekly supply
        s.Today.Add(day.DutyMs <= 0 ? Unseen("Duty Missions")
            : Of("Duty Missions", day.DutyMs < lastDaily ? 0 : day.DutyDone, DutyMissions));
        s.Today.Add(s.KinahToday is { } kinah ? Of("Kinah cap", kinah, KinahCap) : Unseen("Kinah cap"));
        s.Today.Add(SupplyRow("Supply: emergency", day, 1, now));
        var weekGame = new List<CardRow> { AbyssTimeRow(book, ch), SupplyRow("Supply: weekly", day, 2, now) };
        foreach (var col in book.Columns)
        {
            if (col == energyCol) continue;
            if (col.Kind == ColumnKind.Game && GameCounters.IsTicket(col.Counter))
            {
                var c = book.Counter(ch, col.Counter);
                var max = col.Max > 0 ? col.Max : GameCounters.MaxOf(col.Counter);
                var count = c is null ? 0 : GameCounters.Estimate(col.Counter, c.Count, c.SeenMs, now);
                var t = new TicketInfo(col, GameCounters.ShortName(col.Counter, col.Name), count, c?.Bonus ?? 0, max,
                    c is not null && count != c.Count, GameCounters.IsShared(col.Counter), c is null);
                s.Tickets.Add(t);
                // the refill at the daily reset: lost when there is no room for it, full with it
                var refillAdds = GameCounters.DailyRefill(col.Counter);
                if (!t.Unknown && max > 0 && (t.Full || refillAdds > 0 && count + refillAdds >= max))
                {
                    var lost = count + Math.Max(1, refillAdds) > max;
                    s.Waste.Add(new WasteInfo(col.Name, $"{count}/{max}", t.Shared, daily,
                        lost ? "the next refill is lost" : "full with the next refill", lost));
                }
                continue;
            }
            var row = RowOf(book, ch, col, now);
            if (row.Kind == RowKind.Note) s.Notes.Add(row);
            else if (col.Daily || col.Kind == ColumnKind.Game && GameCounters.IsDaily(col.Counter)) s.Today.Add(row);
            else if (col.Kind == ColumnKind.Game) weekGame.Insert(weekGame.Count - 2, row);
            else s.Week.Add(row);
        }
        s.Week.InsertRange(0, weekGame);
        return s;
    }

    public const int DutyMissions = 5;

    private static CardRow Unseen(string label) => new(null, RowKind.Game, label, "not seen yet", null, null, false, true, false);

    private static CardRow Of(string label, long value, long max) =>
        new(null, RowKind.Game, label, value.ToString("N0", Inv), null, "/" + max.ToString("N0", Inv), value >= max, false, false);

    private static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;

    /// <summary>The supply board of a kind: done of its requests; a board that ended since is a new one with none done.</summary>
    private static CardRow SupplyRow(string label, StoredDaily day, int kind, long now)
    {
        if (day.SupplyMs <= 0 || day.Supply.FirstOrDefault(b => b.Kind == kind) is not { } board) return Unseen(label);
        return Of(label, now >= board.EndMs ? 0 : board.Done, board.Requests);
    }

    /// <summary>The Abyss time left this week: both budgets together, the bonus apart, "9h 57m (+6h 20m)/10h".</summary>
    private static CardRow AbyssTimeRow(ChecklistBook book, ChecklistCharacter ch)
    {
        var a = book.Counter(ch, GameCounters.AbyssTime);
        var b = book.Counter(ch, GameCounters.AbyssTimeExtra);
        if (a is null && b is null) return Unseen("Abyss time");
        var left = (a?.TimeMs ?? 0) + (b?.TimeMs ?? 0);
        var bonus = a?.BonusTimeMs ?? 0;
        return new CardRow(null, RowKind.Game, "Abyss time", Hours(left), bonus > 0 ? $"(+{Hours(bonus)})" : null,
            "/" + Hours(GameCounters.AbyssTimeMaxMs), left <= 0, false, false);
    }

    private static EnergyInfo EnergyOf(ChecklistBook book, ChecklistCharacter ch, ChecklistColumn col, DateTime utc)
    {
        var max = col.Max > 0 ? col.Max : GameCounters.MaxOf(col.Counter);
        if (book.Counter(ch, col.Counter) is not { } c) return new EnergyInfo(col, false, 0, 0, max, false, null, null);
        var count = GameCounters.Estimate(col.Counter, c.Count, c.SeenMs, ChecklistBook.Ms(utc));
        var refill = NextTick(utc, EnergyEvery, EnergyAt);
        DateTime? full = null;
        if (count < max)
        {
            var steps = (max - count + EnergyStep - 1) / EnergyStep;
            full = refill + EnergyEvery * (steps - 1);
        }
        return new EnergyInfo(col, true, count, c.Bonus, max, count != c.Count, refill, full);
    }

    private static CardRow RowOf(ChecklistBook book, ChecklistCharacter ch, ChecklistColumn col, long now)
    {
        switch (col.Kind)
        {
            case ColumnKind.WeeklyCheck or ColumnKind.DailyCheck:
                return new CardRow(col, RowKind.Check, col.Name, "", null, null, ch.Get(col.Id) == "1", false, false);
            case ColumnKind.WeeklyCount or ColumnKind.DailyCount:
            {
                var n = ch.Count(col.Id);
                return new CardRow(col, RowKind.Count, col.Name, n.ToString(), null, col.Max > 0 ? "/" + col.Max : null,
                    col.Max > 0 && n >= col.Max, false, false);
            }
            case ColumnKind.Game:
            {
                if (book.Counter(ch, col.Counter) is not { } c)
                    return new CardRow(col, RowKind.Game, col.Name, "not seen yet", null, null, false, true, false);
                var count = GameCounters.Estimate(col.Counter, c.Count, c.SeenMs, now);
                var max = col.Max > 0 ? col.Max : GameCounters.MaxOf(col.Counter);
                // a time budget (Abyss time): hours and minutes
                if (count == 0 && c.Bonus == 0 && (c.TimeMs > 0 || c.BonusTimeMs > 0))
                    return new CardRow(col, RowKind.Game, col.Name, Hours(c.TimeMs), c.BonusTimeMs > 0 ? $"(+{Hours(c.BonusTimeMs)})" : null,
                        null, false, false, false);
                // entries and tries: done when none is left
                return new CardRow(col, RowKind.Game, col.Name, (count != c.Count ? "≈" : "") + count,
                    c.Bonus > 0 ? "(+" + c.Bonus.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + ")" : null, max > 0 ? "/" + max : null, count == 0, false, count != c.Count);
            }
            default:
                return new CardRow(col, RowKind.Note, col.Name, ch.Get(col.Id), null, null, false, false, false);
        }
    }

    /// <summary>The next time the clock passes <paramref name="offset"/> + n × <paramref name="every"/> (UTC) after
    /// <paramref name="utc"/>.</summary>
    public static DateTime NextTick(DateTime utc, TimeSpan every, TimeSpan offset)
    {
        var step = (long)every.TotalMilliseconds;
        var off = (long)offset.TotalMilliseconds;
        var ms = ChecklistBook.Ms(utc);
        var next = (Math.Max(0, ms - off) / step + 1) * step + off;
        return DateTimeOffset.FromUnixTimeMilliseconds(next).UtcDateTime;
    }

    public static string Hours(long ms) => ms % 3_600_000 == 0 && ms > 0 ? $"{ms / 3_600_000}h"
        : ms >= 3_600_000 ? $"{ms / 3_600_000}h {ms / 60_000 % 60}m" : $"{ms / 60_000}m";

    /// <summary>A big number short: "590.16k", "5.5M", "1M", "980".</summary>
    public static string Compact(long n)
    {
        static string Cut(double v, string unit) => v.ToString("0.##", Inv) + unit;
        return n >= 1_000_000 ? Cut(n / 1_000_000.0, "M") : n >= 1_000 ? Cut(n / 1_000.0, "k") : n.ToString(Inv);
    }

    /// <summary>A time left as the Shugo app writes it: "2d 14h", "14h 53m", "53m".</summary>
    public static string Short(TimeSpan left)
    {
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        return left.TotalHours >= 24 ? $"{(int)left.TotalDays}d {left.Hours}h"
            : left.TotalMinutes >= 60 ? $"{(int)left.TotalHours}h {left.Minutes}m"
            : $"{Math.Max(1, (int)Math.Ceiling(left.TotalMinutes))}m";
    }

    /// <summary>What goes to waste for all characters, the account's tickets once.</summary>
    public static List<(WasteInfo Waste, ChecklistCharacter? Character)> AllWaste(IEnumerable<CharacterSummary> cards)
    {
        var list = new List<(WasteInfo, ChecklistCharacter?)>();
        var shared = new HashSet<string>();
        foreach (var s in cards)
            foreach (var w in s.Waste.Where(w => w.Lost))
                if (!w.Shared) list.Add((w, s.Character));
                else if (shared.Add(w.Label)) list.Add((w, null));
        return list.OrderBy(x => x.Item1.LostUtc).ToList();
    }
}

/// <summary>Odyle energy: the count (estimated since it was seen), the crafted bonus, the next refill and when it is full.</summary>
internal sealed record EnergyInfo(ChecklistColumn Column, bool Known, long Count, long Bonus, int Max, bool Estimated,
    DateTime? RefillUtc, DateTime? FullUtc)
{
    public bool Full => Known && Max > 0 && Count >= Max;
}

internal sealed record TicketInfo(ChecklistColumn Column, string Label, long Count, long Bonus, int Max, bool Estimated, bool Shared,
    bool Unknown)
{
    public bool Full => !Unknown && Max > 0 && Count >= Max;
}

/// <summary>Something that loses what the game adds at <see cref="LostUtc"/> (<see cref="Lost"/>), or is full with it.</summary>
internal sealed record WasteInfo(string Label, string Value, bool Shared, DateTime LostUtc, string What, bool Lost = true);

internal enum RowKind { Check, Count, Game, Note }

/// <summary>A line of the today / this week list: the value as the Shugo app shows it, "3" "(+10)" "/3".</summary>
internal sealed record CardRow(ChecklistColumn? Column, RowKind Kind, string Label, string Value, string? Plus, string? Of, bool Done,
    bool Unknown, bool Estimated);
