using System.Buffers.Binary;
using System.Text;
using CubeRadar.Core.Protocol;

namespace DaevaKit.Kit;

/// <summary>A character as the group frames name it: its id and its home server (on the wire 8 bytes: id u32, 00 00,
/// server u16).</summary>
public readonly record struct CharId(uint Id, ushort Server)
{
    public bool IsEmpty => Id == 0;

    public static bool TryRead(ReadOnlySpan<byte> b, ref int i, out CharId who)
    {
        who = default;
        if (i + 8 > b.Length || b[i + 4] != 0 || b[i + 5] != 0) return false;
        who = new CharId(BinaryPrimitives.ReadUInt32LittleEndian(b[i..]), BinaryPrimitives.ReadUInt16LittleEndian(b[(i + 6)..]));
        i += 8;
        return true;
    }
}

/// <summary>A member of the user's party as the party list or a member frame has it. <see cref="Entity"/> is the
/// member's entity in the user's instance, 0 while it is somewhere else (then the HP fields are 0 too).
/// <see cref="Job"/> is the job byte (see the meter's ClassInfo.FromJob).</summary>
public sealed record PartyMemberRecord(CharId Who, string Name, int Slot, uint Entity, ushort CurrentServer, int Job,
    long Hp, long MaxHp, long Mp, long MaxMp, uint Zone, int Level, int ItemLevel, long Power);

/// <summary>The party list (<c>00 92</c>): the party's id, its leader (empty in a force) and the members in the
/// game's order.</summary>
public sealed record PartyRoster(ulong PartyId, CharId Leader, IReadOnlyList<PartyMemberRecord> Members);

/// <summary>HP and mana of a member of the user's party (<c>1B 92</c>) or force (<c>2B 96</c>).</summary>
public readonly record struct MemberVitals(uint Entity, long Hp, long MaxHp, long Mp, long MaxMp, bool Alive);

/// <summary>What a member's status frame (<c>1C 92</c> party, <c>2C 96</c> force, every ~2 s) says: job, zone, level,
/// item level and combat power. It has no name and no entity.</summary>
public readonly record struct MemberStatus(CharId Who, int Job, uint Zone, int Level, int ItemLevel, long Power);

/// <summary>
/// The game's group frames, found in our own captures (raids of 10.12. and 26.11., a Nightmare run of 14.10.) and checked
/// against the names, classes, HP and CP of everyone in them:
/// <list type="bullet">
/// <item><c>00 92</c> the party list, sent whenever a connection to a game server starts while in a party (log-in,
/// entering an instance) and when the party changes: u8, party id u64, leader (char id, all 0 in a force), max members
/// u32, 4 bytes, the number of members u8, the members, one trailing byte.</item>
/// <item><c>22 92</c> a member arrived in the user's instance, <c>0D 92</c> a member's info changed: one member, same
/// layout.</item>
/// <item>A member: flags u8, slot u8, entity u32 (0: not in this instance), home server u16, current server u16, an id
/// string (u8 length, a GUID), char id (8), name (u8 length), job u32, HP varint, max HP varint, mana u32, max mana u32,
/// 16 bytes, zone u32, 8 bytes, position 3 × f32, the legion (u8 length, name), u32, level u32, u32, item level u32,
/// … combat power u64, a status byte. Three bits per member sit in a bit buffer shared by the whole frame: a byte is
/// inserted where the next bit needs one (before the legion of the first member, before the combat power of the third),
/// so the combat power is read from the end of a member.</item>
/// <item><c>21 92</c> a member left the party (char id); <c>2D 96</c> / <c>22 96</c> (char id, party id u64, u8) a member
/// left the force; <c>0C 96</c> the force ended.</item>
/// <item><c>1B 96</c> a member arrived in the force (the member head up to the HP), <c>0A 96</c> joined it (party id u64,
/// then the same).</item>
/// <item><c>1B 92</c> / <c>2B 96</c> HP of a member (never the user's own): entity varint, HP varint, max HP varint,
/// mana u32, max mana u32, 4 × u32, u32, alive u8 (0 when dead).</item>
/// <item><c>00 8D</c> of the user's own entity: entity varint, flags varint, [flags 1: count varint, each kind u8 and
/// u32 (kind 1 = mana)], [flags 2: count varint, each kind u8 and i64 (kind 0 = HP, 7 = max HP)].</item>
/// </list>
/// </summary>
public static class PartyFrames
{
    private const uint MaxEntity = 9_999_999;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    /// <summary>The party list.</summary>
    public static bool TryRoster(ReadOnlySpan<byte> b, out PartyRoster roster)
    {
        roster = null!;
        if (b.Length < 27) return false;
        var party = BinaryPrimitives.ReadUInt64LittleEndian(b[1..]);
        var i = 9;
        if (!CharId.TryRead(b, ref i, out var leader)) return false;
        i += 8; // max members u32, 4 bytes
        int n = b[i++];
        if (n is < 1 or > 8) return false;
        var members = new List<PartyMemberRecord>(n);
        for (var k = 0; k < n; k++)
        {
            var start = i;
            // the member ends where the next one starts, the last one a byte before the end of the frame
            var end = k + 1 < n ? NextMember(b, start + 11) : b.Length - 1;
            if (end < 0 || !Member(b[start..end], bitsBefore: 3 * k, out var m)) return false;
            members.Add(m);
            i = end;
        }
        roster = new PartyRoster(party, leader, members);
        return true;
    }

    /// <summary>One member (<c>22 92</c>, <c>0D 92</c>).</summary>
    public static bool TryMember(ReadOnlySpan<byte> b, out PartyMemberRecord member) => Member(b, 0, out member);

    /// <summary>A member arriving in (<c>1B 96</c>) or joining (<c>0A 96</c>, <paramref name="withParty"/>: with the id of
    /// the force's party) the force. Only the head up to the HP is read.</summary>
    public static bool TryForceMember(ReadOnlySpan<byte> b, bool withParty, out ulong party, out PartyMemberRecord member)
    {
        member = null!;
        party = 0;
        var i = 0;
        if (withParty)
        {
            if (b.Length < 8) return false;
            party = BinaryPrimitives.ReadUInt64LittleEndian(b);
            i = 8;
        }
        if (!Head(b, ref i, out var h)) return false;
        member = new PartyMemberRecord(h.Who, h.Name, h.Slot, h.Entity, h.Current, h.Job, h.Hp, h.MaxHp, 0, 0, 0, 0, 0, 0);
        return true;
    }

    /// <summary>The char id at the start of a leave frame (<c>21 92</c>, <c>2D 96</c>, <c>22 96</c>), and for
    /// <c>22 96</c> the party id after it.</summary>
    public static bool TryLeft(ReadOnlySpan<byte> b, out CharId who, out ulong party)
    {
        party = 0;
        who = default;
        var i = 0;
        if (b.Length is < 8 or > 32 || !CharId.TryRead(b, ref i, out who) || who.IsEmpty) return false;
        if (b.Length >= 16) party = BinaryPrimitives.ReadUInt64LittleEndian(b[8..]);
        return true;
    }

    /// <summary>HP of a member (<c>1B 92</c> / <c>2B 96</c>).</summary>
    public static bool TryVitals(ReadOnlySpan<byte> b, out MemberVitals v)
    {
        v = default;
        var o = 0;
        if (!Wire.TryVarint(b, ref o, out var entity) || !Wire.TryVarint(b, ref o, out var hp) ||
            !Wire.TryVarint(b, ref o, out var max) || entity is 0 or > MaxEntity || max is 0 or > 999_999_999 || hp > max)
            return false;
        long mp = -1, maxMp = 0;
        if (o + 8 <= b.Length)
        {
            mp = BinaryPrimitives.ReadUInt32LittleEndian(b[o..]);
            maxMp = BinaryPrimitives.ReadUInt32LittleEndian(b[(o + 4)..]);
            if (maxMp is <= 0 or > 9_999_999 || mp > maxMp) mp = -1;
        }
        var alive = b.Length - o >= 25 ? b[o + 24] != 0 : hp > 0;
        v = new MemberVitals(entity, hp, max, mp, mp >= 0 ? maxMp : 0, alive && hp > 0);
        return true;
    }

    /// <summary>The user's own HP, max HP and mana from <c>00 8D</c> (each -1 when the frame does not have it).</summary>
    public static bool TryOwnVitals(ReadOnlySpan<byte> b, out uint entity, out long hp, out long maxHp, out long mp)
    {
        hp = maxHp = mp = -1;
        var o = 0;
        if (!Wire.TryVarint(b, ref o, out entity) || !Wire.TryVarint(b, ref o, out var flags) || entity is 0 or > MaxEntity ||
            flags is 0 or > 3)
            return false;
        if ((flags & 1) != 0)
        {
            if (!Wire.TryVarint(b, ref o, out var n) || n > 32 || o + n * 5 > b.Length) return false;
            for (var k = 0; k < n; k++, o += 5)
                if (b[o] == 1) mp = BinaryPrimitives.ReadUInt32LittleEndian(b[(o + 1)..]);
        }
        if ((flags & 2) != 0)
        {
            if (!Wire.TryVarint(b, ref o, out var n) || n > 32 || o + n * 9 > b.Length) return false;
            for (var k = 0; k < n; k++, o += 9)
            {
                var value = BinaryPrimitives.ReadInt64LittleEndian(b[(o + 1)..]);
                if (value is < 0 or > 999_999_999) return false;
                if (b[o] == 0) hp = value;
                else if (b[o] == 7) maxHp = value;
            }
        }
        return o == b.Length;
    }

    /// <summary>A member's status (<c>1C 92</c> / <c>2C 96</c>): char id, job u32, zone u32, 8 bytes, position, level u32,
    /// u32, item level u32, legion, u32, … combat power u64 and a byte at the end.</summary>
    public static bool TryStatus(ReadOnlySpan<byte> b, out MemberStatus s)
    {
        s = default;
        var i = 0;
        if (b.Length < 58 || !CharId.TryRead(b, ref i, out var who) || who.IsEmpty) return false;
        var job = BinaryPrimitives.ReadUInt32LittleEndian(b[8..]);
        var zone = BinaryPrimitives.ReadUInt32LittleEndian(b[12..]);
        var level = BinaryPrimitives.ReadUInt32LittleEndian(b[36..]);
        var itemLevel = BinaryPrimitives.ReadUInt32LittleEndian(b[44..]);
        if (job > 255 || level is 0 or > 100 || itemLevel > 99_999) return false;
        var power = BinaryPrimitives.ReadInt64LittleEndian(b[(b.Length - 9)..]);
        if (power is < 0 or > 99_999_999) power = 0;
        s = new MemberStatus(who, (int)job, zone, (int)level, (int)itemLevel, power);
        return true;
    }

    private readonly record struct MemberHead(int Flags, int Slot, uint Entity, ushort Current, CharId Who, string Name, int Job,
        long Hp, long MaxHp);

    /// <summary>flags u8, slot u8, entity u32, home u16, current u16, id string, char id, name, job u32, HP varint,
    /// max HP varint.</summary>
    private static bool Head(ReadOnlySpan<byte> b, ref int i, out MemberHead h)
    {
        h = default;
        if (i + 11 > b.Length) return false;
        int flags = b[i], slot = b[i + 1];
        var entity = BinaryPrimitives.ReadUInt32LittleEndian(b[(i + 2)..]);
        var current = BinaryPrimitives.ReadUInt16LittleEndian(b[(i + 8)..]);
        if (flags > 0x0F || slot > 16 || entity > MaxEntity) return false;
        i += 10;
        if (!Skip(b, ref i, 64) || !CharId.TryRead(b, ref i, out var who) || i >= b.Length) return false;
        int n = b[i++];
        if (n is < 1 or > 36 || i + n > b.Length || !Wire.TryName(b.Slice(i, n), out var name)) return false;
        i += n;
        if (i + 4 > b.Length) return false;
        var job = BinaryPrimitives.ReadUInt32LittleEndian(b[i..]);
        i += 4;
        if (job > 255 || !Wire.TryVarint(b, ref i, out var hp) || !Wire.TryVarint(b, ref i, out var max) || hp > max && max > 0)
            return false;
        h = new MemberHead(flags, slot, entity, current, who, name, (int)job, hp, max);
        return true;
    }

    /// <summary>A whole member in <paramref name="b"/> (it ends with its combat power and the status byte).</summary>
    private static bool Member(ReadOnlySpan<byte> b, int bitsBefore, out PartyMemberRecord m)
    {
        m = null!;
        var i = 0;
        if (!Head(b, ref i, out var h) || i + 8 + 16 + 12 + 12 > b.Length) return false;
        var mp = (long)BinaryPrimitives.ReadUInt32LittleEndian(b[i..]);
        var maxMp = (long)BinaryPrimitives.ReadUInt32LittleEndian(b[(i + 4)..]);
        i += 8 + 16;
        var zone = BinaryPrimitives.ReadUInt32LittleEndian(b[i..]);
        i += 12 + 12; // zone, 8 bytes, position
        // the first bit of this member opens a new byte of the bit buffer when the last one is full
        if (!Tail(b, i + (bitsBefore % 8 == 0 ? 1 : 0), out var level, out var itemLevel) &&
            !Tail(b, i + (bitsBefore % 8 == 0 ? 0 : 1), out level, out itemLevel))
            return false;
        if (b.Length < i + 9) return false;
        var power = BinaryPrimitives.ReadInt64LittleEndian(b[(b.Length - 9)..]);
        if (power is < 0 or > 99_999_999) power = 0;
        if (maxMp is < 0 or > 9_999_999 || mp > maxMp) mp = maxMp = 0;
        m = new PartyMemberRecord(h.Who, h.Name, h.Slot, h.Entity, h.Current, h.Job, h.Hp, h.MaxHp, mp, maxMp, zone, level,
            itemLevel, power);
        return true;
    }

    /// <summary>legion (u8 length, name), u32, level u32, u32, item level u32.</summary>
    private static bool Tail(ReadOnlySpan<byte> b, int i, out int level, out int itemLevel)
    {
        level = itemLevel = 0;
        if (i >= b.Length) return false;
        int n = b[i++];
        if (n > 48 || i + n + 16 > b.Length) return false;
        try
        {
            StrictUtf8.GetString(b.Slice(i, n));
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
        i += n + 4;
        var lv = BinaryPrimitives.ReadUInt32LittleEndian(b[i..]);
        var il = BinaryPrimitives.ReadUInt32LittleEndian(b[(i + 8)..]);
        if (lv is 0 or > 100 || il > 99_999) return false;
        level = (int)lv;
        itemLevel = (int)il;
        return true;
    }

    private static bool Skip(ReadOnlySpan<byte> b, ref int i, int max)
    {
        if (i >= b.Length) return false;
        int n = b[i++];
        if (n > max || i + n > b.Length) return false;
        i += n;
        return true;
    }

    /// <summary>Where the next member starts: 10 bytes before its id string (a GUID, 36 characters with dashes).</summary>
    private static int NextMember(ReadOnlySpan<byte> b, int from)
    {
        for (var p = from; p + 37 <= b.Length; p++)
            if (b[p] == 36 && IsGuid(b.Slice(p + 1, 36)))
                return p - 10;
        return -1;
    }

    private static bool IsGuid(ReadOnlySpan<byte> s)
    {
        for (var k = 0; k < 36; k++)
        {
            var c = s[k];
            if (k is 8 or 13 or 18 or 23)
            {
                if (c != '-') return false;
            }
            else if (!(c is >= (byte)'0' and <= (byte)'9' or >= (byte)'A' and <= (byte)'F' or >= (byte)'a' and <= (byte)'f'))
                return false;
        }
        return true;
    }
}

/// <summary>A member as the party list shows it. <see cref="Job"/>: the job byte (0 unknown); <see cref="Here"/>: in
/// the user's instance (HP known), else elsewhere; <see cref="DeadSinceMs"/> 0 while alive; <see cref="Party"/>: the
/// force party it is in (0 unknown); the HP fields are -1 / 0 when unknown.</summary>
public sealed record KitPartyMember(string Name, ushort Server, int Job, bool Self, int Slot, ulong Party, long Hp, long MaxHp,
    long Mp, long MaxMp, bool Dead, long DeadSinceMs, bool Here, int Level, int ItemLevel, long Power)
{
    public double HpShare => Hp >= 0 && MaxHp > 0 ? Math.Clamp((double)Hp / MaxHp, 0, 1) : double.NaN;

    public double MpShare => Mp >= 0 && MaxMp > 0 ? Math.Clamp((double)Mp / MaxMp, 0, 1) : double.NaN;
}

/// <summary>The user's group now: the own party (with the user, in the game's order) and the other members of the
/// force. <see cref="Version"/> grows with every change.</summary>
public sealed record KitParty(IReadOnlyList<KitPartyMember> Party, IReadOnlyList<KitPartyMember> Force, int Version)
{
    public static readonly KitParty Empty = new([], [], 0);

    /// <summary>The user is in a group (someone besides the user is in it).</summary>
    public bool InGroup => Party.Any(m => !m.Self) || Force.Count > 0;
}

/// <summary>
/// The user's party and force from the game's group frames, HP frames and player records. Members are known by their
/// char id (party list, member frames) and by their entity in the current instance (HP frames, player records); the
/// entity of a member changes with every new game server, so a new own entity forgets them until the next frames.
/// Frames come on the capture thread (<see cref="OnFrame"/>), <see cref="Snapshot"/> is read on the UI thread.
/// </summary>
public sealed class PartyTracker
{
    /// <summary>No frame of the party (or force) for this long: the user is not in one any more.</summary>
    public const long GroupGoneMs = 3 * 60_000;

    /// <summary>A member without any frame for this long is gone (a party member stays while the party is there).</summary>
    public const long MemberGoneMs = 10 * 60_000;

    private sealed class Member
    {
        public CharId Who;
        public string? Name;
        public ushort Server;
        public int Job, Slot = 99, Level, ItemLevel;
        public uint Entity;
        public ulong Party;
        public bool Mine, InForce;
        public long Hp = -1, MaxHp, Mp = -1, MaxMp, DeadMs, SeenMs, Power;
        public bool Alive = true;
    }

    private readonly object _gate = new();
    private readonly List<Member> _members = new();
    /// <summary>Player records of the current instance: entity → name, server, job.</summary>
    private readonly Dictionary<uint, (string Name, ushort Server, int Job)> _names = new();
    private uint _self;
    private string? _selfName;
    private ushort _selfServer;
    private int _selfJob;
    private CharId _selfWho;
    private int _selfSlot = 99;
    private long _selfHp = -1, _selfMax, _selfMp = -1, _selfMaxMp, _selfDeadMs;
    private long _partyMs, _forceMs;
    private int _version;

    /// <summary>The frames the tracker reads.</summary>
    public static bool Wants(Frame kind) => kind is Frame.UserState or Frame.SelfInfo or Frame.PlayerInfo or Frame.RemainHp or
        Frame.PartyHp or Frame.ForceHp or Frame.PartyList or Frame.PartyMember or Frame.PartyMemberInfo or Frame.PartyLeft or
        Frame.PartyStatus or Frame.ForceMember or Frame.ForceJoined or Frame.ForceLeft or Frame.ForcePartyLeft or
        Frame.ForceStatus or Frame.ForceEnded;

    public int Version
    {
        get
        {
            lock (_gate) return _version;
        }
    }

    public void OnFrame(Frame kind, ReadOnlySpan<byte> b, long ms)
    {
        lock (_gate)
        {
            if (Apply(kind, b, ms)) _version++;
        }
    }

    private bool Apply(Frame kind, ReadOnlySpan<byte> b, long ms)
    {
        switch (kind)
        {
            case Frame.UserState:
            {
                var o = 0;
                if (!Wire.TryVarint(b, ref o, out var id) || id is 0 or > 9_999_999 || id == _self) return false;
                var first = _self == 0;
                _self = id;
                if (first) return true; // the kit started: the entities seen so far are of this server
                // a new game server: the entities of the old one mean nothing here
                _names.Clear();
                _members.RemoveAll(m => m.Who.IsEmpty && m.Name is null);
                foreach (var m in _members) m.Entity = 0;
                return true;
            }
            case Frame.SelfInfo:
                if (!PlayerMessages.TryParseIdentity(b, isSelf: true, out var me)) return false;
                if (me.EntityId is > 0 and <= 9_999_999 && me.EntityId != _self) Apply(Frame.UserState, Varint(me.EntityId), ms);
                _selfName = me.Name;
                _selfServer = me.Server;
                if (me.Faction != PlayerFaction.Unknown && me.PcId <= 255) _selfJob = (int)me.PcId;
                return true;
            case Frame.PlayerInfo:
                return OnPlayer(b);
            case Frame.RemainHp:
            {
                if (!PartyFrames.TryOwnVitals(b, out var entity, out var hp, out var max, out var mp) || entity != _self || _self == 0)
                    return false;
                if (max > 0) _selfMax = max;
                if (hp >= 0)
                {
                    _selfHp = hp;
                    if (hp > _selfMax) _selfMax = hp;
                    _selfDeadMs = hp == 0 ? _selfDeadMs > 0 ? _selfDeadMs : ms : 0;
                }
                if (mp >= 0)
                {
                    _selfMp = mp;
                    if (mp > _selfMaxMp) _selfMaxMp = mp;
                }
                return hp >= 0 || mp >= 0 || max > 0;
            }
            case Frame.PartyHp:
            case Frame.ForceHp:
            {
                if (!PartyFrames.TryVitals(b, out var v) || v.Entity == _self) return false;
                var force = kind == Frame.ForceHp;
                var m = ByEntity(v.Entity) ?? Named(v.Entity) ?? Add(new Member { Entity = v.Entity });
                m.Entity = v.Entity;
                if (_names.TryGetValue(v.Entity, out var n) && m.Name is null) (m.Name, m.Server, m.Job) = (n.Name, n.Server, n.Job != 0 ? n.Job : m.Job);
                if (force) m.InForce = true;
                else m.Mine = true;
                Vitals(m, v.Hp, v.MaxHp, v.Mp, v.MaxMp, v.Alive, ms);
                Seen(m, force, ms);
                return true;
            }
            case Frame.PartyList:
            {
                if (!PartyFrames.TryRoster(b, out var roster)) return false;
                _partyMs = ms;
                foreach (var m in _members) m.Mine = false;
                foreach (var r in roster.Members)
                {
                    if (IsSelf(r))
                    {
                        TakeSelf(r);
                        if (r.Entity != 0 && r.MaxHp > 0)
                        {
                            _selfMax = r.MaxHp;
                            if (_selfHp < 0) _selfHp = r.Hp;
                            if (r.MaxMp > 0) _selfMaxMp = r.MaxMp;
                        }
                        continue;
                    }
                    var m = Take(r, ms);
                    m.Mine = true;
                    m.Party = roster.PartyId;
                }
                Prune(ms);
                return true;
            }
            case Frame.PartyMember:
            case Frame.PartyMemberInfo:
            {
                if (!PartyFrames.TryMember(b, out var r)) return false;
                _partyMs = ms;
                if (IsSelf(r))
                {
                    TakeSelf(r);
                    return true;
                }
                Take(r, ms).Mine = true;
                return true;
            }
            case Frame.ForceMember:
            case Frame.ForceJoined:
            {
                if (!PartyFrames.TryForceMember(b, kind == Frame.ForceJoined, out var party, out var r)) return false;
                _forceMs = ms;
                if (IsSelf(r)) return false;
                var m = Take(r, ms);
                m.InForce = true;
                if (party != 0) m.Party = party;
                return true;
            }
            case Frame.PartyLeft:
            case Frame.ForceLeft:
            case Frame.ForcePartyLeft:
            {
                if (!PartyFrames.TryLeft(b, out var who, out _)) return false;
                var party = kind == Frame.PartyLeft;
                if (who == _selfWho)
                    foreach (var m in _members)
                    {
                        if (party) m.Mine = false;
                        else m.InForce = false;
                    }
                else if (ByWho(who) is { } m)
                {
                    if (party) m.Mine = false;
                    else m.InForce = false;
                }
                else return false;
                Prune(ms);
                return true;
            }
            case Frame.ForceEnded:
                foreach (var m in _members) m.InForce = false;
                _forceMs = 0;
                Prune(ms);
                return true;
            case Frame.PartyStatus:
            case Frame.ForceStatus:
            {
                if (!PartyFrames.TryStatus(b, out var s)) return false;
                var force = kind == Frame.ForceStatus;
                if (force) _forceMs = ms;
                else _partyMs = ms;
                if (s.Who == _selfWho || ByWho(s.Who) is not { } m) return false;
                if (s.Job != 0) m.Job = s.Job;
                m.Level = s.Level;
                m.ItemLevel = s.ItemLevel;
                if (s.Power > 0) m.Power = s.Power;
                Seen(m, force, ms);
                return true;
            }
            default:
                return false;
        }
    }

    private static byte[] Varint(uint v)
    {
        var o = new List<byte>(5);
        while (v >= 0x80)
        {
            o.Add((byte)(v | 0x80));
            v >>= 7;
        }
        o.Add((byte)v);
        return o.ToArray();
    }

    /// <summary>The user's own entry of the party list: slot, id, and the name until the own record comes.</summary>
    private void TakeSelf(PartyMemberRecord r)
    {
        _selfWho = r.Who;
        _selfSlot = r.Slot;
        _selfName ??= r.Name;
        if (_selfServer == 0) _selfServer = r.Who.Server;
        if (_selfJob == 0) _selfJob = r.Job;
    }

    private bool IsSelf(PartyMemberRecord r) =>
        r.Who == _selfWho && !_selfWho.IsEmpty || r.Entity != 0 && r.Entity == _self ||
        _selfName is not null && r.Name == _selfName && (_selfServer == 0 || r.Who.Server == _selfServer);

    /// <summary>A player record: names the member with that entity, or gives a named member its entity here.</summary>
    private bool OnPlayer(ReadOnlySpan<byte> b)
    {
        if (!PlayerMessages.TryParseIdentity(b, isSelf: false, out var p) || p.EntityId is 0 or > 9_999_999) return false;
        var job = p.Faction != PlayerFaction.Unknown && p.PcId <= 255 ? (int)p.PcId : 0;
        _names[p.EntityId] = (p.Name, p.Server, job);
        var who = p.CharacterId != 0 && p.Server != 0 ? new CharId(p.CharacterId, p.Server) : default;
        var m = ByEntity(p.EntityId);
        if (m is not null && m.Name is not null && m.Name != p.Name)
        {
            m.Entity = 0; // an old entity of someone else
            m = null;
        }
        var named = ByWho(who) is { } known && known != m ? known :
            _members.FirstOrDefault(x => x != m && x.Name == p.Name && (x.Server == 0 || p.Server == 0 || x.Server == p.Server));
        if (named is not null)
        {
            // so far known only by its HP frames here: the same member
            if (m is not null) Merge(m, named);
            named.Entity = p.EntityId;
            m = named;
        }
        if (m is null) return false;
        m.Name = p.Name;
        if (m.Who.IsEmpty && !who.IsEmpty) m.Who = who;
        if (p.Server != 0) m.Server = p.Server;
        if (job != 0) m.Job = job;
        return true;
    }

    /// <summary>The member of a record (by char id, name, or a member so far known only by its entity), updated.</summary>
    private Member Take(PartyMemberRecord r, long ms)
    {
        var m = ByWho(r.Who) ?? _members.FirstOrDefault(x => x.Who.IsEmpty && x.Name == r.Name && (x.Server == 0 || x.Server == r.Who.Server));
        var byEntity = r.Entity != 0 ? ByEntity(r.Entity) : null;
        if (m is null)
            m = byEntity ?? Add(new Member());
        else if (byEntity is not null && byEntity != m)
            Merge(byEntity, m); // so far only known by its HP frames: one member
        m.Who = r.Who;
        m.Name = r.Name;
        m.Server = r.Who.Server;
        if (r.Job != 0) m.Job = r.Job;
        m.Slot = r.Slot;
        m.Entity = r.Entity;
        if (r.Level > 0) m.Level = r.Level;
        if (r.ItemLevel > 0) m.ItemLevel = r.ItemLevel;
        if (r.Power > 0) m.Power = r.Power;
        if (r.Entity != 0 && r.MaxHp > 0)
            Vitals(m, r.Hp, r.MaxHp, r.MaxMp > 0 ? r.Mp : -1, r.MaxMp, r.Hp > 0, ms);
        m.SeenMs = Math.Max(m.SeenMs, ms);
        return m;
    }

    /// <summary>Two members are one: <paramref name="from"/> goes, what it knew newer goes to <paramref name="into"/>.</summary>
    private void Merge(Member from, Member into)
    {
        if (from.SeenMs > into.SeenMs && from.Hp >= 0)
            (into.Hp, into.MaxHp, into.Mp, into.MaxMp, into.Alive, into.DeadMs) = (from.Hp, from.MaxHp, from.Mp, from.MaxMp, from.Alive, from.DeadMs);
        into.Mine |= from.Mine;
        into.InForce |= from.InForce;
        if (into.Job == 0) into.Job = from.Job;
        into.SeenMs = Math.Max(into.SeenMs, from.SeenMs);
        _members.Remove(from);
    }

    private static void Vitals(Member m, long hp, long max, long mp, long maxMp, bool alive, long ms)
    {
        m.Hp = hp;
        m.MaxHp = max;
        if (mp >= 0)
        {
            m.Mp = mp;
            m.MaxMp = maxMp;
        }
        if (alive) m.DeadMs = 0;
        else if (m.Alive || m.DeadMs == 0) m.DeadMs = ms;
        m.Alive = alive;
    }

    private void Seen(Member m, bool force, long ms)
    {
        m.SeenMs = ms;
        if (force) _forceMs = ms;
        else _partyMs = ms;
    }

    private Member Add(Member m)
    {
        _members.Add(m);
        return m;
    }

    private Member? ByEntity(uint e) => e == 0 ? null : _members.FirstOrDefault(m => m.Entity == e);

    private Member? ByWho(CharId who) => who.IsEmpty ? null : _members.FirstOrDefault(m => m.Who == who);

    /// <summary>A member known by name whose entity in this instance a player record gave.</summary>
    private Member? Named(uint e) =>
        _names.TryGetValue(e, out var n)
            ? _members.FirstOrDefault(m => m.Entity == 0 && m.Name == n.Name && (m.Server == 0 || n.Server == 0 || m.Server == n.Server))
            : null;

    /// <summary>Drops members that are in neither the party nor the force, or were not heard of for too long.</summary>
    private void Prune(long now)
    {
        var partyGone = _partyMs == 0 || now - _partyMs > GroupGoneMs;
        var forceGone = _forceMs == 0 || now - _forceMs > GroupGoneMs;
        foreach (var m in _members)
        {
            if (partyGone) m.Mine = false;
            if (forceGone) m.InForce = false;
        }
        _members.RemoveAll(m => !m.Mine && !m.InForce || m.SeenMs > 1 && now - m.SeenMs > MemberGoneMs && m.Who.IsEmpty ||
                                m.InForce && !m.Mine && m.SeenMs > 1 && now - m.SeenMs > MemberGoneMs);
        if (partyGone)
        {
            _selfSlot = 99;
            if (_members.Count == 0) _selfWho = default;
        }
    }

    /// <summary>The group now (<paramref name="now"/>: the game's clock, unix ms).</summary>
    public KitParty Snapshot(long now)
    {
        lock (_gate)
        {
            var before = _members.Count;
            Prune(now);
            if (_members.Count != before) _version++;
            var party = new List<KitPartyMember>();
            var force = new List<KitPartyMember>();
            foreach (var m in _members)
            {
                var here = m.Entity != 0 && m.Hp >= 0;
                var dead = here && !m.Alive;
                var row = new KitPartyMember(m.Name ?? "…", m.Server, m.Job, false, m.Slot, m.Party, here ? m.Hp : -1,
                    m.MaxHp, here ? m.Mp : -1, m.MaxMp, dead, dead ? m.DeadMs : 0, here, m.Level, m.ItemLevel, m.Power);
                (m.Mine ? party : force).Add(row);
            }
            if (party.Count > 0 || force.Count > 0)
            {
                var dead = _selfHp == 0;
                party.Add(new KitPartyMember(_selfName ?? "You", _selfServer, _selfJob, true, _selfSlot, 0, _selfHp,
                    Math.Max(_selfMax, _selfHp), _selfMp, Math.Max(_selfMaxMp, _selfMp), dead, dead ? _selfDeadMs : 0, true, 0,
                    0, 0));
            }
            party.Sort((a, b) => a.Slot != b.Slot ? a.Slot.CompareTo(b.Slot) : string.CompareOrdinal(a.Name, b.Name));
            force.Sort((a, b) => a.Party != b.Party ? a.Party.CompareTo(b.Party) :
                a.Slot != b.Slot ? a.Slot.CompareTo(b.Slot) : string.CompareOrdinal(a.Name, b.Name));
            return new KitParty(party, force, _version);
        }
    }
}
