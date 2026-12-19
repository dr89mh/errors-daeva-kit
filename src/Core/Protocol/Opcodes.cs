namespace CubeRadar.Core.Protocol;

/// <summary>The game frames the kit reads (DPS meter, raid announcer, cube radar and the kit itself). New ones go at the
/// end: the numbers must stay as they are.</summary>
public enum Frame : byte
{
    None, Zone, UserState, SelfInfo, PlayerInfo, Spawn, Cast, Hit, Dot, RemainHp, Kill, Buffs, Buff, BuffEnd,
    PartyHp, ForceHp, Pong, CombatPower,
    /// <summary>The game's counters (entries, tickets, energy): all of them / one changed. Read by the kit, not the meter.</summary>
    Counters, Counter,
    /// <summary>The raid announcer: an entity is gone or dead (<c>42 36</c>), an NPC entered or left combat (<c>21 8D</c>).</summary>
    Gone, Battle,
    /// <summary>The cube radar: the game's heartbeat, map load, teleport, objects (cubes) appearing, removed, being opened
    /// and opened, a position record of a targeted skill, players leaving the view and players' positions and moves.</summary>
    Heartbeat, MapLoad, Teleport, ObjectSpawn, ObjectRemoved, OpenStart, OpenDone, Target, PlayerRemoved,
    PlayerPosition, PlayerMove, PlayerMoveAlt, PlayerMoveVelocity,
    /// <summary>The character tracker: the pet collection (level and souls of every pet), sent at the log-in.</summary>
    Pets,
    /// <summary>The character tracker while playing: souls a pet gained (<c>0D 90</c>), a pet reaching a level
    /// (<c>14 90</c>) and the souls that level used up (<c>0E 90</c>).</summary>
    PetSouls, PetLevel, PetSoulsUsed,
    /// <summary>The character tracker: a page of a shop as you open it (<c>91 56</c>, the Black Cloud Merchant).</summary>
    Shop,
    /// <summary>The character tracker: Kinah gained today, Abyss points, the duty board, the supply boards.</summary>
    KinahToday, AbyssPoints, DutyBoard, Supply,
    /// <summary>The party list: the whole party (<c>00 92</c>), a member arrived (<c>22 92</c>) or changed (<c>0D 92</c>),
    /// left (<c>21 92</c>), a member's status every ~2 s (<c>1C 92</c>); the force: a member arrived (<c>1B 96</c>), joined
    /// (<c>0A 96</c>), left (<c>2D 96</c>, <c>22 96</c>), its status (<c>2C 96</c>) and the end of the force (<c>0C 96</c>).</summary>
    PartyList, PartyMember, PartyMemberInfo, PartyLeft, PartyStatus,
    ForceMember, ForceJoined, ForceLeft, ForcePartyLeft, ForceStatus, ForceEnded,
    /// <summary>The game changed the cooldowns of the user's own skills (<c>47 38</c>; the cooldown icons).</summary>
    Cooldowns,
    /// <summary>The uses ready of an own skill with several (<c>22 38</c>; the cooldown icons).</summary>
    Charges,
}

/// <summary>Opcode of every frame (wire bytes "04 38" = 0x0438), one table for all modules. Built in from
/// <c>src/Meter/opcodes.json</c>; a newer table (GitHub, or the user's own file) can replace it at run time, so a game
/// patch that only moves opcodes needs no new version of the kit.</summary>
public static class Op
{
    private static ushort[] _codes = new ushort[Enum.GetValues<Frame>().Length];
    private static Frame[] _kinds = new Frame[65536];

    static Op()
    {
        var map = OpcodeTable.Embedded();
        if (map is not null) Apply(map.Value.Opcodes, map.Value.Version, BuiltIn);
    }

    public const string BuiltIn = "built-in";

    /// <summary>Version of the table in use (yyyy-mm-dd…) and where it came from.</summary>
    public static string Version { get; private set; } = "";

    /// <summary><see cref="BuiltIn"/>, "GitHub" or the path of the user's own table.</summary>
    public static string Source { get; private set; } = "";

    /// <summary>A new table is in use (raised on the thread that applied it).</summary>
    public static event Action? Changed;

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

    /// <summary>Takes over the frames named in <paramref name="map"/> (the others keep their opcode; names this version
    /// does not know are skipped). Nothing changes when a value is not two hex bytes or two frames would share an
    /// opcode.</summary>
    public static bool Apply(IReadOnlyDictionary<string, string> map, string version, string source)
    {
        var codes = (ushort[])_codes.Clone();
        foreach (var (name, value) in map)
        {
            if (!Enum.TryParse<Frame>(name, ignoreCase: true, out var f) || f == Frame.None || !Enum.IsDefined(f)) continue;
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
        Changed?.Invoke();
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
