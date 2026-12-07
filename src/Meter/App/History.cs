using System.Text.Json;
using DpsMeter.Meter;

namespace DpsMeter.App;

/// <summary>
/// Every boss fight and every dungeon run, one JSON line each (%APPDATA%\DpsMeter\history\fights.jsonl and runs.jsonl),
/// for the history tab and the personal bests: the fastest kill of every boss, the fastest complete run of every
/// dungeon, the user's best damage per second on every boss. Only live fights are written (a replay is no new fight).
/// </summary>
public sealed class History
{
    private readonly object _gate = new();
    private readonly List<FightSummary> _fights = new();
    private readonly List<RunSummary> _runs = new();
    private readonly string? _dir;

    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true };

    /// <summary>A new personal best: what, the new time, the old one (null: the first kill).</summary>
    public event Action<string, long, long?>? NewBest;

    /// <param name="dir">null: keep everything in memory only (replays).</param>
    public History(string? dir)
    {
        _dir = dir;
        if (dir is null) return;
        Read(Path.Combine(dir, "fights.jsonl"), _fights);
        Read(Path.Combine(dir, "runs.jsonl"), _runs);
    }

    private static void Read<T>(string path, List<T> into)
    {
        try
        {
            if (!File.Exists(path)) return;
            foreach (var line in File.ReadLines(path))
            {
                if (line.Length == 0) continue;
                try
                {
                    if (JsonSerializer.Deserialize<T>(line, Json) is { } item) into.Add(item);
                }
                catch (JsonException) { } // a broken line (power cut while writing) costs only itself
            }
        }
        catch (IOException) { }
    }

    public IReadOnlyList<FightSummary> Fights
    {
        get { lock (_gate) return _fights.ToList(); }
    }

    public IReadOnlyList<RunSummary> Runs
    {
        get { lock (_gate) return _runs.ToList(); }
    }

    /// <summary>Fastest kill of a boss (null: never killed).</summary>
    public FightSummary? BestKill(uint bossCode)
    {
        lock (_gate) return _fights.Where(f => f.Kill && f.BossCode == bossCode).MinBy(f => f.DurationMs);
    }

    /// <summary>Fastest complete run of a dungeon.</summary>
    public RunSummary? BestRun(uint zone)
    {
        lock (_gate) return _runs.Where(r => r.Complete && r.Zone == zone).MinBy(r => r.DurationMs);
    }

    /// <summary>The user's best damage per second in a kill of this boss.</summary>
    public double BestSelfDps(uint bossCode)
    {
        lock (_gate)
            return _fights.Where(f => f.Kill && f.BossCode == bossCode)
                .SelectMany(f => f.Players.Where(p => p.Self).Select(p => p.Damage / Math.Max(1.0, f.DurationMs / 1000.0)))
                .DefaultIfEmpty(0).Max();
    }

    /// <summary>Called by the engine on the capture thread: written off that thread.</summary>
    public void Add(FightSummary f)
    {
        FightSummary? before;
        lock (_gate)
        {
            before = f.Kill ? _fights.Where(x => x.Kill && x.BossCode == f.BossCode).MinBy(x => x.DurationMs) : null;
            _fights.Add(f);
        }
        Append("fights.jsonl", f);
        if (f.Kill && (before is null || f.DurationMs < before.DurationMs))
            NewBest?.Invoke(f.Boss, f.DurationMs, before?.DurationMs);
    }

    public void Add(RunSummary r)
    {
        RunSummary? before;
        lock (_gate)
        {
            before = r.Complete ? _runs.Where(x => x.Complete && x.Zone == r.Zone).MinBy(x => x.DurationMs) : null;
            _runs.Add(r);
        }
        Append("runs.jsonl", r);
        if (r.Complete && (before is null || r.DurationMs < before.DurationMs))
            NewBest?.Invoke(r.ZoneName, r.DurationMs, before?.DurationMs);
    }

    private void Append<T>(string file, T item)
    {
        if (_dir is null) return;
        var line = JsonSerializer.Serialize(item, Json) + Environment.NewLine;
        Task.Run(() =>
        {
            lock (_gate)
                try
                {
                    Directory.CreateDirectory(_dir);
                    File.AppendAllText(Path.Combine(_dir, file), line);
                }
                catch (IOException ex)
                {
                    ErrorLog.Write("history", ex);
                }
        });
    }
}
