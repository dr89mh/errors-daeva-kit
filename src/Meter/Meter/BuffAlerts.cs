using System.Text.Json;
using CubeRadar.Core.Protocol;
using DpsMeter.Protocol;

namespace DpsMeter.Meter;

/// <summary>One own buff at one moment, as the buff alerts show it.</summary>
/// <param name="Stacks">Instances up now (the game sends every stack as an instance of its own).</param>
/// <param name="RemainMs">Time until the next stack runs out (0 when none is up).</param>
/// <param name="DurationMs">Full time of that stack since its last refresh, for the bar.</param>
public readonly record struct BuffState(int Stacks, long RemainMs, long DurationMs);

/// <summary>
/// The stacks of one buff on the user: every instance with its first start, last refresh and end. How the game sends
/// them (worked out on Bloodlust, 16.12.26, and checked on the own buffs of every class in the raids of 17.12.26): a
/// refresh repeats the instance with the time counted from its <i>first</i> start, and the end in server time (see
/// <see cref="Land"/>). A landing repeats every stack still up at the same moment (a burst): Bloodlust, Judgment, Arrow
/// Scattershot and Insignia never left one out (17.12.: 0 of 6,544 bursts). A stack a burst leaves out is gone without an
/// end frame: Insignia Explosion takes all Insignia, a single-stack buff cast again comes back as a new instance (Gale
/// Arrow, Punishment). Not thread-safe: the owner locks.
/// </summary>
public sealed class BuffStacks
{
    /// <summary>One stack: its first start, its last refresh and its end (capture clock).</summary>
    public readonly record struct Span(long First, long Refresh, long End);

    /// <summary>A burst ends when nothing more of it can come: frames of one moment arrive together.</summary>
    private const long BurstMs = 200;

    private readonly Dictionary<uint, Span> _stacks = new();
    private long _warnedEnd;
    /// <summary>The burst going on: its moment, the stacks up before it, the stacks it repeated.</summary>
    private long _burstAt = long.MinValue;
    private readonly HashSet<uint> _burstBefore = new();
    private readonly HashSet<uint> _burstTouched = new();

    /// <summary>Stacks up as far as the burst going on knows: the ones it repeated (the others are about to go).</summary>
    public int Count => _burstAt != long.MinValue ? _burstTouched.Count + _stacks.Keys.Count(k => !_burstBefore.Contains(k) && !_burstTouched.Contains(k)) : _stacks.Count;

    /// <summary>The burst is over: the stacks it left out are gone.</summary>
    private void EndBurst()
    {
        foreach (var k in _burstBefore)
            if (!_burstTouched.Contains(k)) _stacks.Remove(k);
        _burstBefore.Clear();
        _burstTouched.Clear();
        _burstAt = long.MinValue;
    }

    /// <summary>Ends the burst once it is over (<see cref="BurstMs"/> after its moment).</summary>
    private void Settle(long now)
    {
        if (_burstAt != long.MinValue && now - _burstAt > BurstMs) EndBurst();
    }

    /// <summary>A stack landed or was refreshed. Its end comes with it in server time; with the heartbeat's clock that is
    /// exact. The game's duration counts from the stack's first start (a refresh after 5.85 s of a 7 s stack says
    /// 12,851 ms): without the heartbeat the end is the first start plus it, which is wrong for a stack that started
    /// before the kit (16.12.: 8 s too long after a start of the kit in the game).</summary>
    public Span Land(BuffEvent b, ServerClock clock)
    {
        if (b.TimeMs != _burstAt)
        {
            EndBurst();
            Prune(b.TimeMs);
            _burstAt = b.TimeMs;
            _burstBefore.UnionWith(_stacks.Keys);
        }
        _burstTouched.Add(b.Stack);
        if (clock.ToCapture(b.Expiry) is { } at && at > b.TimeMs - 1_000 && at - b.TimeMs <= b.DurationMs + 1_000)
            return _stacks[b.Stack] = new Span(b.TimeMs, b.TimeMs, Math.Max(at, b.TimeMs + 1));
        var first = _stacks.TryGetValue(b.Stack, out var was) && was.End > b.TimeMs ? was.First : b.TimeMs;
        var end = first + b.DurationMs;
        if (end <= b.TimeMs) (first, end) = (b.TimeMs, b.TimeMs + b.DurationMs); // not the stack we knew
        return _stacks[b.Stack] = new Span(first, b.TimeMs, end);
    }

    public void Clear()
    {
        _stacks.Clear();
        _burstBefore.Clear();
        _burstTouched.Clear();
        _burstAt = long.MinValue;
    }

    public void Prune(long now)
    {
        Settle(now);
        foreach (var key in _stacks.Where(kv => kv.Value.End <= now).Select(kv => kv.Key).ToList()) _stacks.Remove(key);
    }

    /// <summary>The stacks up now (at most <paramref name="maxStacks"/> when that is above 0) and the next to run out.</summary>
    public BuffState View(long now, int maxStacks = 0)
    {
        Prune(now);
        if (_stacks.Count == 0) return default;
        var next = _stacks.Values.MinBy(v => v.End);
        var stacks = maxStacks > 0 ? Math.Min(_stacks.Count, maxStacks) : _stacks.Count;
        return new BuffState(stacks, next.End - now, next.End - next.Refresh);
    }

    /// <summary>True once per run-out when a stack has <paramref name="leadMs"/> or less left (the warning sound). A
    /// stack that lasts hardly longer than the lead gives none (it would sound right after the press).</summary>
    public bool TakeWarning(long now, long leadMs)
    {
        Prune(now);
        var due = _stacks.Values.Where(v => v.End - now <= leadMs && v.End - v.Refresh >= leadMs + 500)
            .Select(v => v.End).DefaultIfEmpty(0).Max();
        // stacks of one press end within a few ms of each other (16.12.: 851.591 and 851.592): one sound for them
        if (due == 0 || due <= _warnedEnd + 500) return false;
        _warnedEnd = due;
        return true;
    }
}

/// <summary>An own buff the kit has seen on a character of one class: how often, how many stacks at once, how long one
/// lasts. Kept between kit starts (<c>buffs-seen.json</c>), so the list to pick from is there before a fight.</summary>
public sealed class SeenBuff
{
    public int Class { get; set; }
    public uint Buff { get; set; }
    public int Count { get; set; }
    public int MaxStacks { get; set; }
    /// <summary>The time a stack lasts after a refresh, rounded to 100 ms (the last one seen).</summary>
    public long DurationMs { get; set; }
    /// <summary>When it was seen last (Unix ms; the capture clock).</summary>
    public long LastMs { get; set; }

    public SeenBuff Copy() => (SeenBuff)MemberwiseClone();
}

/// <summary>
/// All own buffs of the character logged in (on the user, from the user), each with its stacks, for the buff alerts: the
/// box shows the ones the user picked, with the time left, and sounds before they run out. Also learns which buffs the
/// class has (<see cref="Seen"/>). Only reads what the game sends about the own character; it never presses anything.
/// Thread-safe: fed on the capture thread, read on the UI thread.
/// </summary>
public sealed class BuffTracker
{
    /// <summary>Class skills' effects have nine digits (Bloodlust 130000021); potions, scrolls and food have eight.</summary>
    private const uint FirstClassEffect = 100_000_000;
    /// <summary>Effects that last longer are not worth a warning (and their refreshes are rare).</summary>
    private const long LongestMs = 600_000;

    private readonly object _gate = new();
    private readonly ServerClock _clock = new();
    private readonly Dictionary<uint, BuffStacks> _buffs = new();
    private readonly Dictionary<(int Class, uint Buff), SeenBuff> _seen = new();
    private uint _self;
    private int _class;
    private int _castClass;
    private long _lastCast;
    private bool _seenChanged;

    /// <summary>The frames the tracker needs, decoded with <see cref="CombatDecoder"/> (and the heartbeat:
    /// <see cref="OnServerTime"/>).</summary>
    public static bool Wants(Frame kind) => AmbushTracker.Wants(kind);

    /// <summary>The user's own buff of a class skill: on the user, from the user, at least a second. No upper limit on the
    /// duration: it counts from a stack's first start, so a stack kept up for a minute says more than 60 s.</summary>
    public static bool Mine(BuffEvent b, uint self) =>
        self != 0 && b.Target == self && (b.Caster == self || b.Caster == 0) && b.DurationMs >= 1_000 && b.Buff >= FirstClassEffect;

    /// <summary>The class of the character logged in (from its record, else from its skills), 0 while not known.</summary>
    public int Class
    {
        get
        {
            lock (_gate) return _class != 0 ? _class : _castClass;
        }
    }

    /// <summary>The last own cast of any skill (for "only in fights"), 0 when none.</summary>
    public long LastCastMs
    {
        get
        {
            lock (_gate) return _lastCast;
        }
    }

    public void OnServerTime(long serverMs, long packetMs)
    {
        lock (_gate) _clock.OnHeartbeat(serverMs, packetMs);
    }

    public void OnEvent(GameEvent e)
    {
        lock (_gate)
            switch (e)
            {
                case SelfEvent s:
                    if (s.Entity != _self)
                    {
                        // a new character or instance: the old buffs are gone
                        _buffs.Clear();
                        _castClass = 0;
                    }
                    _self = s.Entity;
                    break;
                case PlayerEvent p when p.Entity == _self && _self != 0:
                    if (ClassInfo.FromRecord(p.PcId, p.Faction) is > 0 and var k) _class = k;
                    break;
                case CastEvent c when c.Actor == _self && _self != 0:
                    _lastCast = c.TimeMs;
                    if (Skills.ClassOf(c.Skill) is > 10 and var ck) _castClass = ck;
                    // a skill that uses up an effect without an end frame (Insignia Explosion takes all Insignia)
                    if (ClassEffects.UsedUpBy(c.Skill, c.Auto) is { } used && _buffs.TryGetValue(used, out var gone)) gone.Clear();
                    break;
                case BuffEvent b when Mine(b, _self):
                {
                    if (!_buffs.TryGetValue(b.Buff, out var stacks)) _buffs[b.Buff] = stacks = new BuffStacks();
                    stacks.Prune(b.TimeMs);
                    var span = stacks.Land(b, _clock);
                    Learn(b, span.End - span.Refresh, stacks.Count);
                    break;
                }
                case BuffEndEvent x when x.Target == _self && _self != 0:
                    if (_buffs.TryGetValue(x.Buff, out var ended)) ended.Clear();
                    break;
            }
    }

    private void Learn(BuffEvent b, long lasts, int stacks)
    {
        var cls = _class != 0 ? _class : _castClass;
        if (cls == 0 || lasts > LongestMs) return;
        if (!_seen.TryGetValue((cls, b.Buff), out var s)) _seen[(cls, b.Buff)] = s = new SeenBuff { Class = cls, Buff = b.Buff };
        s.Count++;
        s.MaxStacks = Math.Max(s.MaxStacks, stacks);
        s.DurationMs = (lasts + 50) / 100 * 100;
        s.LastMs = b.TimeMs;
        _seenChanged = true;
    }

    /// <summary>One buff now; <paramref name="maxStacks"/> above 0 caps the stacks shown.</summary>
    public BuffState View(uint buff, long now, int maxStacks = 0)
    {
        lock (_gate) return _buffs.TryGetValue(buff, out var s) ? s.View(now, maxStacks) : default;
    }

    /// <summary>True once per run-out of the buff, <paramref name="leadMs"/> before.</summary>
    public bool TakeWarning(uint buff, long now, long leadMs)
    {
        lock (_gate) return _buffs.TryGetValue(buff, out var s) && s.TakeWarning(now, leadMs);
    }

    /// <summary>Has the buff been seen on this class (the box shows "not seen yet" until then).</summary>
    public bool HasSeen(int cls, uint buff)
    {
        lock (_gate) return _seen.ContainsKey((cls, buff));
    }

    /// <summary>A copy of every buff seen, of every class.</summary>
    public IReadOnlyList<SeenBuff> Seen()
    {
        lock (_gate) return _seen.Values.Select(s => s.Copy()).ToList();
    }

    /// <summary>Buffs seen before this kit start (from the file); what the kit sees now counts on top.</summary>
    public void Remember(IEnumerable<SeenBuff> old)
    {
        lock (_gate)
            foreach (var o in old)
                if (o.Class > 0 && o.Buff >= FirstClassEffect && !_seen.ContainsKey((o.Class, o.Buff)))
                    _seen[(o.Class, o.Buff)] = o.Copy();
    }

    /// <summary>True once after something new was seen (time to save the file).</summary>
    public bool TakeSeenChanged()
    {
        lock (_gate)
        {
            var was = _seenChanged;
            _seenChanged = false;
            return was;
        }
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public void LoadSeen(string path)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<List<SeenBuff>>(File.ReadAllText(path), Json) is { } list) Remember(list);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // a broken file: the list fills again while playing
        }
    }

    public void SaveSeen(string path)
    {
        var list = Seen().OrderBy(s => s.Class).ThenBy(s => s.Buff).ToList();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(list, Json));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // try again next time
        }
    }
}

/// <summary>A buff the user picked for the box (saved per class in the kit's settings).</summary>
public sealed class WatchedBuff
{
    public uint Buff { get; set; }
    /// <summary>The name in the box (the kit's or the game data's, when it was picked).</summary>
    public string Name { get; set; } = "";
    /// <summary>A short sound before it runs out.</summary>
    public bool Sound { get; set; } = true;
    /// <summary>How long before it runs out the sound comes.</summary>
    public int LeadMs { get; set; } = 1_500;
    /// <summary>The most stacks it can have (the diamonds in the box); 0 or 1: no diamonds.</summary>
    public int MaxStacks { get; set; }

    public WatchedBuff Copy() => (WatchedBuff)MemberwiseClone();
}

/// <summary>A buff worth watching for a class, found in the recordings of season 2 (raids of 17.12.26, the Assassin's
/// dummy of 16.12.26) and in a Gladiator's list of seen buffs (Furor, 20.12.26; the game data calls it Ruinous Blow).</summary>
public sealed record BuffPreset(int Class, uint Buff, string Name, int MaxStacks, long DurationMs, int LeadMs, string Note);

/// <summary>The suggestions per class and the names of the effects whose game-data name is wrong. Classes without a
/// suggestion (no season 2 recording yet): the user picks from the buffs the kit has seen.</summary>
public static class BuffPresets
{
    public static readonly IReadOnlyList<BuffPreset> All =
    [
        new(13, AmbushTracker.IntentBuff, "Bloodlust", 3, 7_000, 1_500, "a stack from Ambush or Savage Fang; Ambush refreshes all"),
        new(11, 111000071, "Furor", 2, 10_000, 1_500, "up to two stacks from Ruinous Blow"),
        new(12, 122400301, "Judgment", 4, 3_000, 1_000, "four stacks, refreshed together by your hits"),
        new(14, 143300271, "Arrow Scattershot", 10, 5_000, 1_500, "up to ten stacks, refreshed together by your arrows"),
        new(18, 182900071, "Spinning Strike", 3, 30_000, 3_000, "each stack runs out on its own"),
        new(17, 178000111, "Radiant Benediction", 0, 10_000, 1_500, "kept up by casting it again"),
    ];

    public static IEnumerable<BuffPreset> Of(int cls) => All.Where(p => p.Class == cls);

    public static BuffPreset? Find(int cls, uint buff) => All.FirstOrDefault(p => p.Class == cls && p.Buff == buff);

    /// <summary>The name to show: the kit's own (Bloodlust, Insignia, the suggestions), else the game data's.</summary>
    public static string NameOf(uint buff, Func<uint, string?> skillName) =>
        ClassEffects.Name(buff) ?? All.FirstOrDefault(p => p.Buff == buff)?.Name ?? skillName(buff / 10) ?? skillName(buff) ?? $"Effect {buff}";

    /// <summary>The buffs to watch for a class: what the user saved, else the suggestions (Bloodlust with the lead the
    /// Ambush helper had).</summary>
    public static List<WatchedBuff> WatchesFor(int cls, IReadOnlyDictionary<int, List<WatchedBuff>>? saved, int bloodlustLeadMs)
    {
        if (saved is not null && saved.TryGetValue(cls, out var list))
            return list.Select(w =>
            {
                var c = w.Copy();
                if (c.Name.Length == 0) c.Name = NameOf(c.Buff, _ => null);
                return c;
            }).ToList();
        return Of(cls).Select(p => new WatchedBuff
        {
            Buff = p.Buff, Name = p.Name, MaxStacks = p.MaxStacks, Sound = true,
            LeadMs = p.Buff == AmbushTracker.IntentBuff ? bloodlustLeadMs : p.LeadMs,
        }).ToList();
    }
}
