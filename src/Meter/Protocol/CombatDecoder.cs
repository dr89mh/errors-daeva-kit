using System.Buffers.Binary;
using CubeRadar.Core.Protocol;

namespace DpsMeter.Protocol;

// Decoded game events the meter needs. Layouts: HamMeter docs/protocol.md (GPL-3.0, confirmed there against the game's
// own combat analysis), cyberbadger6969/aion2-dps-meter PacketParser (GPL-3.0) and the Raid Announcer's CombatDecoder.

public abstract record GameEvent(long TimeMs);

/// <summary><c>01 40</c>: the user entered a zone (open world 1010/1110, dungeons/raids 2xxxxx/6xxxxx).</summary>
public sealed record ZoneEvent(long TimeMs, uint Zone) : GameEvent(TimeMs);

/// <summary><c>4A 36</c> / <c>33 36</c>: this entity is the user.</summary>
public sealed record SelfEvent(long TimeMs, uint Entity) : GameEvent(TimeMs);

/// <summary><c>33 36</c> / <c>45 36</c>: a player's name (and faction when the record says so).</summary>
/// <summary>A player came into view: name, faction and server (0 unknown).</summary>
public sealed record PlayerEvent(long TimeMs, uint Entity, string Name, PlayerFaction Faction, ushort Server = 0, uint PcId = 0) : GameEvent(TimeMs);
/// <summary>Combat power of a player; entity 0 = the user (frame <c>56 36</c>).</summary>
public sealed record PowerEvent(long TimeMs, uint Entity, long Power) : GameEvent(TimeMs);

/// <summary><c>41 36</c>: an NPC, summon or effect appeared. <see cref="Owner"/> / <see cref="OwnerName"/>: the player
/// behind a summon when the record names one.</summary>
public sealed record SpawnEvent(long TimeMs, uint Entity, byte Kind, uint NpcCode, long HpMax, uint Owner, string? OwnerName)
    : GameEvent(TimeMs)
{
    /// <summary>Spirits, pets, totems and lingering skill effects: never a player, never an enemy of the party.</summary>
    public bool Summonish => Kind is 0x5F or 0x1C or 0x1F or 0x1D or 0x5D;
}

/// <summary><c>02 38</c>: skill use announcement (start of a cast). <see cref="Kind"/> 2: a skill used on a target (the
/// frame also carries its position); 0: no target position, either a buff, heal or shield the player pressed (a code
/// ending in 0) or one the game set off by itself (see <see cref="Auto"/>).</summary>
public sealed record CastEvent(long TimeMs, uint Actor, uint Skill, uint Target) : GameEvent(TimeMs)
{
    public byte Kind { get; init; } = 2;

    /// <summary>Set off by the game, not by a key press: a kind 0 cast with a follow-up code (not ending in 0: a mantra
    /// pulsing every second, a proc, the next hit of a skill) or of a passive (skill number 70 and up).</summary>
    public bool Auto => Kind == 0 && (Skill % 10 != 0 || Skill / 10_000 % 100 >= 70);
}

[Flags]
public enum HitFlags : ushort
{
    None = 0,
    Crit = 1,
    Back = 2,
    Front = 4,
    Perfect = 8,
    /// <summary>The game's „Wucht“ (DOUB): double damage.</summary>
    Double = 16,
    /// <summary>The game's „Mehrfachtreffer“ (MULT).</summary>
    Multi = 32,
    Block = 64,
    Parry = 128,
    /// <summary>Miss or resist: no amount.</summary>
    Miss = 256,
    /// <summary>A periodic tick (<c>05 38</c>).</summary>
    Tick = 512,
    /// <summary>A periodic heal tick (HoT).</summary>
    HealTick = 1024,
}

/// <summary><c>04 38</c> direct hit / heal (with amount, or a miss) or <c>05 38</c> periodic tick.</summary>
public sealed record HitEvent(long TimeMs, uint Actor, uint Target, uint Skill, long Amount, HitFlags Flags) : GameEvent(TimeMs)
{
    public bool Periodic => (Flags & (HitFlags.Tick | HitFlags.HealTick)) != 0;
}

/// <summary><c>00 8D</c>: remaining HP of an entity.</summary>
public sealed record HpEvent(long TimeMs, uint Entity, long Hp) : GameEvent(TimeMs)
{
    /// <summary>Max HP when the frame has it too (0: not in it).</summary>
    public long MaxHp { get; init; }
}

/// <summary><c>04 8D</c>: an entity died. <see cref="KillerName"/>: the character name of the killing blow.</summary>
public sealed record KillEvent(long TimeMs, uint Entity, uint Killer, string? KillerName) : GameEvent(TimeMs);

/// <summary><c>2A 38</c> / <c>2B 38</c>: a buff or debuff landed on <see cref="Target"/>. <see cref="Buff"/> is the
/// effect id (skill code × 10 + variant), <see cref="DurationMs"/> -1 = until removed.</summary>
public sealed record BuffEvent(long TimeMs, uint Target, uint Buff, uint Caster, long DurationMs, uint Source, uint Stack)
    : GameEvent(TimeMs)
{
    public uint Skill => Buff / 10;
}

/// <summary><c>0E 92</c>: a buff or debuff ended early (dispelled, cancelled, its holder died).</summary>
public sealed record BuffEndEvent(long TimeMs, uint Target, uint Buff) : GameEvent(TimeMs);

/// <summary><c>1B 92</c> (party) / <c>2B 96</c> (force, the raid): HP of a member of the user's group. The game sends
/// it only for the other members, so it says who is in the group.</summary>
public sealed record MemberEvent(long TimeMs, uint Entity, long Hp, long HpMax, bool Force) : GameEvent(TimeMs);

/// <summary><c>03 36</c>: the server's answer to the client's ping, with the client's own time stamp in it.</summary>
public sealed record PongEvent(long TimeMs, long Echoed) : GameEvent(TimeMs);

/// <summary>The frames the meter reads.</summary>
public enum Frame : byte
{
    None, Zone, UserState, SelfInfo, PlayerInfo, Spawn, Cast, Hit, Dot, RemainHp, Kill, Buffs, Buff, BuffEnd,
    PartyHp, ForceHp, Pong, CombatPower,
    /// <summary>The game's counters (entries, tickets, energy): all of them / one changed. Read by the kit, not the meter.</summary>
    Counters, Counter,
}

/// <summary>Opcode of every frame (wire bytes "04 38" = 0x0438). Built in from <c>opcodes.json</c>; a newer table
/// (GitHub, or the user's own file) can replace it at run time, so a game patch that only moves opcodes needs no new
/// version of the meter.</summary>
public static class Op
{
    private static ushort[] _codes = new ushort[Enum.GetValues<Frame>().Length];
    private static Frame[] _kinds = new Frame[65536];

    static Op()
    {
        var map = OpcodeTable.Embedded();
        if (map is not null) Apply(map.Value.Opcodes, map.Value.Version, "built-in");
    }

    /// <summary>Version of the table in use (yyyy-mm-dd…) and where it came from.</summary>
    public static string Version { get; private set; } = "";

    public static string Source { get; private set; } = "";

    public static Frame KindOf(ushort op) => _kinds[op];

    public static ushort Code(Frame f) => _codes[(int)f];

    public static ushort Zone => Code(Frame.Zone);
    public static ushort UserState => Code(Frame.UserState);
    public static ushort SelfInfo => Code(Frame.SelfInfo);
    public static ushort PlayerInfo => Code(Frame.PlayerInfo);
    public static ushort Spawn => Code(Frame.Spawn);
    public static ushort Cast => Code(Frame.Cast);
    public static ushort Hit => Code(Frame.Hit);
    public static ushort Dot => Code(Frame.Dot);
    public static ushort RemainHp => Code(Frame.RemainHp);
    public static ushort Kill => Code(Frame.Kill);
    public static ushort Buffs => Code(Frame.Buffs);
    public static ushort Buff => Code(Frame.Buff);
    public static ushort BuffEnd => Code(Frame.BuffEnd);

    /// <summary>Takes over the frames named in <paramref name="map"/> (the others keep their opcode). Nothing changes
    /// when a value is not two hex bytes or two frames would share an opcode.</summary>
    public static bool Apply(IReadOnlyDictionary<string, string> map, string version, string source)
    {
        var codes = (ushort[])_codes.Clone();
        foreach (var (name, value) in map)
        {
            if (!Enum.TryParse<Frame>(name, ignoreCase: true, out var f) || f == Frame.None) continue;
            if (!OpcodeTable.TryParse(value, out var code)) return false;
            codes[(int)f] = code;
        }
        var kinds = new Frame[65536];
        for (var i = 1; i < codes.Length; i++)
        {
            if (codes[i] == 0) continue;
            if (kinds[codes[i]] != Frame.None) return false;
            kinds[codes[i]] = (Frame)i;
        }
        // whole arrays are swapped: the capture thread sees the old table or the new one, never a mix
        _kinds = kinds;
        _codes = codes;
        Version = version;
        Source = source;
        return true;
    }
}

/// <summary>Reads opcode tables: <c>{ "version": "2026-12-07", "opcodes": { "Hit": "04 38", … } }</c>.</summary>
public static class OpcodeTable
{
    public static (string Version, Dictionary<string, string> Opcodes)? Embedded()
    {
        using var s = typeof(OpcodeTable).Assembly.GetManifestResourceStream("opcodes.json");
        return s is null ? null : Parse(new StreamReader(s).ReadToEnd());
    }

    public static (string Version, Dictionary<string, string> Opcodes)? Parse(string json)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json, new System.Text.Json.JsonDocumentOptions
            {
                CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true,
            });
            var root = doc.RootElement;
            var version = root.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "";
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (root.TryGetProperty("opcodes", out var ops))
                foreach (var p in ops.EnumerateObject())
                    if (p.Value.GetString() is { } code) map[p.Name] = code;
            return map.Count == 0 ? null : (version, map);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>"04 38" (also "0438" or "0x0438") → 0x0438.</summary>
    public static bool TryParse(string text, out ushort code)
    {
        var hex = text.Replace(" ", "").Replace("0x", "", StringComparison.OrdinalIgnoreCase);
        return ushort.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out code) && hex.Length == 4 && code != 0;
    }
}

/// <summary>Turns game frames into <see cref="GameEvent"/>s. Unknown opcodes and malformed bodies are ignored.</summary>
public static class CombatDecoder
{
    private const uint MaxEntity = 9_999_999;
    private const uint MaxAmount = 99_999_999;

    public static void Decode(ushort op, ReadOnlySpan<byte> b, long t, List<GameEvent> output)
    {
        try
        {
            switch (Op.KindOf(op))
            {
                case Frame.Cast: Cast(b, t, output); break;
                case Frame.Hit: Hit(b, t, output); break;
                case Frame.Dot: Dot(b, t, output); break;
                case Frame.Spawn: Spawn(b, t, output); break;
                case Frame.RemainHp: RemainHp(b, t, output); break;
                case Frame.Kill: Kill(b, t, output); break;
                case Frame.Buffs: Buffs(b, t, counted: true, output); break;
                case Frame.Buff: Buffs(b, t, counted: false, output); break;
                case Frame.BuffEnd: BuffEnd(b, t, output); break;
                case Frame.PartyHp:
                case Frame.ForceHp:
                {
                    var o = 0;
                    if (Wire.TryVarint(b, ref o, out var id) && Wire.TryVarint(b, ref o, out var hp) && Wire.TryVarint(b, ref o, out var max) &&
                        id is > 0 and <= MaxEntity && max is > 0 and <= 999_999_999 && hp <= max)
                        output.Add(new MemberEvent(t, id, hp, max, Op.KindOf(op) == Frame.ForceHp));
                    break;
                }
                case Frame.Pong:
                    if (b.Length >= 10 && b[0] == 0 && b[1] == 0)
                        output.Add(new PongEvent(t, BinaryPrimitives.ReadInt64LittleEndian(b[2..])));
                    break;
                case Frame.Zone:
                    if (b.Length >= 4) output.Add(new ZoneEvent(t, BinaryPrimitives.ReadUInt32LittleEndian(b)));
                    break;
                case Frame.UserState:
                {
                    var o = 0;
                    if (Wire.TryVarint(b, ref o, out var id) && id is > 0 and <= MaxEntity) output.Add(new SelfEvent(t, id));
                    break;
                }
                case Frame.SelfInfo:
                case Frame.PlayerInfo:
                    var self = Op.KindOf(op) == Frame.SelfInfo;
                    if (PlayerMessages.TryParseIdentity(b, self, out var who) && who.EntityId <= MaxEntity)
                    {
                        if (self) output.Add(new SelfEvent(t, who.EntityId));
                        output.Add(new PlayerEvent(t, who.EntityId, who.Name, who.Faction, who.Server, who.PcId));
                        var power = self ? PowerMessages.OfSelf(b) : PowerMessages.OfPlayer(b);
                        if (power > 0) output.Add(new PowerEvent(t, who.EntityId, power));
                    }
                    break;
                case Frame.CombatPower:
                    if (PowerMessages.OfPowerFrame(b) is > 0 and var own) output.Add(new PowerEvent(t, 0, own));
                    break;
            }
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            // a body shorter than its layout: ignore, like every other malformed frame
        }
    }

    /// <summary>actor varint, varint, skill u32, u8 (counts up), kind u8, target varint, ...</summary>
    private static void Cast(ReadOnlySpan<byte> b, long t, List<GameEvent> output)
    {
        var o = 0;
        if (!Wire.TryVarint(b, ref o, out var actor) || !Wire.TryVarint(b, ref o, out _) ||
            !Wire.TryU32(b, ref o, out var skill) || !Wire.TryU8(b, ref o, out _) || !Wire.TryU8(b, ref o, out var kind) ||
            !Wire.TryVarint(b, ref o, out var target)) return;
        if (actor == 0 || actor > MaxEntity || skill == 0 || skill > 299_999_999) return;
        output.Add(new CastEvent(t, actor, skill, target) { Kind = kind });
    }

    /// <summary>
    /// target varint, layout varint (≤ 255, low nibble 4..7, bit 20 = multi hit), varint, actor varint, skill u32, u8,
    /// hit type varint (2 normal, 3 crit, 1 miss, 6 resist: no more fields), detail block (nibble 6: flags u8, HP varint,
    /// direction u8; nibble 5/7: 3 bytes; nibble 4: nothing), 8 bytes, varint (power), amount varint.
    /// </summary>
    private static void Hit(ReadOnlySpan<byte> b, long t, List<GameEvent> output)
    {
        var o = 0;
        if (!Wire.TryVarint(b, ref o, out var target) || !Wire.TryVarint(b, ref o, out var layout) ||
            !Wire.TryVarint(b, ref o, out _) || !Wire.TryVarint(b, ref o, out var actor) ||
            !Wire.TryU32(b, ref o, out var skill) || !Wire.TryU8(b, ref o, out _) ||
            !Wire.TryVarint(b, ref o, out var hitType)) return;
        var nibble = layout & 0x0F;
        if (layout > 255 || nibble is < 4 or > 7) return;
        if (actor == 0 || actor > MaxEntity || target == 0 || target > MaxEntity || skill == 0 || skill > 299_999_999) return;

        var flags = (layout & 0x20) != 0 ? HitFlags.Multi : HitFlags.None;
        if (hitType is 1 or 6)
        {
            output.Add(new HitEvent(t, actor, target, skill, 0, flags | HitFlags.Miss));
            return;
        }
        if (hitType == 3) flags |= HitFlags.Crit;
        if (nibble == 6)
        {
            if (!Wire.TryU8(b, ref o, out var f) || !Wire.TryVarint(b, ref o, out _) || !Wire.TryU8(b, ref o, out var dir)) return;
            if ((f & 0x01) != 0) flags |= HitFlags.Block;
            if ((f & 0x02) != 0) flags |= HitFlags.Parry;
            if ((f & 0x04) != 0) flags |= HitFlags.Perfect;
            if ((f & 0x08) != 0) flags |= HitFlags.Double;
            if (dir == 1) flags |= HitFlags.Back;
            else if (dir == 2) flags |= HitFlags.Front;
        }
        else if (nibble != 4) o += 3;
        o += 8;
        if (o > b.Length || !Wire.TryVarint(b, ref o, out _) || !Wire.TryVarint(b, ref o, out var amount)) return;
        if (amount is 0 or > MaxAmount) return;
        output.Add(new HitEvent(t, actor, target, skill, amount, flags));
    }

    /// <summary>target varint, effect u8 (damage 02/0A, heal 01/09/0B; exact values), actor varint, varint,
    /// skill × 100 u32, amount varint</summary>
    private static void Dot(ReadOnlySpan<byte> b, long t, List<GameEvent> output)
    {
        var o = 0;
        if (!Wire.TryVarint(b, ref o, out var target) || !Wire.TryU8(b, ref o, out var effect) ||
            !Wire.TryVarint(b, ref o, out var actor) || !Wire.TryVarint(b, ref o, out _) ||
            !Wire.TryU32(b, ref o, out var raw) || !Wire.TryVarint(b, ref o, out var amount)) return;
        var flags = effect switch
        {
            0x02 or 0x0A => HitFlags.Tick,
            0x01 or 0x09 or 0x0B => HitFlags.HealTick,
            _ => HitFlags.None,
        };
        var skill = raw / 100;
        if (flags == HitFlags.None || actor == 0 || actor > MaxEntity || target == 0 || target > MaxEntity ||
            skill == 0 || amount is 0 or > MaxAmount) return;
        output.Add(new HitEvent(t, actor, target, skill, amount, flags));
    }

    private static readonly byte[] SummonBoundary = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF];
    private static readonly byte[][] SummonHeaders = [[0x07, 0x02, 0x06], [0x07, 0x02, 0x01]];

    /// <summary>entity varint, kind u8, flags u8, head at +2 (fallback +4): [name], npc u32, m1, m2, x y z heading,
    /// [12 bytes if m1 &amp; 08], 2 bytes, 01, hp varint, hp max varint. Summon owner: see <see cref="FindOwner"/>.</summary>
    private static void Spawn(ReadOnlySpan<byte> b, long t, List<GameEvent> output)
    {
        var o = 0;
        if (!Wire.TryVarint(b, ref o, out var entity) || entity == 0 || o + 2 > b.Length) return;
        var kind = b[o];
        uint npc = 0;
        long cur = 0, max = 0;
        string? name = null;
        if (!Head(b, o + 2, ref npc, ref cur, ref max, ref name)) Head(b, o + 4, ref npc, ref cur, ref max, ref name);
        var owner = FindOwner(b[o..], entity);
        output.Add(new SpawnEvent(t, entity, kind, npc, max, owner, name));
    }

    private static bool Head(ReadOnlySpan<byte> b, int o, ref uint npc, ref long cur, ref long max, ref string? name)
    {
        if (!Wire.TryU8(b, ref o, out var gate)) return false;
        string? inline = null;
        if ((gate & 1) != 0)
        {
            if (!Wire.TryU8(b, ref o, out var len) || len == 0 || o + len > b.Length) return false;
            if (len <= 36 && Wire.TryName(b.Slice(o, len), out var n)) inline = n;
            o += len;
        }
        if (!Wire.TryU32(b, ref o, out var code) || code > 0x00FF_FFFF) return false;
        if (!Wire.TryU8(b, ref o, out var m1) || (m1 & ~0x48) != 0) return false;
        if (!Wire.TryU8(b, ref o, out var m2) || m2 is not (0x02 or 0x03)) return false;
        npc = code;
        name = inline;
        o += 16; // x y z heading
        if ((m1 & 0x08) != 0) o += 12;
        o += 2;
        if (o >= b.Length || b[o] != 0x01) return true;
        o++;
        if (Wire.TryVarint(b, ref o, out var c) && Wire.TryVarint(b, ref o, out var m))
        {
            cur = c;
            max = m;
        }
        return true;
    }

    /// <summary>
    /// The player behind a summon, two known ways: after a run of eight <c>FF</c> a header <c>07 02 06</c> / <c>07 02 01</c>
    /// with the owner's entity id 3 bytes after its start as u16 (HamMeter), or the owner block
    /// <c>06 | owner u32 | legion u32 | 00 00 | server u16 | len u8 | legion name</c> (AionMeter). 0 = none found;
    /// the engine only believes an owner it knows as a player.
    /// </summary>
    private static uint FindOwner(ReadOnlySpan<byte> b, uint self)
    {
        var boundary = b.IndexOf(SummonBoundary);
        if (boundary >= 0)
        {
            var after = b[(boundary + SummonBoundary.Length)..];
            foreach (var header in SummonHeaders)
            {
                var at = after.IndexOf(header);
                if (at >= 0 && at + 5 <= after.Length)
                {
                    var owner = (uint)(after[at + 3] | after[at + 4] << 8);
                    if (owner > 1 && owner != self) return owner;
                }
            }
        }
        for (var i = 1; i + 13 <= b.Length; i++)
        {
            if (b[i - 1] != 0x06) continue;
            var parent = Wire.U32(b, i);
            if (parent is 0 or > MaxEntity || parent == self || Wire.U16(b, i + 8) != 0) continue;
            var server = Wire.U16(b, i + 10);
            if (server is < 1000 or >= 3000) continue;
            var len = b[i + 12];
            if (len is < 1 or > 48 || i + 13 + len > b.Length || !Wire.TryName(b.Slice(i + 13, len), out _)) continue;
            return parent;
        }
        return 0;
    }

    /// <summary>entity varint, 3 × varint, hp u64</summary>
    /// <summary>entity varint, varint, count varint, per entry: kind u8 (00 = HP now, 07 = max HP), value i64. Players
    /// get a frame with only the max HP after a buff changed it: that one is no HP.</summary>
    private static void RemainHp(ReadOnlySpan<byte> b, long t, List<GameEvent> output)
    {
        var o = 0;
        if (!Wire.TryVarint(b, ref o, out var entity) || !Wire.TryVarint(b, ref o, out _) ||
            !Wire.TryVarint(b, ref o, out var count) || count is 0 or > 8 || entity == 0 || entity > MaxEntity) return;
        long hp = -1, max = 0;
        for (var i = 0; i < count; i++)
        {
            if (!Wire.TryU8(b, ref o, out var kind) || o + 8 > b.Length) break;
            var value = BinaryPrimitives.ReadInt64LittleEndian(b[o..]);
            o += 8;
            if (value is < 0 or > 1_000_000_000_000L) return;
            if (kind == 0) hp = value;
            else if (kind == 7) max = value;
            if (i == 0 && kind > 0x7F) return; // not this layout
        }
        if (hp >= 0) output.Add(new HpEvent(t, entity, hp) { MaxHp = max });
    }

    /// <summary>
    /// target varint, [<c>2A 38</c>: count u8], per entry: flags u8, stack varint, effect u32, duration u64 ms (all FF:
    /// until removed), expiry u64 (server ms), [flags 01: caster varint], level u8, [flags 02: source skill u32], u8,
    /// [flags 04: varint], [flags 08: u32], [flags 10: position 3 × f32]. Layout: TheLoop705/aion2dps (verified there on
    /// 4,866 real frames, all ending exactly) and Kuroukihime/AIon2-Dps-Meter (optional fields by flag), both GPL-3.0.
    /// The whole frame must end exactly, otherwise nothing of it is believed.
    /// </summary>
    private static void Buffs(ReadOnlySpan<byte> b, long t, bool counted, List<GameEvent> output)
    {
        var o = 0;
        if (!Wire.TryVarint(b, ref o, out var target) || target == 0 || target > MaxEntity) return;
        var n = 1;
        if (counted)
        {
            if (!Wire.TryU8(b, ref o, out var c) || c is < 1 or > 16) return;
            n = c;
        }
        var found = new List<BuffEvent>(n);
        for (var k = 0; k < n; k++)
        {
            if (!Wire.TryU8(b, ref o, out var flags) || (flags & 0xE0) != 0 || !Wire.TryVarint(b, ref o, out var stack) ||
                !Wire.TryU32(b, ref o, out var buff) || o + 16 > b.Length) return;
            var duration = BinaryPrimitives.ReadUInt64LittleEndian(b[o..]);
            o += 16; // duration, expiry
            uint caster = 0, source = 0;
            if ((flags & 0x01) != 0 && !Wire.TryVarint(b, ref o, out caster)) return;
            o++; // level
            if ((flags & 0x02) != 0 && !Wire.TryU32(b, ref o, out source)) return;
            o++;
            if ((flags & 0x04) != 0 && !Wire.TryVarint(b, ref o, out _)) return;
            if ((flags & 0x08) != 0) o += 4;
            if ((flags & 0x10) != 0) o += 12;
            if (o > b.Length) return;
            found.Add(new BuffEvent(t, target, buff, caster > MaxEntity ? 0 : caster,
                duration > 24UL * 3600 * 1000 ? -1 : (long)duration, source, stack));
        }
        if (o != b.Length) return;
        output.AddRange(found);
    }

    /// <summary>target varint, count u8, count × effect u32; exact end.</summary>
    private static void BuffEnd(ReadOnlySpan<byte> b, long t, List<GameEvent> output)
    {
        var o = 0;
        if (!Wire.TryVarint(b, ref o, out var target) || !Wire.TryU8(b, ref o, out var n) || b.Length - o != n * 4) return;
        for (var k = 0; k < n; k++)
        {
            Wire.TryU32(b, ref o, out var buff);
            output.Add(new BuffEndEvent(t, target, buff));
        }
    }

    /// <summary>entity varint, u32, killer varint, killer server u16, killer name (u8 length + UTF-8), padding</summary>
    private static void Kill(ReadOnlySpan<byte> b, long t, List<GameEvent> output)
    {
        var o = 0;
        if (!Wire.TryVarint(b, ref o, out var entity) || !Wire.TryU32(b, ref o, out _)) return;
        if (entity == 0 || entity > MaxEntity) return;
        Wire.TryVarint(b, ref o, out var killer);
        string? name = null;
        if (killer != 0 && Wire.TryU16(b, ref o, out _) && Wire.TryU8(b, ref o, out var len) && len is > 0 and <= 36 &&
            o + len <= b.Length && Wire.TryName(b.Slice(o, len), out var n))
            name = n;
        output.Add(new KillEvent(t, entity, killer > MaxEntity ? 0 : killer, name));
    }
}
