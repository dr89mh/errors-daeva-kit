using CubeRadar.Core.Protocol;

namespace DpsMeter.Meter;

/// <summary>One skill's cooldown as the game sends it: the skill (its base code, e.g. 13130000) and the time left.</summary>
public readonly record struct SkillCooldown(uint Skill, long RemainMs);

/// <summary>
/// <c>47 38</c>: the game changed the cooldowns of the user's own skills (a skill that cuts cooldowns, a hit that takes a
/// second off one): count u8, then per skill its base code u32 and the time left in ms (varint). Worked out on the raid
/// recording of 14.12.26: Insignia Explosion 2,900 → 1,600 → 200 ms while Quick Slice takes 1 s off per hit, and a frame
/// with Shadowstrike, Insignia Explosion, Savage Fang, Triniel's Dagger, Illusive Clone and Swift Contract at once.
/// The game sends it only when something changes a cooldown; a plain cast it leaves to the client.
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
