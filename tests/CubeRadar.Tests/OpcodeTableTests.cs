using CubeRadar.Core.Protocol;
using CubeRadar.Core.Radar;

namespace CubeRadar.Tests;

/// <summary>The kit's one opcode table (<c>src/Meter/opcodes.json</c>), read by the meter, the raid announcer, the
/// cube radar and the kit itself.</summary>
public class OpcodeTableTests
{
    [Fact]
    public void TheBuiltInTableNamesEveryFrameOnce()
    {
        var table = OpcodeTable.Embedded();
        Assert.NotNull(table);
        foreach (var f in Enum.GetValues<Frame>().Where(f => f != Frame.None))
        {
            Assert.True(table.Value.Opcodes.ContainsKey(f.ToString()), $"{f} is missing in opcodes.json");
            Assert.NotEqual(0, Op.Code(f));
            Assert.Equal(f, Op.KindOf(Op.Code(f)));
        }
        var codes = table.Value.Opcodes.Values.Select(v => OpcodeTable.TryParse(v, out var c) ? c : 0).ToList();
        Assert.DoesNotContain((ushort)0, codes);
        Assert.Equal(codes.Count, codes.Distinct().Count());
    }

    [Fact]
    public void TheRadarGetsTheSameOpcodesFromTheTableAsBefore()
    {
        // moving the radar onto the kit's table must not change anything until a patch moves an opcode
        var shared = RadarConfig.SharedOpcodes();
        Assert.Equal(RadarConfig.DefaultOpcodes().OrderBy(kv => kv.Key), shared.OrderBy(kv => kv.Key));
        var cfg = new RadarConfig();
        var self = cfg.SelfIdOpcodes.OrderBy(o => o).ToList();
        cfg.FollowShared();
        Assert.Equal(self, cfg.SelfIdOpcodes.OrderBy(o => o).ToList());
        Assert.Contains(Op.UserState, cfg.SelfIdOpcodes);
    }

    [Fact]
    public void TheAnnouncerReadsTheFramesItReadBefore()
    {
        // its own constants until 1.0.17
        Assert.Equal(
            new ushort[] { 0x0140, 0x4A36, 0x3336, 0x4536, 0x4136, 0x4236, 0x0238, 0x0438, 0x0538, 0x008D, 0x048D, 0x218D, 0x2A38, 0x2B38, 0x0E92 },
            new[] { Frame.Zone, Frame.UserState, Frame.SelfInfo, Frame.PlayerInfo, Frame.Spawn, Frame.Gone, Frame.Cast, Frame.Hit,
                Frame.Dot, Frame.RemainHp, Frame.Kill, Frame.Battle, Frame.Buffs, Frame.Buff, Frame.BuffEnd }.Select(Op.Code));
    }

    [Fact]
    public void ABadTableChangesNothing()
    {
        var version = Op.Version;
        Assert.False(Op.Apply(new Dictionary<string, string> { ["Hit"] = "05 38" }, "9999", "test")); // Dot has it
        Assert.False(Op.Apply(new Dictionary<string, string> { ["Hit"] = "zz" }, "9999", "test"));
        Assert.Equal((version, (ushort)0x0438), (Op.Version, Op.Hit));
    }

    [Theory]
    [InlineData("04 38", 0x0438)]
    [InlineData("0438", 0x0438)]
    [InlineData("0x218D", 0x218D)]
    public void OpcodesRead(string text, int code)
    {
        Assert.True(OpcodeTable.TryParse(text, out var c));
        Assert.Equal(code, c);
    }

    [Fact]
    public void NamesANewerKitAddsAreSkippedByAnOlderOne()
    {
        var t = OpcodeTable.Parse("""{ "version": "x", "opcodes": { "Hit": "04 38", "SomethingNew": "12 34" } }""");
        Assert.NotNull(t);
        Assert.False(Enum.TryParse<Frame>("SomethingNew", true, out _));
    }
}

public class OpcodeHealthTests
{
    [Fact]
    public void AMovedTableIsNoticedAndANormalOneIsNot()
    {
        var h = new OpcodeHealth();
        for (var i = 0; i < 5000; i++) h.OnFrame(0x0036, Frame.Heartbeat); // heartbeats do not count
        Assert.False(h.Outdated);
        Assert.True(double.IsNaN(h.KnownShare));
        // like our captures: about half of the other frames are known
        for (var i = 0; i < 2000; i++) h.OnFrame((ushort)(0x1000 + i % 50), i % 2 == 0 ? Frame.Hit : Frame.None);
        Assert.False(h.Outdated);
        // after a patch: next to nothing is known
        h.Reset();
        for (var i = 0; i < OpcodeHealth.MinFrames - 1; i++) h.OnFrame((ushort)(0x1000 + i % 50), i % 50 == 0 ? Frame.Hit : Frame.None);
        Assert.False(h.Outdated); // not enough frames yet
        h.OnFrame(0x1001, Frame.None);
        Assert.True(h.Outdated);
        h.Reset(); // a new table
        Assert.False(h.Outdated);
    }
}
