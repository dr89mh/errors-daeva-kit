using System.Reflection;
using System.Text.Json;

namespace DpsMeter.Meter;

/// <summary>Skill, NPC and zone names in English and German plus the heal skill families (from the aion2-dps-meter game
/// data, see tools/make_data.py). Names follow <see cref="L.Lang"/>.</summary>
public sealed class GameData
{
    private readonly Dictionary<string, Dictionary<uint, string>> _npcNames = new();
    private readonly Dictionary<string, Dictionary<uint, string>> _skillNames = new();
    private readonly Dictionary<string, Dictionary<uint, string>> _zoneNames = new();
    private readonly Dictionary<uint, (bool Boss, uint Dungeon, bool Dummy)> _npcFlags = new();
    private readonly HashSet<uint> _healFamilies = new();
    private readonly Dictionary<uint, int> _bossCount = new();
    private readonly Dictionary<uint, (string En, string De, MechanicKind Kind, string? TipEn, string? TipDe)> _mechanics = new();

    public static GameData Load()
    {
        var data = new GameData();
        foreach (var lang in L.Languages)
        {
            var npcs = data._npcNames[lang] = new Dictionary<uint, string>();
            using (var doc = Json($"data/npcs-{lang}.json"))
                foreach (var p in doc.RootElement.EnumerateObject())
                {
                    if (!uint.TryParse(p.Name, out var id)) continue;
                    npcs[id] = p.Value.GetProperty("n").GetString() ?? "";
                    if (lang == "en")
                        data._npcFlags[id] = (p.Value.TryGetProperty("b", out _),
                            p.Value.TryGetProperty("d", out var d) && d.TryGetUInt32(out var dungeon) ? dungeon : 0,
                            p.Value.TryGetProperty("x", out _));
                }
            data._skillNames[lang] = Names($"data/skills-{lang}.json");
            data._zoneNames[lang] = Names($"data/zones-{lang}.json");
        }
        using (var doc = Json("data/heals.json"))
            foreach (var e in doc.RootElement.EnumerateArray())
                if (e.TryGetUInt32(out var family)) data._healFamilies.Add(family);
        // bosses of a dungeon: distinct names (one boss has several codes for its levels); not for zones with many
        foreach (var g in data._npcFlags.Where(kv => kv.Value is { Boss: true, Dummy: false, Dungeon: > 0 })
                     .GroupBy(kv => kv.Value.Dungeon))
        {
            var names = g.Select(kv => data._npcNames["en"].GetValueOrDefault(kv.Key)).Where(n => n is { Length: > 0 }).Distinct().Count();
            if (names is > 0 and <= 6) data._bossCount[g.Key] = names;
        }
        using (var doc = Json("data/mechanics.json"))
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (!uint.TryParse(p.Name, out var id)) continue;
                var m = p.Value;
                var kind = m.TryGetProperty("kind", out var k) ? k.GetString() switch
                {
                    "avoid" => MechanicKind.Avoidable,
                    "group" => MechanicKind.Group,
                    "tank" => MechanicKind.Tank,
                    _ => MechanicKind.Other,
                } : MechanicKind.Other;
                string? tipEn = null, tipDe = null;
                if (m.TryGetProperty("tip", out var tip))
                {
                    tipEn = tip.TryGetProperty("en", out var te) ? te.GetString() : null;
                    tipDe = tip.TryGetProperty("de", out var td) ? td.GetString() : null;
                }
                data._mechanics[id] = (m.GetProperty("en").GetString() ?? "", m.GetProperty("de").GetString() ?? "", kind, tipEn, tipDe);
            }
        return data;
    }

    private static Dictionary<uint, string> Names(string resource)
    {
        var table = new Dictionary<uint, string>();
        using var doc = Json(resource);
        foreach (var p in doc.RootElement.EnumerateObject())
            if (uint.TryParse(p.Name, out var id) && p.Value.GetString() is { Length: > 0 } n)
                table[id] = n;
        return table;
    }

    private static JsonDocument Json(string name)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
                      ?? throw new InvalidOperationException(name + " missing");
        return JsonDocument.Parse(s);
    }

    public string? NpcName(uint code) => _npcNames[L.Lang].TryGetValue(code, out var n) && n.Length > 0 ? n : null;

    public bool IsBoss(uint code) => _npcFlags.TryGetValue(code, out var n) && n.Boss && !n.Dummy;

    public bool IsDummy(uint code) => _npcFlags.TryGetValue(code, out var n) && n.Dummy;

    public string? ZoneName(uint zone) => _zoneNames[L.Lang].TryGetValue(zone, out var n) ? n : zone switch
    {
        // not in the dungeon table; ids from own recordings (Raid Announcer)
        600082 => "Ludra",
        600083 => L.T("Ludra (Hard)", "Ludra (Schwer)"),
        200003 => L.T("Nightmare", "Albtraum"),
        _ => null,
    };

    /// <summary>Dungeons, raids and other instances (the open world has 4-digit zone ids).</summary>
    public static bool IsInstance(uint zone) => zone >= 100_000;

    /// <summary>The active skills of a class (11..19) with an English name: their families (13060000), skill numbers 1 to
    /// 69 (70 and up are passives).</summary>
    public IReadOnlyList<(uint Family, string Name)> ClassSkills(int cls) =>
        _skillNames["en"].Where(kv => kv.Key / 1_000_000 == cls && kv.Key % 10_000 == 0 && kv.Key / 10_000 % 100 is >= 1 and < 70 &&
                                      kv.Value.Length > 0)
            .OrderBy(kv => kv.Key).Select(kv => (kv.Key, kv.Value)).ToList();

    /// <summary>Name of a skill code: the code itself, its family (class skills: last four digits cleared), then the
    /// variant's base (last digit cleared).</summary>
    public string? SkillName(uint code)
    {
        var table = _skillNames[L.Lang];
        if (table.TryGetValue(code, out var n)) return n;
        // theostones come as 7 digits (3000017), the table has them with a level digit added (30000171)
        if (Skills.IsTheostone(code))
            for (var level = 0u; level <= 9; level++)
                if (table.TryGetValue(code * 10 + level, out n) || _skillNames["en"].TryGetValue(code * 10 + level, out n))
                    return n;
        var family = Skills.Family(code);
        if (family != code && table.TryGetValue(family, out n)) return n;
        if (code % 10 != 0 && table.TryGetValue(code - code % 10, out n)) return n;
        if (L.Lang != "en") return _skillNames["en"].TryGetValue(code, out n) ? n : null;
        return null;
    }

    /// <summary>Number of bosses of a dungeon or raid (0: not known).</summary>
    public int BossCount(uint zone) => _bossCount.GetValueOrDefault(zone);

    /// <summary>A known boss mechanic (name, whether one can dodge it, a tip), from <c>data/mechanics.json</c>.</summary>
    public Mechanic? Mechanic(uint skill) => _mechanics.TryGetValue(skill, out var m)
        ? new Mechanic(L.Lang == "de" ? m.De : m.En, m.Kind, L.Lang == "de" ? m.TipDe ?? m.TipEn : m.TipEn)
        : null;

    public bool IsHeal(uint skill) => Skills.IsClassSkill(skill) && _healFamilies.Contains(Skills.Family(skill));
}

public enum MechanicKind { Other, Avoidable, Group, Tank }

public sealed record Mechanic(string Name, MechanicKind Kind, string? Tip)
{
    public bool Avoidable => Kind == MechanicKind.Avoidable;
}

/// <summary>What a skill code says (HamMeter docs/protocol.md §7).</summary>
public static class Skills
{
    /// <summary>Player class skills: 8 digits, the first two are the class (10 = Elementalist spirit).</summary>
    public static bool IsClassSkill(uint code) => code is >= 10_000_000 and <= 19_999_999;

    /// <summary>Theostones: usable by every class, the class must come from the actor. On the wire they have 7 digits;
    /// the game data lists them with an eighth (level) digit.</summary>
    public static bool IsTheostone(uint code) => code is >= 3_000_000 and <= 3_099_999;

    /// <summary>Pet / summon skills.</summary>
    public static bool IsPetSkill(uint code) => code is >= 100_000 and <= 199_999;

    /// <summary>NPC skills are 7 digits (theostones excepted).</summary>
    public static bool IsNpcSkill(uint code) => code is >= 1_000_000 and <= 9_999_999 && !IsTheostone(code);

    /// <summary>A skill only players (or their summons) use.</summary>
    public static bool IsPlayerSkill(uint code) => IsClassSkill(code) || IsTheostone(code) || IsPetSkill(code);

    /// <summary>Class skills group by family: the last four digits carry level / specialisation.</summary>
    public static uint Family(uint code) => IsClassSkill(code) ? code - code % 10_000 : code;

    /// <summary>Class id from a class skill (10..19), 0 for anything else. Mob skills hidden in the range (xx00xxxx with a
    /// zero skill number) map to nothing.</summary>
    public static int ClassOf(uint code) =>
        IsClassSkill(code) && code / 10_000 % 100 != 0 ? (int)(code / 1_000_000) : 0;

    /// <summary>Elementalist spirit links (1699xxxx, 1677xxxx) use the damage opcode but are not damage.</summary>
    public static bool IsSpiritLink(uint code) => code is >= 16_990_000 and <= 16_999_999 or >= 16_770_000 and <= 16_779_999;
}

/// <summary>
/// Class effects of season 2 whose ids sit in the basic attack's range (13000002x): no skill list names them, and the
/// meter took them for hidden monster skills. Known so far: the Assassin's Bloodlust and Insignia (16.12.26), counted
/// only on the player who has them (before season 2, 130000011 was a mark on the enemy).
/// </summary>
public static class ClassEffects
{
    public static bool Known(uint buff) => Name(buff) is not null;

    public static string? Name(uint buff) => buff switch
    {
        AmbushTracker.IntentBuff => "Bloodlust",
        AmbushTracker.InsigniaBuff => "Insignia",
        _ => null,
    };

    /// <summary>The skill whose icon the effect shows: Ambush for Bloodlust, Insignia Explosion for Insignia.</summary>
    public static uint? IconSkill(uint buff) => buff switch
    {
        AmbushTracker.IntentBuff => AmbushTracker.AmbushFamily * 10_000,
        AmbushTracker.InsigniaBuff => AmbushTracker.ExplosionFamily * 10_000,
        _ => null,
    };

    /// <summary>An effect a cast uses up without an end frame: Insignia Explosion takes all Insignia.</summary>
    public static uint? UsedUpBy(uint skill, bool auto) =>
        !auto && skill / 10_000 == AmbushTracker.ExplosionFamily ? AmbushTracker.InsigniaBuff : null;
}
