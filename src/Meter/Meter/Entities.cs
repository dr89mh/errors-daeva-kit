using CubeRadar.Core.Protocol;
using DpsMeter.Protocol;

namespace DpsMeter.Meter;

/// <summary>Who is who in the current zone: the user, players (name, class, faction), summons and their owners, NPCs.
/// Entity ids are only valid inside a zone; NPCs and summons are forgotten on a zone change, players are kept (the same
/// character keeps its id across zones, HamMeter §6.10) and renamed when a different name arrives.</summary>
public sealed class Entities
{
    public sealed class Player
    {
        public string? Name;
        public int Class;
        public PlayerFaction Faction;
        /// <summary>Combat power, 0 = not seen yet.</summary>
        public long Power;
        /// <summary>The character's server (CubeRadar.Core.Protocol.Servers), 0 = unknown.</summary>
        public ushort Server;
        /// <summary>The class comes from the player's record (<see cref="ClassInfo.FromRecord"/>): skills do not change it.</summary>
        public bool ClassFromRecord;
        /// <summary>Skills aimed at others, per class: without a record the class is the one used most.</summary>
        internal readonly int[] Uses = new int[20];

        internal void ForgetClass()
        {
            Class = 0;
            ClassFromRecord = false;
            Array.Clear(Uses);
        }
    }

    public sealed class Npc
    {
        public uint Code;
        public long MaxHp;
        public long Hp = -1;
    }

    private readonly Dictionary<uint, Player> _players = new();
    private readonly Dictionary<string, uint> _byName = new(StringComparer.Ordinal);
    private readonly Dictionary<uint, uint> _owner = new();
    private readonly Dictionary<uint, string> _ownerName = new();
    private readonly HashSet<uint> _summons = new();
    private readonly Dictionary<uint, Npc> _npcs = new();
    private readonly Dictionary<uint, long> _active = new();
    private readonly HashSet<uint> _effects = new();
    private readonly Dictionary<uint, (uint Player, long Ms)> _lastCast = new();

    /// <summary>A lingering skill effect (Bitterkalter Wind, Heilige Aura, traps …) shows up as a new entity using the
    /// skill family its player cast just before.</summary>
    private const long EffectWindowMs = 2_000;

    /// <summary>Effect ids are recycled: an id quiet for this long can be someone else's effect now.</summary>
    private const long StaleMs = 8_000;

    /// <summary>Marks the entity active; true when it had been quiet (or never seen).</summary>
    private bool Touch(uint entity, long ms)
    {
        var stale = !_active.TryGetValue(entity, out var last) || ms - last > StaleMs;
        _active[entity] = ms;
        if (stale && _effects.Remove(entity))
        {
            _summons.Remove(entity);
            _owner.Remove(entity);
        }
        return stale;
    }

    public uint Self { get; private set; }
    public uint Zone { get; private set; }

    public IReadOnlyDictionary<uint, Player> Players => _players;

    public void SetZone(uint zone)
    {
        if (zone == Zone) return;
        Zone = zone;
        _npcs.Clear();
        _owner.Clear();
        _ownerName.Clear();
        _summons.Clear();
        _active.Clear();
        _effects.Clear();
        _lastCast.Clear();
    }

    /// <summary>A new recording begins (several read one after the other, with a gap between them): which entity was who
    /// is of the last one. The zone, the user and the combat power stay; the names come again with the players.</summary>
    public void Forget()
    {
        _players.Clear();
        _byName.Clear();
        _npcs.Clear();
        _owner.Clear();
        _ownerName.Clear();
        _summons.Clear();
        _active.Clear();
        _effects.Clear();
        _lastCast.Clear();
        Self = 0;
    }

    public void SetSelf(uint entity)
    {
        Self = entity;
        var p = PlayerOf(entity);
        if (_selfPower > 0) p.Power = _selfPower;
    }

    private long _selfPower;

    /// <summary>Combat power of a player; entity 0 = the user (also kept for a later <see cref="SetSelf"/>).</summary>
    public void SetPower(uint entity, long power)
    {
        if (entity == 0 || entity == Self)
        {
            _selfPower = power;
            if (Self == 0) return;
            entity = Self;
        }
        PlayerOf(entity).Power = power;
    }

    /// <summary>Combat power of a player, from the game or else from an earlier run (see <see cref="Preload"/>), 0 unknown.</summary>
    public long Power(uint entity) => _players.TryGetValue(entity, out var p) ? p.Power > 0 ? p.Power : CacheOf(entity, p)?.Power ?? 0 : 0;

    /// <summary>The server of a player, from the game or else from an earlier run, 0 unknown.</summary>
    public ushort Server(uint entity) =>
        !_players.TryGetValue(entity, out var p) ? (ushort)0 : p.Server > 0 ? p.Server : CacheOf(entity, p)?.Server ?? (ushort)0;

    /// <param name="cls">The class from the player's record (<see cref="ClassInfo.FromRecord"/>), 0 = the record does
    /// not tell.</param>
    public void Named(uint entity, string name, PlayerFaction faction, ushort server = 0, int cls = 0)
    {
        if (name.Length == 0 || name.All(char.IsDigit)) return;
        var p = PlayerOf(entity);
        if (p.Name is not null && p.Name != name)
        {
            // id taken over by another character
            p.ForgetClass();
            (p.Power, p.Server) = (0, 0);
        }
        p.Name = name;
        if (faction != PlayerFaction.Unknown) p.Faction = faction;
        if (server != 0) p.Server = server;
        if (cls > 0)
        {
            if (p.Class != 0 && p.Class != cls) ClassChanged?.Invoke(entity, p.Class, cls, 0, "record");
            p.Class = cls;
            p.ClassFromRecord = true;
        }
        _byName[name] = entity;
        _npcs.Remove(entity);
        _summons.Remove(entity);
    }

    public void Spawned(SpawnEvent s)
    {
        Touch(s.Entity, s.TimeMs);
        _effects.Remove(s.Entity);
        var ownedByPlayer = s.Owner != s.Entity && IsPlayer(s.Owner) ||
                            s.OwnerName is { } on && _byName.TryGetValue(on, out var byName) && byName != s.Entity;
        if (s.Summonish || ownedByPlayer)
        {
            _summons.Add(s.Entity);
            _npcs.Remove(s.Entity);
            if (_players.TryGetValue(s.Entity, out var was) && was.Name is null) _players.Remove(s.Entity); // its hits came first
            if (s.Owner != 0 && s.Owner != s.Entity) _owner[s.Entity] = s.Owner;
            if (s.OwnerName is { Length: > 0 } n) _ownerName[s.Entity] = n;
            return;
        }
        if (s.NpcCode == 0) return;
        if (_players.ContainsKey(s.Entity) && s.Entity != Self) _players.Remove(s.Entity); // id reused by a monster
        // the same for a summon whose end the meter missed: else the hits on this monster (a boss) were lost as hits on a summon
        if (_summons.Remove(s.Entity))
        {
            _owner.Remove(s.Entity);
            _ownerName.Remove(s.Entity);
        }
        if (!_npcs.TryGetValue(s.Entity, out var npc)) _npcs[s.Entity] = npc = new Npc();
        npc.Code = s.NpcCode;
        if (s.HpMax > 0) npc.MaxHp = s.HpMax;
        npc.Hp = -1;
    }

    public void Hp(uint entity, long hp)
    {
        if (_npcs.TryGetValue(entity, out var npc)) npc.Hp = hp;
    }

    /// <summary><c>02 38</c>: a known player's cast is remembered per skill family; a new entity casting the same family
    /// right after it is that player's lingering effect. Any other unknown caster of a class skill is a player.</summary>
    public void Cast(CastEvent c)
    {
        var stale = Touch(c.Actor, c.TimeMs);
        var cls = Skills.ClassOf(c.Skill);
        if (cls is 0 or ClassInfo.Spirit || _npcs.ContainsKey(c.Actor) || _summons.Contains(c.Actor)) return;
        var family = Skills.Family(c.Skill);
        if (stale && Name(c.Actor) is null && EffectOf(family, c.Actor, c.TimeMs)) return;
        SetClass(c.Actor, cls, c.Skill, "cast", selfTargeted: c.Target == c.Actor || c.Target == 0);
        _lastCast[family] = (c.Actor, c.TimeMs);
    }

    private bool EffectOf(uint family, uint actor, long ms)
    {
        if (!_lastCast.TryGetValue(family, out var cast) || cast.Player == actor || ms - cast.Ms > EffectWindowMs ||
            !IsPlayer(cast.Player)) return false;
        _summons.Add(actor);
        _effects.Add(actor);
        _owner[actor] = cast.Player;
        if (_players.TryGetValue(actor, out var was) && was.Name is null) _players.Remove(actor);
        return true;
    }

    /// <summary>The player a summon belongs to by its owner link (no guessing); null for anything else.</summary>
    public uint? OwnerOf(uint summon)
    {
        if (!_summons.Contains(summon)) return null;
        var at = summon;
        for (var i = 0; i < 4; i++)
        {
            if (_owner.TryGetValue(at, out var next))
            {
                if (IsPlayer(next)) return next;
                at = next;
                continue;
            }
            if (_ownerName.TryGetValue(at, out var name) && _byName.TryGetValue(name, out var byName) && IsPlayer(byName))
                return byName;
            break;
        }
        return null;
    }

    public Npc? NpcOf(uint entity) => _npcs.GetValueOrDefault(entity);

    public bool IsSummon(uint entity) => _summons.Contains(entity);

    public bool IsPlayer(uint entity) => _players.ContainsKey(entity) && !_summons.Contains(entity) && !_npcs.ContainsKey(entity);

    public Player? PlayerInfo(uint entity) => IsPlayer(entity) ? _players[entity] : null;

    public string? Name(uint entity) => _players.TryGetValue(entity, out var p) ? p.Name ?? Cached(entity, p) : null;

    /// <summary>Names and combat power from an earlier run of the meter (the game sends them only when a player comes into
    /// view): the name for a player without one whose class is the cached one, unless that name is on another id now; the
    /// power for a player without one who is the cached character.</summary>
    private readonly Dictionary<uint, (string Name, int Class, long Power, ushort Server)> _cache = new();

    public void Preload(uint entity, string name, int cls, long power = 0, ushort server = 0)
    {
        if (name.Length > 0 && cls > 0) _cache[entity] = (name, cls, power, server);
    }

    /// <summary>The cached entry of a player when it is the same character: same name, or no name yet and the cached name fits.</summary>
    private (string Name, int Class, long Power, ushort Server)? CacheOf(uint entity, Player p) =>
        _cache.TryGetValue(entity, out var c) && (p.Name is { } name ? name == c.Name : Cached(entity, p) is not null) ? c : null;

    private string? Cached(uint entity, Player p)
    {
        if (p.Class == 0 || !_cache.TryGetValue(entity, out var c) || c.Class != p.Class) return null;
        return _byName.TryGetValue(c.Name, out var other) && other != entity ? null : c.Name;
    }

    /// <summary>Players with a name from the game (not from the cache) and their combat power, for the next start.</summary>
    public IEnumerable<(uint Entity, string Name, int Class, long Power, ushort Server)> NamedPlayers() =>
        _players.Where(kv => kv.Value is { Name: not null, Class: > 0 } && IsPlayer(kv.Key))
            .Select(kv => (kv.Key, kv.Value.Name!, kv.Value.Class, Power(kv.Key), Server(kv.Key)));

    public int Class(uint entity) => _players.TryGetValue(entity, out var p) ? p.Class : 0;

    /// <summary>The player behind an action: summons resolve to their owner (followed a few steps, a summon can have a
    /// summon as owner), otherwise a player skill makes the actor a player. Null: not a player.</summary>
    public uint? Source(uint actor, uint skill, long ms, Func<int, uint?> uniqueOfClass, bool selfTargeted = false)
    {
        var stale = Touch(actor, ms);
        if (_summons.Contains(actor))
            return Skills.IsPlayerSkill(skill) ? SummonOwner(actor, skill, uniqueOfClass) : null; // an enemy's effect
        if (_npcs.ContainsKey(actor) || !Skills.IsPlayerSkill(skill)) return null;
        var cls = Skills.ClassOf(skill);
        if (cls is not (0 or ClassInfo.Spirit) && stale && Name(actor) is null && EffectOf(Skills.Family(skill), actor, ms))
            return SummonOwner(actor, skill, uniqueOfClass);
        if (cls == ClassInfo.Spirit)
        {
            // an Elementalist spirit whose spawn we missed: a summon from now on
            _summons.Add(actor);
            return SummonOwner(actor, skill, uniqueOfClass);
        }
        if (cls == 0)
        {
            // theostone / pet skill: only for an actor already known as a player
            return _players.ContainsKey(actor) ? actor : null;
        }
        SetClass(actor, cls, skill, "hit", selfTargeted);
        return actor;
    }

    private uint? SummonOwner(uint actor, uint skill, Func<int, uint?> uniqueOfClass)
    {
        var at = actor;
        for (var i = 0; i < 4; i++)
        {
            if (_owner.TryGetValue(at, out var next))
            {
                if (IsPlayer(next)) return next;
                if (!_summons.Contains(next)) break;
                at = next;
                continue;
            }
            if (_ownerName.TryGetValue(at, out var name) && _byName.TryGetValue(name, out var byName) && IsPlayer(byName))
            {
                _owner[at] = byName;
                return byName;
            }
            break;
        }
        // No owner link: a class skill tells the class; if exactly one such player is around, it is theirs.
        var cls = Skills.ClassOf(skill);
        if (cls == ClassInfo.Spirit) cls = 16;
        if (cls != 0 && uniqueOfClass(cls) is { } guess)
        {
            _owner[actor] = guess;
            return guess;
        }
        return null;
    }

    /// <summary>For diagnosis (<c>classprobe</c>): entity, old class, new class, skill and the event that set it.</summary>
    public Action<uint, int, int, uint, string>? ClassChanged;

    /// <summary>
    /// The class of a player without a record. Effects of other classes arrive as the player's own: group buffs (a
    /// Chanter's Sprint Mantra, a Templar's Nezekan's Shield) as cast on themselves, a Gladiator's Predation, a Templar's
    /// Guarding Seal or a Chanter's Protection Circle even as aimed at others. So a skill aimed at the player itself only
    /// sets a class that is still unknown, and a skill aimed at someone else changes it only once its class has been used
    /// more often than the current one.
    /// </summary>
    private void SetClass(uint entity, int cls, uint skill, string via, bool selfTargeted)
    {
        var p = PlayerOf(entity);
        if (p.ClassFromRecord || (uint)cls >= p.Uses.Length) return;
        if (!selfTargeted) p.Uses[cls]++;
        if (p.Class == cls) return;
        if (p.Class != 0 && (selfTargeted || p.Uses[cls] <= p.Uses[p.Class])) return;
        if (p.Class != 0) ClassChanged?.Invoke(entity, p.Class, cls, skill, via + (selfTargeted ? " (self)" : ""));
        p.Class = cls;
    }

    private Player PlayerOf(uint entity)
    {
        if (!_players.TryGetValue(entity, out var p)) _players[entity] = p = new Player();
        return p;
    }
}
