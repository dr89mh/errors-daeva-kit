using CubeRadar.Core.Protocol;
using DaevaKit.Kit;

namespace DpsMeter.Protocol;

/// <summary>
/// What a meter switched on later has missed. The game sends a lot only once: the zone at the entry, a monster (boss
/// code, max HP, the owner of a summon) when it comes into view, a player's name and CP when they come into view, the
/// own character at the log-in. Without it a meter started in a dungeon knows no boss (a boss fight then ends after 8 s
/// without hits instead of 25 s, so it falls apart into pieces) and not even who the user is. The kit keeps the latest
/// frame of each here, and <see cref="Replay"/> feeds them to a starting meter.
/// </summary>
public sealed class CatchUpBuffer
{
    public const int MaxPlayers = 1500, MaxNpcs = 4000;

    private readonly object _gate = new();
    private readonly Dictionary<uint, KitFrame> _players = new(), _npcs = new(), _hp = new();
    private readonly List<GameEvent> _scratch = new();
    private KitFrame? _self, _power, _zone;
    private uint _zoneId;

    /// <summary>Whether <see cref="OnFrame"/> wants frames of this kind (to skip the copy of everything else).</summary>
    public static bool Wants(Frame kind) =>
        kind is Frame.Zone or Frame.Spawn or Frame.RemainHp or Frame.SelfInfo or Frame.PlayerInfo or Frame.CombatPower;

    public void OnFrame(Frame kind, ushort opcode, ReadOnlySpan<byte> body, long timeMs)
    {
        if (!Wants(kind)) return;
        lock (_gate)
        {
            switch (kind)
            {
                case Frame.SelfInfo:
                    _self = Copy(opcode, body, timeMs);
                    break;
                case Frame.CombatPower:
                    _power = Copy(opcode, body, timeMs);
                    break;
                case Frame.PlayerInfo:
                    if (!PlayerMessages.TryParseIdentity(body, isSelf: false, out var who)) return;
                    Put(_players, who.EntityId, Copy(opcode, body, timeMs), MaxPlayers); // an id can go to another character
                    break;
                case Frame.Zone:
                    if (First(opcode, body, timeMs) is not ZoneEvent z) return;
                    if (z.Zone != _zoneId)
                    {
                        // a new zone: its monsters are new (the meter forgets the old ones as well)
                        _npcs.Clear();
                        _hp.Clear();
                        _zoneId = z.Zone;
                        _zone = Copy(opcode, body, timeMs);
                    }
                    break;
                case Frame.Spawn:
                    if (First(opcode, body, timeMs) is not SpawnEvent s) return;
                    Put(_npcs, s.Entity, Copy(opcode, body, timeMs), MaxNpcs);
                    _hp.Remove(s.Entity);
                    break;
                case Frame.RemainHp:
                    // only for monsters seen: the boss bar of a late meter starts at the boss's real HP
                    if (First(opcode, body, timeMs) is HpEvent h && _npcs.ContainsKey(h.Entity)) _hp[h.Entity] = Copy(opcode, body, timeMs);
                    break;
            }
        }
    }

    /// <summary>The kept frames: the zone first (it clears the meter's monsters), then everything else oldest first.</summary>
    public IReadOnlyList<KitFrame> Frames()
    {
        lock (_gate)
        {
            var rest = _players.Values.Concat(_npcs.Values).Concat(_hp.Values).ToList();
            if (_self is { } self) rest.Add(self);
            if (_power is { } power) rest.Add(power);
            var all = new List<KitFrame>(rest.Count + 1);
            if (_zone is { } zone) all.Add(zone);
            all.AddRange(rest.OrderBy(f => f.TimeMs));
            return all;
        }
    }

    /// <summary>Feeds kept frames as game events (zone, monsters and their HP, players, the user and the CP only).</summary>
    public static void Replay(IEnumerable<KitFrame> frames, Action<GameEvent> sink)
    {
        var events = new List<GameEvent>();
        foreach (var f in frames)
        {
            events.Clear();
            CombatDecoder.Decode(f.Opcode, f.Body, f.TimeMs, events);
            foreach (var e in events)
                if (e is ZoneEvent or SpawnEvent or HpEvent or SelfEvent or PlayerEvent or PowerEvent) sink(e);
        }
    }

    private GameEvent? First(ushort opcode, ReadOnlySpan<byte> body, long timeMs)
    {
        _scratch.Clear();
        CombatDecoder.Decode(opcode, body, timeMs, _scratch);
        return _scratch.Count > 0 ? _scratch[0] : null;
    }

    private static KitFrame Copy(ushort opcode, ReadOnlySpan<byte> body, long timeMs) => new(opcode, body.ToArray(), timeMs);

    private static void Put(Dictionary<uint, KitFrame> map, uint key, KitFrame frame, int max)
    {
        map[key] = frame;
        if (map.Count <= max) return;
        foreach (var old in map.OrderBy(kv => kv.Value.TimeMs).Take(map.Count - max).ToList()) map.Remove(old.Key);
    }
}
