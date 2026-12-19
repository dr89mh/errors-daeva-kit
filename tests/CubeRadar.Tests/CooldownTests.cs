using CubeRadar.Core.Protocol;
using DpsMeter.Meter;
using DpsMeter.Protocol;

namespace CubeRadar.Tests;

/// <summary>The cooldown icons: the cooldowns and uses the game sends with the own casts (<c>02 38</c>), the cooldown
/// frames (<c>47 38</c>) and the charge frames (<c>22 38</c>) (<see cref="SkillTimer"/>, <see cref="CooldownTracker"/>).
/// Frames and times from the Ketu raid of 17.12.26 (season 2, Assassin).</summary>
public class CooldownTests
{
    private const uint Self = 341;
    private const uint Ambush = 13060150, Shadowstrike = 13070230, HeartGore = 13352450, Evasion = 13080040;

    private static CooldownTracker Tracker()
    {
        var t = new CooldownTracker();
        t.OnEvent(new SelfEvent(0, Self));
        t.OnEvent(new PlayerEvent(0, Self, "Me", PlayerFaction.Elyos));
        return t;
    }

    private static CastEvent Decode(string hex, long t = 0)
    {
        var events = new List<GameEvent>();
        CombatDecoder.Decode(Op.Cast, Convert.FromHexString(hex), t, events);
        return Assert.IsType<CastEvent>(Assert.Single(events));
    }

    private static CastEvent Cast(long t, uint skill, uint cd = 0, int charges = -1, uint recharge = 0) =>
        new(t, Self, skill, 0) { Kind = 2, CooldownMs = cd, Charges = charges, RechargeMs = recharge, Full = true };

    [Fact]
    public void Reads_the_cooldown_fields_of_a_cast()
    {
        // Shadowstrike: a cooldown of 14,750 ms
        var c = Decode("D50200966FC7004602CDC405B2C79CC2D72B92C75C44CC47004030479E8801019E73");
        Assert.Equal((Self, Shadowstrike, (byte)2), (c.Actor, c.Skill, c.Kind));
        Assert.True(c.Full);
        Assert.Equal((14_750u, -1, 0u), (c.CooldownMs, c.Charges, c.RechargeMs));
        // Ambush from all three uses: two left, the next back in 11,050 ms
        c = Decode("D5020C3648C700A702CDC405E229B942E2B591C7EF6BCD4700403047D69F01010002AA56");
        Assert.Equal((Ambush, 0u, 2, 11_050u), (c.Skill, c.CooldownMs, c.Charges, c.RechargeMs));
        // Ambush, the last use: no charges field, the next back in 4,700 ms
        c = Decode("D502083648C700CB02CDC405BBA0C14241168FC7AADACB4700413047EE97010100DC24");
        Assert.Equal((-1, 4_700u), (c.Charges, c.RechargeMs));
        // a frame that does not read to its end keeps the old fields and says so
        c = Decode("D50200966FC7004602CDC405B2C79CC2D72B92C75C44CC47004030479E880101");
        Assert.Equal((Shadowstrike, false, 0u), (c.Skill, c.Full, c.CooldownMs));
    }

    [Fact]
    public void Reads_the_charge_and_cooldown_frames()
    {
        Assert.True(Charges.TryRead(Convert.FromHexString("033648C700018662"), out var c));
        Assert.Equal(new SkillCharges(Ambush, 1, 12_550), c);
        Assert.True(Charges.TryRead(Convert.FromHexString("0102BECB0005"), out c));
        Assert.Equal(new SkillCharges(HeartGore, 5, -1), c);
        Assert.True(Charges.TryRead(Convert.FromHexString("02E895C700A63A"), out c)); // no use ready: no count
        Assert.Equal(new SkillCharges(Evasion, 0, 7_462), c);
        Assert.False(Charges.TryRead(Convert.FromHexString("0102BECB000500"), out _));
        // 47 38 with Shadowstrike 12,250 ms left
        Assert.True(Cooldowns.TryRead([0x01, 0xB0, 0x6E, 0xC7, 0x00, 0xDA, 0x5F], out var list));
        Assert.Equal(new SkillCooldown(13070000, 12_250), Assert.Single(list));
    }

    [Fact]
    public void A_cooldown_runs_from_the_cast_and_follows_the_cooldown_frames()
    {
        var t = Tracker();
        Assert.Equal(new CooldownState(1, 1, 0, 0, false), t.View(13070000, 0));
        t.OnEvent(Cast(54_300, Shadowstrike, cd: 14_750));
        Assert.Equal(new CooldownState(0, 1, 14_750, 14_750, true), t.View(13070000, 54_300));
        Assert.Equal(10_750, t.View(13070000, 58_300).RemainMs);
        t.OnCooldowns([new SkillCooldown(13070000, 8_650)], 58_401); // a hit took time off
        Assert.Equal(8_650, t.View(13070000, 58_401).RemainMs);
        Assert.True(t.View(13070000, 67_051).Full);
        t.OnEvent(Cast(70_000, Shadowstrike, cd: 16_750)); // the cooldown buff ran out: longer again
        t.OnCooldowns([new SkillCooldown(13070000, 0)], 72_000); // reset
        Assert.Equal(new CooldownState(1, 1, 0, 16_750, true), t.View(13070000, 72_000));
    }

    [Fact]
    public void Charges_follow_the_game_and_come_back_one_after_the_other()
    {
        var t = Tracker();
        // the kit started while a use was recharging: the first recharge is not a full one
        t.OnEvent(Cast(1_948, Ambush, recharge: 4_700));
        Assert.Equal(new CooldownState(0, 3, 4_700, 4_700, true), t.View(13060000, 1_948));
        t.OnCharges(new SkillCharges(Ambush, 1, 12_550), 6_648);
        Assert.Equal(new CooldownState(1, 3, 12_550, 12_550, true), t.View(13060000, 6_648));
        t.OnCharges(new SkillCharges(Ambush, 3, -1), 44_298);
        Assert.True(t.View(13060000, 44_298).Full);
        // from all three: the recharge starts at its full length (shorter now, a cooldown buff)
        t.OnEvent(Cast(61_253, Ambush, charges: 2, recharge: 11_050));
        t.OnEvent(Cast(67_752, Ambush, charges: 1, recharge: 4_550));
        Assert.Equal(new CooldownState(1, 3, 4_550, 11_050, true), t.View(13060000, 67_752));
        // without frames the uses come back one recharge after the other
        Assert.Equal(new CooldownState(2, 3, 11_050, 11_050, true), t.View(13060000, 72_302));
        Assert.True(t.View(13060000, 83_352).Full);
    }

    [Fact]
    public void The_uses_come_from_the_game_when_all_are_there()
    {
        var t = Tracker();
        Assert.Equal(1, t.View(13080000, 0).Uses); // not known yet
        t.OnCharges(new SkillCharges(Evasion, 2, -1), 8_298); // sent when entering the zone
        Assert.Equal(new CooldownState(2, 2, 0, 0, true), t.View(13080000, 8_298));
        t.OnEvent(Cast(92_249, Evasion, charges: 1, recharge: 8_350));
        Assert.Equal(new CooldownState(1, 2, 8_350, 8_350, true), t.View(13080000, 92_249));
        // Heart Gore: five uses; a frame with the base code (no specializations) does not take two away
        t.OnEvent(Cast(3_901, HeartGore, charges: 4, recharge: 4_150));
        Assert.Equal(5, t.View(13350000, 3_901).Uses);
        t.OnCharges(new SkillCharges(13350000, 3, -1), 331_093);
        Assert.Equal(new CooldownState(5, 5, 0, 4_150, true), t.View(13350000, 331_093));
        Assert.Equal(HeartGore, t.CodeOf(13350000));
    }

    [Fact]
    public void Other_specializations_forget_the_uses()
    {
        var t = Tracker();
        t.OnCharges(new SkillCharges(Ambush, 3, -1), 0);
        Assert.Equal(3, t.View(13060000, 0).Uses);
        t.OnEvent(Cast(10_000, 13060120, cd: 9_000)); // specializations 1 and 2: one use, a plain cooldown
        Assert.Equal(new CooldownState(0, 1, 9_000, 9_000, true), t.View(13060000, 10_000));
    }

    [Fact]
    public void Short_cooldowns_others_casts_and_items_are_left_out()
    {
        var t = Tracker();
        t.OnEvent(Cast(1_000, 13000100, cd: 500)); // Dodge
        Assert.True(t.View(13000100, 1_100).Full);
        t.OnEvent(new CastEvent(2_000, 999, Shadowstrike, 0) { CooldownMs = 14_750, Full = true }); // somebody else
        t.OnEvent(Cast(2_000, 13070020)); // a chain's next hit: no cooldown fields
        t.OnEvent(Cast(2_000, 2010100, cd: 30_000)); // a potion
        Assert.Equal(new CooldownState(1, 1, 0, 0, false), t.View(13070000, 2_000));
        Assert.DoesNotContain(t.Seen(), s => s.Code == 2010100);
        Assert.Equal(13, t.Class);
    }

    [Fact]
    public void Remembers_the_skills_between_kit_starts()
    {
        var t = Tracker();
        t.OnEvent(Cast(61_253, Ambush, charges: 2, recharge: 11_050));
        t.OnEvent(Cast(54_300, Shadowstrike, cd: 14_750));
        var file = Path.Combine(Path.GetTempPath(), $"cd-{Guid.NewGuid():N}.json");
        try
        {
            Assert.True(t.TakeSeenChanged());
            t.SaveSeen(file);
            var again = new CooldownTracker();
            again.LoadSeen(file);
            Assert.Equal(new CooldownState(3, 3, 0, 11_050, false), again.View(13060000, 0));
            Assert.Equal(Ambush, again.CodeOf(13060000));
            var seen = again.Seen().Single(s => s.Code == Shadowstrike);
            Assert.Equal(("Me", 13, 1, 14_750L, 1), (seen.Character, seen.Class, seen.Uses, seen.CooldownMs, seen.Casts));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void Specializations_give_the_uses_before_the_game_does()
    {
        Assert.Equal([1, 5], CooldownPresets.Specs(Ambush));
        Assert.Equal(3, CooldownPresets.UsesOf(Ambush));
        Assert.Equal(1, CooldownPresets.UsesOf(13060120));
        Assert.Equal(5, CooldownPresets.UsesOf(HeartGore));
        Assert.Equal(2, CooldownPresets.UsesOf(13050240)); // Flash Slice, specialization 4
        Assert.Empty(CooldownPresets.Specs(13000100));
    }
}
