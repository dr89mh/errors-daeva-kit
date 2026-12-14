using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using DpsMeter.Meter;

namespace DpsMeter.App;

/// <summary>
/// NotMeter's DPS boards on this PC (%APPDATA%\DpsMeter\notmeter): the index, fetched at most twice a day, and the boards
/// a kill needed, fetched when it needs them and kept until the index has newer ones. <see cref="Board"/> never waits:
/// it answers from what is here and fetches the rest in the background (<see cref="Changed"/> once it is here).
/// </summary>
internal sealed class NotMeterData : IDpsBenchmarks
{
    public static NotMeterData Shared { get; } = new();

    private static readonly TimeSpan IndexAge = TimeSpan.FromHours(12);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(10);
    private static readonly JsonSerializerOptions Json = new();

    private readonly object _gate = new();
    private readonly HttpClient _http;
    private List<BoardRef>? _index;
    private Dictionary<(uint Boss, int Class), List<BoardRef>> _byBoss = new();
    private DateTime _indexAt;
    private bool _indexRead;
    private Task? _indexTask;
    private DateTime _indexFailed = DateTime.MinValue;
    private readonly Dictionary<string, DpsBoard> _boards = new();
    private readonly Dictionary<string, Task> _loading = new();
    private readonly Dictionary<string, DateTime> _failed = new();

    private NotMeterData()
    {
        _http = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(60),
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"ErrorsDaevaKit/{Program.Version}");
    }

    /// <summary>The meter's option "compare with all players worldwide"; off: no boards and no downloads.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>A board or a newer index arrived (on a pool thread).</summary>
    public event Action? Changed;

    private static string Dir => Path.Combine(AppPaths.Root, "notmeter");
    private static string IndexFile => Path.Combine(Dir, "index.json");
    private static string BoardFile(BoardRef r) => Path.Combine(Dir, "boards", Safe(r.Sha.Length > 0 ? r.Sha : r.Path) + ".json.gz");

    public DpsBoard? Board(uint boss, int cls, long power)
    {
        if (!Enabled || boss == 0 || cls == 0 || power <= 0 || Index() is null) return null;
        List<BoardRef>? candidates;
        lock (_gate) _byBoss.TryGetValue((boss, cls), out candidates);
        if (candidates is null || NotMeterFiles.Find(candidates, boss, cls, power) is not { } r) return null;
        var key = Key(r);
        lock (_gate)
            if (_boards.TryGetValue(key, out var known)) return known;
        if (ReadBoard(r) is { } board)
        {
            lock (_gate) _boards[key] = board;
            return board;
        }
        Fetch(r);
        return null;
    }

    /// <summary>For the command line: the index and the boards of these kills, waiting for them (at most <paramref name="timeout"/>).</summary>
    public void Prepare(IEnumerable<(uint Boss, int Class, long Power)> wanted, TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        Index();
        Task? indexTask;
        lock (_gate) indexTask = _indexTask;
        indexTask?.Wait(Remaining(until));
        foreach (var (boss, cls, power) in wanted.Distinct())
            if (Board(boss, cls, power) is null)
            {
                Task? t = null;
                if (Index() is { } index && NotMeterFiles.Find(index, boss, cls, power) is { } r)
                    lock (_gate) _loading.TryGetValue(Key(r), out t);
                t?.Wait(Remaining(until));
            }
    }

    private static TimeSpan Remaining(DateTime until) => until - DateTime.UtcNow is var left && left > TimeSpan.Zero ? left : TimeSpan.Zero;

    /// <summary>The index as it is here (read from disk once); a stale or missing one is fetched in the background.</summary>
    private List<BoardRef>? Index()
    {
        lock (_gate)
        {
            if (!_indexRead)
            {
                _indexRead = true;
                ReadIndex();
            }
            var stale = _index is null || DateTime.UtcNow - _indexAt > IndexAge;
            if (stale && _indexTask is null && DateTime.UtcNow - _indexFailed > RetryAfter) _indexTask = Task.Run(FetchIndexAsync);
            return _index;
        }
    }

    private void ReadIndex()
    {
        try
        {
            if (!File.Exists(IndexFile)) return;
            var cached = JsonSerializer.Deserialize<CachedIndex>(File.ReadAllText(IndexFile), Json);
            if (cached?.Boards is { Count: > 0 } boards)
            {
                SetIndex(boards);
                _indexAt = cached.Fetched;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
    }

    private async Task FetchIndexAsync()
    {
        try
        {
            var latest = await _http.GetStringAsync(NotMeterFiles.Latest).ConfigureAwait(false);
            var path = NotMeterFiles.IndexPath(latest) ?? throw new InvalidDataException("NotMeter: no index in " + NotMeterFiles.Latest);
            var json = await _http.GetStringAsync(NotMeterFiles.Root + path.TrimStart('/')).ConfigureAwait(false);
            var boards = NotMeterFiles.ParseIndex(json);
            if (boards.Count == 0) throw new InvalidDataException("NotMeter: the index has no boards the kit can read");
            var now = DateTime.UtcNow;
            Directory.CreateDirectory(Dir);
            await File.WriteAllTextAsync(IndexFile, JsonSerializer.Serialize(new CachedIndex(now, boards), Json)).ConfigureAwait(false);
            lock (_gate)
            {
                SetIndex(boards);
                _indexAt = now;
            }
            Tidy(boards);
            Changed?.Invoke();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or InvalidDataException
                                       or UnauthorizedAccessException)
        {
            lock (_gate) _indexFailed = DateTime.UtcNow;
            if (ex is InvalidDataException) ErrorLog.Write("notmeter", ex);
        }
        finally
        {
            lock (_gate) _indexTask = null;
        }
    }

    /// <summary>A new index, and its boards by boss and class for the quick look-up (under the lock).</summary>
    private void SetIndex(List<BoardRef> boards)
    {
        _index = boards;
        _byBoss = boards.GroupBy(b => (b.Boss, b.Class)).ToDictionary(g => g.Key, g => g.ToList());
    }

    /// <summary>Board files the index no longer has go.</summary>
    private static void Tidy(List<BoardRef> boards)
    {
        try
        {
            var dir = Path.Combine(Dir, "boards");
            if (!Directory.Exists(dir)) return;
            var keep = boards.Select(b => Path.GetFileName(BoardFile(b))).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.GetFiles(dir, "*.json.gz"))
                if (!keep.Contains(Path.GetFileName(f)))
                    File.Delete(f);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static DpsBoard? ReadBoard(BoardRef r)
    {
        try
        {
            var file = BoardFile(r);
            return File.Exists(file) ? NotMeterFiles.ParseBoard(Gunzip(File.ReadAllBytes(file)), r) : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void Fetch(BoardRef r)
    {
        var key = Key(r);
        lock (_gate)
        {
            if (_loading.ContainsKey(key) || _failed.TryGetValue(key, out var at) && DateTime.UtcNow - at < RetryAfter) return;
            _loading[key] = Task.Run(async () =>
            {
                try
                {
                    var bytes = await _http.GetByteArrayAsync(NotMeterFiles.Root + r.Path.TrimStart('/')).ConfigureAwait(false);
                    var board = NotMeterFiles.ParseBoard(Gunzip(bytes), r) ?? throw new InvalidDataException("NotMeter: board " + r.Path);
                    Directory.CreateDirectory(Path.GetDirectoryName(BoardFile(r))!);
                    await File.WriteAllBytesAsync(BoardFile(r), bytes).ConfigureAwait(false);
                    lock (_gate) _boards[key] = board;
                    Changed?.Invoke();
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or InvalidDataException
                                               or UnauthorizedAccessException)
                {
                    lock (_gate) _failed[key] = DateTime.UtcNow;
                }
                finally
                {
                    lock (_gate) _loading.Remove(key);
                }
            });
        }
    }

    /// <summary>The board files are gzip; a plain one is taken as it is.</summary>
    private static string Gunzip(byte[] bytes)
    {
        if (bytes.Length < 2 || bytes[0] != 0x1f || bytes[1] != 0x8b) return Encoding.UTF8.GetString(bytes);
        using var gz = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
        using var text = new StreamReader(gz, Encoding.UTF8);
        return text.ReadToEnd();
    }

    private static string Key(BoardRef r) => r.Path + "|" + r.Sha;

    private static string Safe(string s) => string.Concat(s.Select(c => char.IsLetterOrDigit(c) ? c : '_'));

    private sealed record CachedIndex(DateTime Fetched, List<BoardRef> Boards);
}
