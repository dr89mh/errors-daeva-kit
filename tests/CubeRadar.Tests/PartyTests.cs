using System.Buffers.Binary;
using CubeRadar.Core.Protocol;
using DaevaKit.Kit;

namespace CubeRadar.Tests;

/// <summary>The party list: the game's group frames (real frames of a raid on 10.12. and a Nightmare run on 14.10., the
/// names and id strings replaced) and who the tracker shows.</summary>
public class PartyTests
{
    private const string RosterRaid = "00 ce 1c 05 00 83 60 65 00 00 00 00 00 00 00 00 00 05 00 00 00 02 01 00 02 04 03 04 20 21 00 00 21 05 d5 10 24 30 30 30 30 30 30 30 30 2d 30 30 30 30 2d 34 30 30 30 2d 38 30 30 30 2d 30 30 30 30 30 30 30 30 30 30 30 31 71 65 02 00 00 00 21 05 04 4d 69 72 61 1e 00 00 00 c3 e8 01 c3 e8 01 89 14 00 00 89 14 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 13 28 09 00 31 30 00 00 a5 ed 00 00 76 be b7 44 2e bc 7f c6 00 99 96 47 ff 05 45 72 72 6f 72 01 00 00 00 2d 00 00 00 00 00 00 00 0d 0d 00 00 c9 bd 03 00 00 00 00 00 01 03 01 61 12 00 00 21 05 d5 10 24 30 30 30 30 30 30 30 30 2d 30 30 30 30 2d 34 30 30 30 2d 38 30 30 30 2d 30 30 30 30 30 30 30 30 30 30 30 32 f6 68 02 00 00 00 21 05 05 54 6f 76 65 6b 0e 00 00 00 ad fc 01 ad fc 01 ea 0f 00 00 ea 0f 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 13 28 09 00 31 30 00 00 a5 ed 00 00 3d de 81 c4 45 5d 84 c6 00 99 96 47 05 45 72 72 6f 72 01 00 00 00 2d 00 00 00 00 00 00 00 41 0d 00 00 bb e9 03 00 00 00 00 00 01 03 03 4b 01 00 00 21 05 d5 10 24 30 30 30 30 30 30 30 30 2d 30 30 30 30 2d 34 30 30 30 2d 38 30 30 30 2d 30 30 30 30 30 30 30 30 30 30 30 33 53 93 02 00 00 00 21 05 05 53 65 6c 66 79 12 00 00 00 d7 e3 01 d7 e3 01 8f 0d 00 00 8f 0d 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 13 28 09 00 31 30 00 00 a5 ed 00 00 7e e0 e9 c1 53 51 7e c6 00 99 96 47 05 45 72 72 6f 72 01 00 00 00 2d 00 00 00 00 00 00 00 be 0c 00 00 0f d7 bd 03 00 00 00 00 00 01 03 05 c9 03 00 00 ff 08 d5 10 24 30 30 30 30 30 30 30 30 2d 30 30 30 30 2d 34 30 30 30 2d 38 30 30 30 2d 30 30 30 30 30 30 30 30 30 30 30 34 af 88 03 00 00 00 ff 08 08 51 75 69 6c 6c 61 6e 65 24 00 00 00 9f fa 01 9f fa 01 fd 0d 00 00 fd 0d 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 13 28 09 00 31 30 00 00 a5 ed 00 00 c8 96 4c 42 bf d2 80 c6 13 9a 96 47 09 4f 54 48 45 52 4c 45 47 4e 02 00 00 00 2d 00 00 00 00 00 00 00 78 0c 00 00 7c a6 03 00 00 00 00 00 01 03";
    private const string RosterDungeon = "00 da 97 02 00 ef 1c 7d 2e 71 65 02 00 00 00 21 05 05 00 00 00 02 01 00 02 05 03 01 00 00 00 00 21 05 21 05 24 30 30 30 30 30 30 30 30 2d 30 30 30 30 2d 34 30 30 30 2d 38 30 30 30 2d 30 30 30 30 30 30 30 30 30 30 30 31 71 65 02 00 00 00 21 05 04 4d 69 72 61 1e 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 f2 03 00 00 00 00 00 00 3a 08 00 00 05 b0 a7 46 70 30 66 c5 00 48 a4 46 db 05 45 72 72 6f 72 01 00 00 00 2d 00 00 00 00 00 00 00 b9 08 00 00 b3 06 01 00 00 00 00 00 01 03 02 00 00 00 00 21 05 21 05 24 30 30 30 30 30 30 30 30 2d 30 30 30 30 2d 34 30 30 30 2d 38 30 30 30 2d 30 30 30 30 30 30 30 30 30 30 30 32 f6 68 02 00 00 00 21 05 05 54 6f 76 65 6b 0e 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 f2 03 00 00 00 00 00 00 32 08 00 00 58 6d 0c 48 8e 8e f9 46 00 94 ec 46 05 45 72 72 6f 72 01 00 00 00 2d 00 00 00 00 00 00 00 78 09 00 00 c3 a9 01 00 00 00 00 00 01 03 04 00 00 00 00 21 05 21 05 24 30 30 30 30 30 30 30 30 2d 30 30 30 30 2d 34 30 30 30 2d 38 30 30 30 2d 30 30 30 30 30 30 30 30 30 30 30 35 c7 6b 02 00 00 00 21 05 04 4f 72 65 6e 0a 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 f2 03 00 00 00 00 00 00 da 07 00 00 f6 01 d4 c7 15 d1 c3 c7 00 20 ab 46 05 45 72 72 6f 72 01 00 00 00 2d 00 00 00 00 00 00 00 5e 09 00 00 7e 56 f8 01 00 00 00 00 00 01 03 05 18 2c 00 00 21 05 ce 10 24 30 30 30 30 30 30 30 30 2d 30 30 30 30 2d 34 30 30 30 2d 38 30 30 30 2d 30 30 30 30 30 30 30 30 30 30 30 36 63 6d 02 00 00 00 21 05 04 4c 75 6d 69 11 00 00 00 91 99 01 91 99 01 9a 0e 00 00 9a 0e 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 c0 96 04 48 fc b2 00 c8 00 48 18 46 05 45 72 72 6f 72 01 00 00 00 2d 00 00 00 00 00 00 00 f5 09 00 00 15 15 02 00 00 00 00 00 00 03 03 0f 38 00 00 21 05 ce 10 24 30 30 30 30 30 30 30 30 2d 30 30 30 30 2d 34 30 30 30 2d 38 30 30 30 2d 30 30 30 30 30 30 30 30 30 30 30 33 53 93 02 00 00 00 21 05 05 53 65 6c 66 79 12 00 00 00 a5 a4 01 a5 a4 01 99 0e 00 00 99 0e 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 e9 24 9c c7 54 22 f1 47 00 cc 54 46 05 45 72 72 6f 72 01 00 00 00 2d 00 00 00 00 00 00 00 20 09 00 00 e6 c7 01 00 00 00 00 00 00 05";
    private const string MemberArrived = "03 02 b7 28 00 00 21 05 d5 10 24 30 30 30 30 30 30 30 30 2d 30 30 30 30 2d 34 30 30 30 2d 38 30 30 30 2d 30 30 30 30 30 30 30 30 30 30 30 35 c7 6b 02 00 00 00 21 05 04 4f 72 65 6e 0a 00 00 00 c1 e2 02 c1 e2 02 f7 0f 00 00 f7 0f 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 c8 1f 84 c6 f7 25 b7 47 00 a8 b6 46 07 05 45 72 72 6f 72 01 00 00 00 2d 00 00 00 00 00 00 00 61 0d 00 00 d5 f5 03 00 00 00 00 00 00";
    private const string ForceArrived = "03 02 b7 28 00 00 21 05 d5 10 24 30 30 30 30 30 30 30 30 2d 30 30 30 30 2d 34 30 30 30 2d 38 30 30 30 2d 30 30 30 30 30 30 30 30 30 30 30 35 c7 6b 02 00 00 00 21 05 04 4f 72 65 6e 0a 00 00 00 c1 e2 02 c1 e2 02 00 00 00 00 00 00 00 00 00 00 00 00 03 05 45 72 72 6f 72 01 00 00 00 2d 00 00 00 00 00 00 00 61 0d 00 00 c8 1f 84 c6 f7 25 b7 47 00 a8 b6 46 d5 f5 03 00 00 00 00 00 00";
    private const string ForceJoined = "ce 1c 05 00 83 60 65 00 03 02 00 00 00 00 21 05 21 05 24 30 30 30 30 30 30 30 30 2d 30 30 30 30 2d 34 30 30 30 2d 38 30 30 30 2d 30 30 30 30 30 30 30 30 30 30 30 35 c7 6b 02 00 00 00 21 05 04 4f 72 65 6e 0a 00 00 00 00 00 f2 03 00 00 00 00 00 00 25 08 00 00 03 05 45 72 72 6f 72 01 00 00 00 2d 00 00 00 00 00 00 00 61 0d 00 00 24 2d 84 c6 fb 43 b7 47 da ac b6 46 d5 f5 03 00 00 00 00 00 01";
    private const string PartyLeft = "c7 6b 02 00 00 00 21 05";
    private const string ForcePartyLeft = "c7 6b 02 00 00 00 21 05 ce 1c 05 00 83 60 65 00 03";
    private const string PartyStatus = "71 65 02 00 00 00 21 05 1e 00 00 00 13 28 09 00 31 30 00 00 a0 ed 00 00 ba 7a 95 c7 e4 a1 c9 47 8a 43 30 47 2d 00 00 00 00 00 00 00 0d 0d 00 00 05 45 72 72 6f 72 01 00 00 00 01 c9 bd 03 00 00 00 00 00 01";
    private const string ForceStatus = "71 65 02 00 00 00 21 05 1e 00 00 00 13 28 09 00 31 30 00 00 a0 ed 00 00 ba 7a 95 c7 e4 a1 c9 47 8a 43 30 47 2d 00 00 00 00 00 00 00 0d 0d 00 00 05 45 72 72 6f 72 01 00 00 00 c9 bd 03 00 00 00 00 00 01";
    private const string VitalsAlive = "cf 52 ff fa 02 80 fb 02 f7 0f 00 00 f7 0f 00 00 00 00 00 00 00 00 00 00 0a fa 00 00 f0 49 02 00 01";
    private const string VitalsDead = "cf 52 00 80 fb 02 fa 0e 00 00 f7 0f 00 00 00 00 00 00 00 00 00 00 8a 51 01 00 f0 49 02 00 00";

    private static byte[] Hex(string s) => Wire.FromHex(s);

    private static byte[] Varint(uint v)
    {
        var o = new List<byte>();
        while (v >= 0x80)
        {
            o.Add((byte)(v | 0x80));
            v >>= 7;
        }
        o.Add((byte)v);
        return o.ToArray();
    }

    /// <summary>An HP frame like the game's: entity, HP, max HP, mana, max mana, 4 × u32, u32, alive.</summary>
    private static byte[] Vitals(uint entity, uint hp, uint max, uint mp = 3000, uint maxMp = 4000)
    {
        var b = new List<byte>();
        b.AddRange(Varint(entity));
        b.AddRange(Varint(hp));
        b.AddRange(Varint(max));
        var rest = new byte[25];
        BinaryPrimitives.WriteUInt32LittleEndian(rest, mp);
        BinaryPrimitives.WriteUInt32LittleEndian(rest.AsSpan(4), maxMp);
        BinaryPrimitives.WriteUInt32LittleEndian(rest.AsSpan(20), 150_000);
        rest[24] = hp > 0 ? (byte)1 : (byte)0;
        b.AddRange(rest);
        return b.ToArray();
    }

    private static byte[] UserState(uint self) => [.. Varint(self), 0, 0, 0, 0, 0, 0, 0, 0, 0];

    [Fact]
    public void Roster_of_a_raid_party()
    {
        Assert.True(PartyFrames.TryRoster(Hex(RosterRaid), out var r));
        Assert.Equal(0x0065608300051CCEUL, r.PartyId);
        Assert.True(r.Leader.IsEmpty); // a force has no party leader here
        Assert.Equal(["Mira", "Tovek", "Selfy", "Quillane"], r.Members.Select(m => m.Name));
        Assert.Equal([4, 1, 3, 5], r.Members.Select(m => m.Slot));
        Assert.Equal([8480u, 4705u, 331u, 969u], r.Members.Select(m => m.Entity));
        Assert.Equal([30, 14, 18, 36], r.Members.Select(m => m.Job)); // Cleric, Ranger, Assassin, Chanter
        Assert.Equal([29763L, 32301L, 29143L, 32031L], r.Members.Select(m => m.MaxHp));
        Assert.Equal([5257L, 4074L, 3471L, 3581L], r.Members.Select(m => m.MaxMp));
        Assert.All(r.Members, m => Assert.Equal(45, m.Level));
        Assert.All(r.Members, m => Assert.Equal(600083u, m.Zone));
        Assert.Equal([3341, 3393, 3262, 3192], r.Members.Select(m => m.ItemLevel));
        // the third member's combat power comes after a new byte of the bit buffer
        Assert.Equal([245193L, 256443L, 245207L, 239228L], r.Members.Select(m => m.Power));
        Assert.Equal(new CharId(157041, 1313), r.Members[0].Who);
        Assert.Equal(2303, r.Members[3].Who.Server); // from another server
    }

    [Fact]
    public void Roster_with_members_outside_the_instance()
    {
        Assert.True(PartyFrames.TryRoster(Hex(RosterDungeon), out var r));
        Assert.Equal(new CharId(157041, 1313), r.Leader);
        Assert.Equal(["Mira", "Tovek", "Oren", "Lumi", "Selfy"], r.Members.Select(m => m.Name));
        Assert.Equal([0u, 0u, 0u, 11288u, 14351u], r.Members.Select(m => m.Entity));
        Assert.Equal([0L, 0L, 0L, 19601L, 21029L], r.Members.Select(m => m.MaxHp));
        Assert.Equal([67251L, 108995L, 129110L, 136469L, 116710L], r.Members.Select(m => m.Power));
    }

    [Fact]
    public void Member_and_force_frames()
    {
        Assert.True(PartyFrames.TryMember(Hex(MemberArrived), out var m));
        Assert.Equal(("Oren", 2, 10423u, 10, 45377L, 45377L, 4087L), (m.Name, m.Slot, m.Entity, m.Job, m.Hp, m.MaxHp, m.MaxMp));
        Assert.Equal((45, 3425, 259541L), (m.Level, m.ItemLevel, m.Power));

        Assert.True(PartyFrames.TryForceMember(Hex(ForceArrived), withParty: false, out var party, out var f));
        Assert.Equal((0UL, "Oren", 10423u, 45377L), (party, f.Name, f.Entity, f.MaxHp));
        Assert.True(PartyFrames.TryForceMember(Hex(ForceJoined), withParty: true, out party, out f));
        Assert.Equal((0x0065608300051CCEUL, "Oren", 0u), (party, f.Name, f.Entity));

        Assert.True(PartyFrames.TryLeft(Hex(PartyLeft), out var who, out party));
        Assert.Equal((new CharId(158663, 1313), 0UL), (who, party));
        Assert.True(PartyFrames.TryLeft(Hex(ForcePartyLeft), out who, out party));
        Assert.Equal((new CharId(158663, 1313), 0x0065608300051CCEUL), (who, party));
    }

    [Fact]
    public void Status_frames()
    {
        foreach (var hex in new[] { PartyStatus, ForceStatus })
        {
            Assert.True(PartyFrames.TryStatus(Hex(hex), out var s));
            Assert.Equal(new MemberStatus(new CharId(157041, 1313), 30, 600083, 45, 3341, 245193), s);
        }
    }

    [Fact]
    public void Hp_frames_of_members_and_of_the_user()
    {
        Assert.True(PartyFrames.TryVitals(Hex(VitalsAlive), out var v));
        Assert.Equal(new MemberVitals(10575, 48511, 48512, 4087, 4087, true), v);
        Assert.True(PartyFrames.TryVitals(Hex(VitalsDead), out v));
        Assert.Equal(new MemberVitals(10575, 0, 48512, 3834, 4087, false), v);

        // own HP: flags 2 = i64 values (0 HP, 7 max HP), 1 = u32 values (1 mana), 3 = both
        Assert.True(PartyFrames.TryOwnVitals(Hex("cb 02 02 01 00 d7 71 00 00 00 00 00 00"), out var e, out var hp, out var max, out var mp));
        Assert.Equal((331u, 29143L, -1L, -1L), (e, hp, max, mp));
        Assert.True(PartyFrames.TryOwnVitals(Hex("cb 02 01 01 03 fb e5 00 00"), out _, out hp, out max, out mp));
        Assert.Equal((-1L, -1L, -1L), (hp, max, mp));
        Assert.True(PartyFrames.TryOwnVitals(Hex("cb 02 03 06 01 8f 0d 00 00 02 00 00 00 00 03 5c b5 02 00 04 00 00 00 00 05 a0 86 01 00 06 " +
                                                 "90 23 0b 00 01 00 d7 71 00 00 00 00 00 00"), out _, out hp, out max, out mp));
        Assert.Equal((29143L, -1L, 3471L), (hp, max, mp));
        Assert.True(PartyFrames.TryOwnVitals(Hex("cb 02 02 01 07 52 72 00 00 00 00 00 00"), out _, out hp, out max, out _));
        Assert.Equal((-1L, 29266L), (hp, max));
        // the layout of a monster's HP that is not one of these
        Assert.False(PartyFrames.TryOwnVitals(Hex("cb 02 02 01 00 d7 71 00 00 00 00 00"), out _, out _, out _, out _));
    }

    [Fact]
    public void Tracker_follows_the_party()
    {
        var t = new PartyTracker();
        const long t0 = 1_800_000_000_000;
        t.OnFrame(Frame.UserState, UserState(331), t0);
        Assert.False(t.Snapshot(t0).InGroup);

        t.OnFrame(Frame.PartyList, Hex(RosterRaid), t0 + 1000);
        var p = t.Snapshot(t0 + 1000);
        Assert.True(p.InGroup);
        Assert.Equal(["Tovek", "Selfy", "Mira", "Quillane"], p.Party.Select(m => m.Name)); // the game's slots
        var self = Assert.Single(p.Party, m => m.Self);
        Assert.Equal(("Selfy", 3, 29143L), (self.Name, self.Slot, self.MaxHp));
        Assert.Empty(p.Force);

        // a member arrives, dies and is counted dead from then on
        t.OnFrame(Frame.PartyMember, Hex(MemberArrived), t0 + 2000);
        t.OnFrame(Frame.PartyHp, Vitals(10423, 0, 45377), t0 + 3000);
        p = t.Snapshot(t0 + 5000);
        var oren = Assert.Single(p.Party, m => m.Name == "Oren");
        Assert.True(oren.Dead);
        Assert.Equal(t0 + 3000, oren.DeadSinceMs);
        Assert.Equal(5, p.Party.Count);

        // a member low on HP, then the user's own HP
        t.OnFrame(Frame.PartyHp, Vitals(4705, 8000, 32301), t0 + 6000);
        t.OnFrame(Frame.RemainHp, Hex("cb 02 02 01 00 00 00 00 00 00 00 00 00"), t0 + 6000);
        p = t.Snapshot(t0 + 6000);
        Assert.Equal(8000.0 / 32301, p.Party.Single(m => m.Name == "Tovek").HpShare, 6);
        Assert.True(p.Party.Single(m => m.Self).Dead);

        // Oren leaves the party
        t.OnFrame(Frame.PartyLeft, Hex(PartyLeft), t0 + 7000);
        Assert.DoesNotContain(t.Snapshot(t0 + 7000).Party, m => m.Name == "Oren");
    }

    [Fact]
    public void Tracker_force_members_and_the_end_of_the_force()
    {
        var t = new PartyTracker();
        const long t0 = 1_800_000_000_000;
        t.OnFrame(Frame.UserState, UserState(331), t0);
        t.OnFrame(Frame.PartyList, Hex(RosterRaid), t0);
        t.OnFrame(Frame.ForceMember, Hex(ForceArrived), t0 + 1000);
        t.OnFrame(Frame.ForceHp, Vitals(10423, 20000, 45377), t0 + 2000);
        // a party member's HP comes as a force frame as well: still in the own party
        t.OnFrame(Frame.ForceHp, Vitals(8480, 29763, 29763), t0 + 2000);
        var p = t.Snapshot(t0 + 2000);
        var oren = Assert.Single(p.Force);
        Assert.Equal(("Oren", true, 20000L), (oren.Name, oren.Here, oren.Hp));
        Assert.Equal(4, p.Party.Count);

        t.OnFrame(Frame.ForceEnded, [0, 0], t0 + 3000);
        p = t.Snapshot(t0 + 3000);
        Assert.Empty(p.Force);
        Assert.Equal(4, p.Party.Count);
    }

    [Fact]
    public void Tracker_on_a_new_server_and_without_frames()
    {
        var t = new PartyTracker();
        const long t0 = 1_800_000_000_000;
        // HP before the own entity is known (the kit started in a fight): these entities are of this server
        t.OnFrame(Frame.PartyHp, Vitals(4705, 30000, 32301), t0);
        t.OnFrame(Frame.UserState, UserState(331), t0 + 100);
        t.OnFrame(Frame.PartyList, Hex(RosterRaid), t0 + 200);
        var p = t.Snapshot(t0 + 200);
        Assert.Equal(4, p.Party.Count); // the member known by its HP is Tovek from the list, not a fifth one
        Assert.True(p.Party.Single(m => m.Name == "Tovek").Here);

        // a new game server: the others are not here until their frames come
        t.OnFrame(Frame.UserState, UserState(5000), t0 + 10_000);
        p = t.Snapshot(t0 + 10_000);
        Assert.All(p.Party.Where(m => !m.Self), m => Assert.False(m.Here));
        Assert.True(p.Party.Single(m => m.Self).Here);

        // nothing of the party for minutes: no group any more
        Assert.False(t.Snapshot(t0 + 200 + PartyTracker.GroupGoneMs + 1).InGroup);
    }
}
