using System.Text.Json;
using CubeRadar.Core.Protocol;
using DpsMeter.Protocol;

namespace DpsMeter.Meter;

/// <summary>One skill's cooldown as the game sends it: the skill (its base code, e.g. 13130000) and the time left.</summary>
public readonly record struct SkillCooldown(uint Skill, long RemainMs);

/// <summary>
/// <c>47 38</c>: the game changed the cooldowns of the user's own skills (a skill that cuts cooldowns, a hit that takes a
/// second off one): count u8, then per skill its base code u32 and the time left in ms (varint). Worked out on the raid
/// recording of 14.12.26: Insignia Explosion 2,900 → 1,600 → 200 ms while Quick Slice takes 1 s off per hit, and a frame
/// with Shadowstrike, Insignia Explosion, Savage Fang, Triniel's Dagger, Illusive Clone and Swift Contract at once.
/// The cooldown a cast starts comes with the cast itself (<see cref="CastEvent.CooldownMs"/>); this frame only changes it.
/// </summary>
public static class Cooldowns
{
    public static bool TryRead(ReadOnlySpan<byte> b, out List<SkillCooldown> list)
    {
        list = [];
        var o = 0;
        if (!Wire.TryU8(b, ref o, out var n) || n is < 1 or > 64) return false;
        for (var k = 0; k < n; k++)
        {
            if (!Wire.TryU32(b, ref o, out var skill) || skill is < 10_000_000 or > 99_999_999 ||
                !Wire.TryVarint(b, ref o, out var ms) || ms > 3_600_000) return false;
            list.Add(new SkillCooldown(skill, ms));
        }
        return o == b.Length;
    }
}

/// <summary>One skill's charges as the game sends them: the uses ready now and the time until the next comes back (-1:
/// none is coming back, all are there).</summary>
public readonly record struct SkillCharges(uint Skill, int Count, long RemainMs);

/// <summary>
/// <c>22 38</c>: the charges of one of the user's own skills with several uses ("consecutive uses", Ambush, Heart Gore,
/// Evasion Stance): flags u8 (below 4), the cast code u32, [the uses ready u8 if flags &amp; 1, else none], [the time until
/// the next use comes back, ms varint, if flags &amp; 2, else all are there]. Sent when a use comes back, when a recharge
/// is shortened and when a skill resets its uses. Worked out on the Ketu recording of 17.12.26: Ambush 1 → 2 → 3 every
/// 12,550 ms, then "3, none coming"; Heart Gore 1 → 5 every 4,150 ms.
/// </summary>
public static class Charges
{
    public static bool TryRead(ReadOnlySpan<byte> b, out SkillCharges charges)
    {
        charges = default;
        var o = 0;
        if (!Wire.TryU8(b, ref o, out var flags) || flags >= 4 || !Wire.TryU32(b, ref o, out var skill) ||
            skill is < 10_000_000 or > 99_999_999) return false;
        var count = 0;
        if ((flags & 1) != 0)
        {
            if (!Wire.TryU8(b, ref o, out var c)) return false;
            count = c;
        }
        long remain = -1;
        if ((flags & 2) != 0)
        {
            if (!Wire.TryVarint(b, ref o, out var ms) || ms > 3_600_000) return false;
            remain = ms;
        }
        if (o != b.Length) return false;
        charges = new SkillCharges(skill, count, remain);
        return true;
    }
}

/// <summary>A skill's cooldown icon at one moment.</summary>
/// <param name="Charges">Uses ready now.</param>
/// <param name="Uses">Uses at most ("consecutive uses"; 1 for most skills).</param>
/// <param name="RemainMs">Until the next use comes back (0 when all are there).</param>
/// <param name="CooldownMs">One cooldown, or for a skill with several uses the time one takes to come back (0: not
/// known).</param>
/// <param name="Known">The game said how the skill stands since the kit started (else: ready, as far as the kit knows).</param>
public readonly record struct CooldownState(int Charges, int Uses, long RemainMs, long CooldownMs, bool Known)
{
    public bool Full => Charges >= Uses;
}

/// <summary>
/// One own skill, as the game reports it: the cast says the cooldown it starts (after the character's cooldown reduction,
/// and with a buff that cuts cooldowns the shorter one) or, for a skill with several uses, the uses left and the time until
/// the next one comes back; <c>47 38</c> and <c>22 38</c> say when something changes that. Between the frames the uses come
/// back one after the other, each after one recharge. Not thread-safe: <see cref="CooldownTracker"/> locks.
/// </summary>
public sealed class SkillTimer
{
    /// <summary>A cooldown under this is none worth showing (Dodge, a chain skill pressed again and again).</summary>
    public const long Shortest = 1_500;

    /// <summary>The cast code (with the specializations) the game reported last.</summary>
    public uint Code { get; private set; }

    /// <summary>The skill has several uses (the game sends charges for it).</summary>
    public bool Charged { get; private set; }

    /// <summary>Uses at most: 1, or what the game showed (the uses when it says all are there).</summary>
    public int Uses { get; private set; } = 1;

    /// <summary>One cooldown or one use's recharge (0: not known).</summary>
    public long CooldownMs { get; private set; }

    public bool Known { get; private set; }

    private int _charges = 1;
    /// <summary>When the cooldown ends or the next use comes back (0: none is coming).</summary>
    private long _end;

    public SkillTimer(uint code, int uses)
    {
        Code = code;
        Uses = Math.Clamp(uses, 1, 9);
        _charges = Uses;
    }

    /// <summary>The base code (no specializations) of a skill the game reported with them: says nothing about the
    /// specializations (seen once in a charge frame of Heart Gore).</summary>
    private bool Vague(uint code) => code % 10_000 == 0 && Code % 10_000 != 0;

    /// <summary>Other specializations (the last digit is the cast's step, not one): the uses are not known any more (the
    /// timer keeps running).</summary>
    private void Recode(uint code, int uses)
    {
        if (code == 0 || Vague(code) || code / 10 == Code / 10) return;
        Code = code;
        Uses = Math.Clamp(uses, 1, 9);
        _charges = Math.Min(_charges, Uses);
    }

    private void Advance(long now)
    {
        while (_end > 0 && _end <= now)
        {
            if (_charges < Uses) _charges++;
            _end = Charged && _charges < Uses && CooldownMs > 0 ? _end + CooldownMs : 0;
        }
    }

    /// <summary>An own cast with the cooldown fields read (<see cref="CastEvent.Full"/>). Casts without a cooldown (a
    /// chain's next hit, a skill without one) change nothing.</summary>
    public void Cast(long t, uint code, int usesIfNew, long cooldownMs, int charges, long rechargeMs)
    {
        if (charges >= 0 || rechargeMs > 0)
        {
            Advance(t);
            Recode(code, usesIfNew);
            var wasFull = Known && _charges >= Uses;
            Charged = true;
            _charges = Math.Max(0, charges);
            Uses = Math.Max(Uses, _charges + 1);
            _end = rechargeMs > 0 ? t + rechargeMs : 0;
            // from all uses there the recharge just started: its full length (the kit may start in the middle of one)
            if (rechargeMs > 0 && (wasFull || CooldownMs == 0)) CooldownMs = rechargeMs;
            Known = true;
            return;
        }
        if (cooldownMs <= 0) return;
        Recode(code, 1);
        Charged = false;
        Uses = 1;
        _charges = 0;
        _end = t + cooldownMs;
        CooldownMs = cooldownMs;
        Known = true;
    }

    /// <summary><c>22 38</c>: the uses ready and the time until the next one (-1: all are there).</summary>
    public void Charge(long t, uint code, int usesIfNew, int count, long remainMs)
    {
        Advance(t);
        var vague = Vague(code);
        Recode(code, usesIfNew);
        var before = Known ? _charges : -1;
        Charged = true;
        _charges = Math.Max(0, count);
        if (remainMs < 0)
        {
            // all there: that is the number of uses
            if (_charges > 0) Uses = vague ? Math.Max(Uses, _charges) : _charges;
            _charges = Math.Max(_charges, Uses);
            _end = 0;
        }
        else
        {
            Uses = Math.Max(Uses, _charges + 1);
            _end = t + remainMs;
            // a use came back and the next one started: one recharge
            if (count > before && before >= 0 || CooldownMs == 0 || remainMs > CooldownMs) CooldownMs = remainMs;
        }
        Known = true;
    }

    /// <summary><c>47 38</c>: the cooldown has this much left (0: it is over).</summary>
    public void Server(long t, long remainMs)
    {
        Advance(t);
        if (remainMs <= 0)
        {
            if (Charged) return; // the uses come with 22 38
            _charges = Uses;
            _end = 0;
            Known = true;
            return;
        }
        if (!Charged) _charges = 0;
        _end = t + remainMs;
        if (remainMs > CooldownMs) CooldownMs = remainMs;
        Known = true;
    }

    public CooldownState View(long now)
    {
        Advance(now);
        if (!Known || CooldownMs is > 0 and < Shortest) return new CooldownState(Uses, Uses, 0, CooldownMs, Known);
        var remain = _charges < Uses && _end > now ? _end - now : 0;
        return new CooldownState(_charges, Uses, remain, CooldownMs, true);
    }
}

/// <summary>A skill as the kit saw it for one character, kept between kit starts (<c>cooldowns-seen.json</c>): for the
/// list of skills to pick and for the uses an icon shows before the skill is used. Per cast code (the specializations
/// picked are in its last four digits and change the cooldown and the uses).</summary>
public sealed class SeenCooldown
{
    public string Character { get; set; } = "";
    public int Class { get; set; }
    /// <summary>The skill family (e.g. Ambush 13060000).</summary>
    public uint Family { get; set; }
    /// <summary>The cast code with the specializations (e.g. Ambush 13060150 = specializations 1 and 5).</summary>
    public uint Code { get; set; }
    public int Uses { get; set; } = 1;
    /// <summary>The last cooldown (or one use's recharge) the game started.</summary>
    public long CooldownMs { get; set; }
    public int Casts { get; set; }
    /// <summary>When it was used last (Unix ms; the capture clock).</summary>
    public long LastMs { get; set; }

    public SeenCooldown Copy() => (SeenCooldown)MemberwiseClone();
}

/// <summary>
/// The cooldowns of every own skill used since the kit started, for the cooldown icons: the uses left and the time until
/// the next comes back (<see cref="SkillTimer"/>), as the game sends them. Only reads what the game sends about the own
/// character; it never presses anything. Thread-safe: fed on the capture thread, read on the UI thread.
/// </summary>
public sealed class CooldownTracker
{
    private readonly object _gate = new();
    private readonly Dictionary<uint, SkillTimer> _timers = new();
    private readonly Dictionary<(string Character, uint Code), SeenCooldown> _seen = new();
    private uint _self;
    private string _name = "";
    private int _class;
    private int _castClass;
    private long _lastCast;
    private bool _seenChanged;

    /// <summary>The frames the tracker needs from <see cref="CombatDecoder"/> (the cooldown and charge frames go to
    /// <see cref="OnCooldowns"/> and <see cref="OnCharges"/>).</summary>
    public static bool Wants(Frame kind) => kind is Frame.SelfInfo or Frame.UserState or Frame.Cast;

    /// <summary>The family of an own skill: the code with the last four digits cleared (Ambush 13060150 → 13060000). Codes
    /// with skill number 0 (Dodge 13000100) are their own family.</summary>
    public static uint FamilyOf(uint code) => code / 10_000 % 100 == 0 ? code - code % 10 : code - code % 10_000;

    /// <summary>A class skill (not an item, a potion or a scroll).</summary>
    public static bool IsClassSkill(uint code) => code is >= 11_000_000 and < 20_000_000;

    /// <summary>The class played (from the character record, else from the own skills), 0 while not known.</summary>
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

    public void OnEvent(GameEvent e)
    {
        lock (_gate)
            switch (e)
            {
                case SelfEvent s:
                    if (s.Entity != _self) _castClass = 0;
                    _self = s.Entity;
                    break;
                case PlayerEvent p when p.Entity == _self && _self != 0:
                    if (p.Name.Length > 0 && p.Name != _name)
                    {
                        if (_name.Length == 0) Adopt(p.Name);
                        _name = p.Name;
                    }
                    if (ClassInfo.FromRecord(p.PcId, p.Faction) is > 0 and var k) _class = k;
                    break;
                case CastEvent c when c.Actor == _self && _self != 0:
                    _lastCast = c.TimeMs;
                    if (Skills.ClassOf(c.Skill) is > 10 and var ck) _castClass = ck;
                    if (c.Full && IsClassSkill(c.Skill) && (c.CooldownMs > 0 || c.Charges >= 0 || c.RechargeMs > 0))
                    {
                        var family = FamilyOf(c.Skill);
                        var timer = Timer(family, c.Skill);
                        timer.Cast(c.TimeMs, c.Skill, UsesOf(c.Skill), c.CooldownMs, c.Charges, c.RechargeMs);
                        Store(family, timer, c.TimeMs, cast: true);
                    }
                    break;
            }
    }

    /// <summary><c>47 38</c>: the game changed the cooldowns of own skills.</summary>
    public void OnCooldowns(IReadOnlyList<SkillCooldown> list, long timeMs)
    {
        lock (_gate)
            foreach (var cd in list)
            {
                if (!IsClassSkill(cd.Skill)) continue;
                var family = FamilyOf(cd.Skill);
                var timer = Timer(family, 0);
                timer.Server(timeMs, cd.RemainMs);
                Store(family, timer, timeMs, cast: false);
            }
    }

    /// <summary><c>22 38</c>: the charges of an own skill.</summary>
    public void OnCharges(SkillCharges c, long timeMs)
    {
        lock (_gate)
        {
            if (!IsClassSkill(c.Skill)) return;
            var family = FamilyOf(c.Skill);
            var timer = Timer(family, c.Skill);
            timer.Charge(timeMs, c.Skill, UsesOf(c.Skill), c.Count, c.RemainMs);
            Store(family, timer, timeMs, cast: false);
        }
    }

    private SkillTimer Timer(uint family, uint code)
    {
        if (_timers.TryGetValue(family, out var t)) return t;
        return _timers[family] = new SkillTimer(code, code == 0 ? 1 : UsesOf(code));
    }

    /// <summary>The uses of a cast code until the game shows them: what this character had with it, else another
    /// character's, else what the kit knows of the specializations, else one.</summary>
    private int UsesOf(uint code) =>
        _seen.GetValueOrDefault((_name, code))?.Uses ??
        _seen.Values.Where(s => s.Code == code).MaxBy(s => s.LastMs)?.Uses ??
        CooldownPresets.UsesOf(code);

    /// <summary>The character's name came (the kit started in the middle of a session): what was seen before it is this
    /// character's.</summary>
    private void Adopt(string name)
    {
        foreach (var (key, s) in _seen.Where(kv => kv.Key.Character.Length == 0).ToList())
        {
            _seen.Remove(key);
            var named = (name, key.Code);
            if (_seen.TryGetValue(named, out var had) && had.LastMs > s.LastMs)
            {
                had.Casts += s.Casts;
                continue;
            }
            s.Character = name;
            if (had is not null) s.Casts += had.Casts;
            _seen[named] = s;
        }
    }

    private void Store(uint family, SkillTimer timer, long t, bool cast)
    {
        if (timer.Code == 0) return; // a cooldown frame before any cast: nothing to keep
        var key = (_name, timer.Code);
        if (!_seen.TryGetValue(key, out var s))
            _seen[key] = s = new SeenCooldown { Character = _name, Family = family, Code = timer.Code };
        s.Class = Skills.ClassOf(timer.Code) is > 10 and var k ? k : _class;
        s.Uses = timer.Uses;
        if (timer.CooldownMs > 0) s.CooldownMs = timer.CooldownMs;
        if (cast)
        {
            s.Casts++;
            s.LastMs = t;
        }
        _seenChanged = true;
    }

    /// <summary>One skill now (a skill not used since the kit started: ready, with the uses seen before).</summary>
    public CooldownState View(uint family, long now)
    {
        lock (_gate)
        {
            if (_timers.TryGetValue(family, out var t)) return t.View(now);
            var seen = SeenOf(family);
            var uses = seen?.Uses ?? CooldownPresets.UsesOf(family);
            return new CooldownState(uses, uses, 0, seen?.CooldownMs ?? 0, false);
        }
    }

    /// <summary>What was seen last of a family (this character's first).</summary>
    private SeenCooldown? SeenOf(uint family) =>
        _seen.Values.Where(s => s.Family == family)
            .OrderByDescending(s => s.Character == _name).ThenByDescending(s => s.LastMs).FirstOrDefault();

    /// <summary>The cast code reported last of a family (0: none since the kit started; then the one seen before).</summary>
    public uint CodeOf(uint family)
    {
        lock (_gate) return _timers.TryGetValue(family, out var t) && t.Code != 0 ? t.Code : SeenOf(family)?.Code ?? 0;
    }

    /// <summary>A copy of every skill seen, of every class.</summary>
    public IReadOnlyList<SeenCooldown> Seen()
    {
        lock (_gate) return _seen.Values.Select(s => s.Copy()).ToList();
    }

    /// <summary>Skills seen before this kit start (from the file).</summary>
    public void RememberSeen(IEnumerable<SeenCooldown> old)
    {
        lock (_gate)
            foreach (var o in old)
                if (o.Code != 0 && o.Uses > 0)
                    _seen.TryAdd((o.Character, o.Code), o.Copy());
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
            if (File.Exists(path) && JsonSerializer.Deserialize<List<SeenCooldown>>(File.ReadAllText(path), Json) is { } list) RememberSeen(list);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // a broken file: the skills are seen again while playing
        }
    }

    public void SaveSeen(string path)
    {
        var list = Seen().OrderBy(s => s.Class).ThenBy(s => s.Code).ThenBy(s => s.Character).ToList();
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

/// <summary>
/// The skills with more than one use ("consecutive uses", charges): the base and what a specialization adds. The last four
/// digits of a cast code are the specializations picked (Ambush 13060150: 1 and 5; the last digit is the cast's step).
/// Only for the icon before the skill is first used (the game sends the uses from then on); only what is known for sure is
/// in here (the Assassin, season 2; not Evasion Stance: the game gave it two uses with specialization 4 alone).
/// </summary>
public static class CooldownPresets
{
    private static readonly Dictionary<uint, (int Base, Dictionary<int, int> BySpec)> Table = new()
    {
        [13060000] = (1, new() { [5] = 2 }), // Ambush: specialization 5 "+2 consecutive uses"
        [13050000] = (1, new() { [4] = 1 }), // Flash Slice: 4 "+1 consecutive use"
        [13350000] = (3, new() { [5] = 2 }), // Heart Gore: three in a row, 5 "+2 consecutive uses"
    };

    /// <summary>The specializations of a cast code (13060150 → 1, 5).</summary>
    public static IEnumerable<int> Specs(uint code)
    {
        if (code / 10_000 % 100 == 0) yield break;
        var digits = code % 10_000 / 10;
        foreach (var d in new[] { digits / 100, digits / 10 % 10, digits % 10 })
            if (d > 0) yield return (int)d;
    }

    /// <summary>The uses of a skill with these specializations (1 for skills the kit knows nothing about).</summary>
    public static int UsesOf(uint code)
    {
        if (!Table.TryGetValue(CooldownTracker.FamilyOf(code), out var p)) return 1;
        return p.Base + Specs(code).Sum(s => p.BySpec.GetValueOrDefault(s));
    }

    /// <summary>The kit knows the uses of this family (the settings say "auto" for it).</summary>
    public static bool Knows(uint family) => Table.ContainsKey(family);
}
