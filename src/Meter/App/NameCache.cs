using System.Text.Json;
using DpsMeter.Meter;

namespace DpsMeter.App;

/// <summary>
/// Player names and combat power across restarts of the meter: the game sends them only when a player comes into view, so
/// a meter started in the middle of a raid would show "Sorcerer #1234" without CP until then. The ids stay the same while a character is logged in;
/// entries older than <see cref="MaxAge"/> are dropped. Only live (a replay has other ids). File: %APPDATA%\DpsMeter\namen.json.
/// </summary>
public sealed class NameCache
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(6);

    /// <summary>A player as last seen; <paramref name="Power"/>: combat power, <paramref name="Server"/>: the server, 0 unknown (files of
    /// older versions have neither).</summary>
    public sealed record Entry(uint Entity, string Name, int Class, long SeenMs, long Power = 0, ushort Server = 0);

    private readonly Dictionary<uint, Entry> _entries = new();
    private readonly string _path;

    public NameCache(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path))
                foreach (var e in JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(path)) ?? [])
                    if (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - e.SeenMs < MaxAge.TotalMilliseconds)
                        _entries[e.Entity] = e;
        }
        catch (Exception ex) when (ex is JsonException or IOException) { }
    }

    public int Count => _entries.Count;

    public void Preload(MeterEngine engine) => engine.PreloadNames(_entries.Values.Select(e => (e.Entity, e.Name, e.Class, e.Power, e.Server)));

    /// <summary>Takes over the names of this run and writes the file.</summary>
    public void Save(MeterEngine engine)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        foreach (var (entity, name, cls, power, server) in engine.NamedPlayers())
        {
            var old = _entries.GetValueOrDefault(entity) is { } e && e.Name == name ? e : null;
            _entries[entity] = new Entry(entity, name, cls, now, power > 0 ? power : old?.Power ?? 0, server > 0 ? server : old?.Server ?? 0);
        }
        foreach (var old in _entries.Values.Where(e => now - e.SeenMs >= MaxAge.TotalMilliseconds).ToList()) _entries.Remove(old.Entity);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(_entries.Values.ToList()));
        }
        catch (IOException) { }
    }
}
