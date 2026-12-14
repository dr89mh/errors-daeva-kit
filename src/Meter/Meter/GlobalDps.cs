using System.Globalization;
using System.Text.Json;

namespace DpsMeter.Meter;

/// <summary>
/// Where a player's DPS stands among all players worldwide of the same class and combat power on the same boss: the
/// best kill of every character as NotMeter collects them (one board per boss, class and CP band of 25k).
/// </summary>
public sealed class DpsBoard
{
    private readonly double[] _dps;   // ascending
    private readonly int[] _upTo;     // players with a DPS of at most _dps[i]

    public DpsBoard(uint boss, int cls, long cpFrom, long cpTo, bool weekly, IEnumerable<(double Dps, int N)> distribution)
    {
        (Boss, Class, CpFrom, CpTo, Weekly) = (boss, cls, cpFrom, cpTo, weekly);
        var rows = distribution.Where(d => d.N > 0 && double.IsFinite(d.Dps) && d.Dps >= 0).OrderBy(d => d.Dps).ToList();
        _dps = new double[rows.Count];
        _upTo = new int[rows.Count];
        var sum = 0;
        for (var i = 0; i < rows.Count; i++)
        {
            sum += rows[i].N;
            _dps[i] = rows[i].Dps;
            _upTo[i] = sum;
        }
        Players = sum;
    }

    public uint Boss { get; }
    public int Class { get; }
    public long CpFrom { get; }
    public long CpTo { get; }
    /// <summary>Only the kills of this week (else: of the whole season so far).</summary>
    public bool Weekly { get; }
    public int Players { get; }

    /// <summary>Share of the players whose best kill had a lower DPS (0..1).</summary>
    public double BetterThan(double dps)
    {
        if (Players == 0) return double.NaN;
        // the last entry below dps
        int lo = 0, hi = _dps.Length - 1, below = -1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (_dps[mid] < dps)
            {
                below = mid;
                lo = mid + 1;
            }
            else hi = mid - 1;
        }
        return below < 0 ? 0 : _upTo[below] / (double)Players;
    }

    /// <summary>The DPS below which this share of the players stays (0.5: the median).</summary>
    public double Quantile(double share)
    {
        if (Players == 0) return double.NaN;
        var need = Math.Clamp((int)Math.Ceiling(share * Players), 1, Players);
        var i = Array.FindIndex(_upTo, n => n >= need);
        return _dps[Math.Max(0, i)];
    }

    public DpsRank Rank(double dps) =>
        new(dps, BetterThan(dps), Quantile(0.5), Quantile(0.75), Quantile(0.9), Players, CpFrom, CpTo, Class, Boss, Weekly);
}

/// <summary>A DPS placed on a <see cref="DpsBoard"/>: better than this share of the players worldwide, with the board's
/// median, the start of the best quarter and of the best tenth.</summary>
public sealed record DpsRank(double Dps, double BetterThan, double Median, double Top25, double Top10, int Players, long CpFrom,
    long CpTo, int Class, uint Boss, bool Weekly)
{
    /// <summary>0..100 like a parse: better than so many percent (100: better than everyone).</summary>
    public int Percent => (int)Math.Floor(Math.Clamp(BetterThan, 0, 1) * 100);

    /// <summary>"225–250k CP".</summary>
    public string CpBand => $"{CpFrom / 1000}–{CpTo / 1000}k CP";

    /// <summary>"better than 61 % of the Assassins with 225–250k CP (424 players, median 59.3k/s)".</summary>
    public string Text => L.T($"better than {Percent} % of the {ClassInfo.Name(Class)}s with {CpBand} " +
                              $"({Players} players, median {Fmt.Compact(Median)}/s)",
        $"besser als {Percent} % der Spieler der Klasse {ClassInfo.Name(Class)} mit {CpBand} ({Players} Spieler, Median {Fmt.Compact(Median)}/s)");
}

/// <summary>DPS boards of all players worldwide (null while not known: not loaded yet, boss not covered, too few players).</summary>
public interface IDpsBenchmarks
{
    DpsBoard? Board(uint boss, int cls, long power);
}

/// <summary>A board in NotMeter's index: which boss, class and CP band, how many players, and where its file is.</summary>
public sealed record BoardRef(bool Weekly, uint Boss, int Class, long CpFrom, long CpTo, int Players, string Path, string Sha);

/// <summary>
/// NotMeter's public ranking files (GitHub repository Not4You-Dev/NotMeter-Global-Ranking-Cache, all regions outside
/// Korea and Taiwan): a pointer to the current index, the index of the boards, and a board per boss, class and CP band
/// with the best kill DPS of every character (<c>distribution</c>: [dps, count] pairs). Shared with the permission of
/// NotMeter's author.
/// </summary>
public static class NotMeterFiles
{
    public const string Root = "https://raw.githubusercontent.com/Not4You-Dev/NotMeter-Global-Ranking-Cache/main/";
    public const string Latest = Root + "data/client/notmeter-ranking-latest.json";

    /// <summary>Boards with fewer players say little.</summary>
    public const int MinPlayers = 20;

    /// <summary>NotMeter names the classes in Korean.</summary>
    public static int ClassOf(string job) => job switch
    {
        "검성" => 11,   // Gladiator
        "수호성" => 12, // Templar
        "살성" => 13,   // Assassin
        "궁성" => 14,   // Ranger
        "마도성" => 15, // Sorcerer
        "정령성" => 16, // Spiritmaster
        "치유성" => 17, // Cleric
        "호법성" => 18, // Chanter
        _ => 0,
    };

    /// <summary>Path of the newest index in the pointer file (the entry with an index path and the latest time).</summary>
    public static string? IndexPath(string latestJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(latestJson);
            string? best = null;
            long bestAt = long.MinValue;
            void Look(JsonElement e)
            {
                if (e.ValueKind != JsonValueKind.Object) return;
                if (e.TryGetProperty("indexPath", out var p) && p.ValueKind == JsonValueKind.String)
                {
                    var at = e.TryGetProperty("generatedAt", out var g) && g.TryGetInt64(out var t) ? t : 0;
                    if (at >= bestAt)
                    {
                        bestAt = at;
                        best = p.GetString();
                    }
                }
                foreach (var child in e.EnumerateObject()) Look(child.Value);
            }
            Look(doc.RootElement);
            return best;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The boards of the index for one boss each (not the views over all bosses or all CP).</summary>
    public static List<BoardRef> ParseIndex(string json)
    {
        var list = new List<BoardRef>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return list;
            var step = root.TryGetProperty("cpStep", out var s) && s.TryGetInt64(out var st) && st > 0 ? st : 25_000;
            foreach (var name in new[] { "boards", "eventBoards" })
            {
                if (!root.TryGetProperty(name, out var boards) || boards.ValueKind != JsonValueKind.Array) continue;
                foreach (var b in boards.EnumerateArray())
                {
                    if (b.ValueKind != JsonValueKind.Object) continue;
                    var key = Str(b, "bossKey");
                    var colon = key.LastIndexOf(':');
                    if (colon < 0 || !uint.TryParse(key[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var boss)) continue;
                    var cls = ClassOf(Str(b, "job"));
                    var period = Str(b, "period");
                    var from = Long(b, "cpMinimum");
                    var path = Str(b, "path");
                    if (cls == 0 || from <= 0 || path.Length == 0 || period is not ("all" or "weekly")) continue;
                    list.Add(new BoardRef(period == "weekly", boss, cls, from, from + step, (int)Long(b, "participants"), path,
                        Str(b, "decodedSha256") is { Length: > 0 } sha ? sha : Str(b, "sha256")));
                }
            }
        }
        catch (JsonException)
        {
            list.Clear();
        }
        return list;
    }

    /// <summary>The board for a boss, class and combat power (null: none, or too few players).</summary>
    public static BoardRef? Find(IReadOnlyList<BoardRef> index, uint boss, int cls, long power, bool weekly = false) =>
        power <= 0 ? null : index.FirstOrDefault(b => b.Boss == boss && b.Class == cls && b.Weekly == weekly &&
                                                       b.CpFrom <= power && power < b.CpTo && b.Players >= MinPlayers);

    /// <summary>A board file (after gunzip): its DPS distribution.</summary>
    public static DpsBoard? ParseBoard(string json, BoardRef r)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("distribution", out var dist) || dist.ValueKind != JsonValueKind.Array) return null;
            var rows = new List<(double, int)>();
            foreach (var d in dist.EnumerateArray())
                if (d.ValueKind == JsonValueKind.Array && d.GetArrayLength() >= 2 && d[0].TryGetDouble(out var dps) && d[1].TryGetInt32(out var n))
                    rows.Add((dps, n));
            var to = doc.RootElement.TryGetProperty("cpMaximumExclusive", out var m) && m.TryGetInt64(out var max) ? max : r.CpTo;
            var board = new DpsBoard(r.Boss, r.Class, r.CpFrom, to, r.Weekly, rows);
            return board.Players > 0 ? board : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static long Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;
}
