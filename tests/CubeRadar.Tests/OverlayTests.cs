using System.Drawing;
using DaevaKit.Kit;

namespace CubeRadar.Tests;

/// <summary>The kit's overlay options: when a game menu counts as open.</summary>
public class OverlayTests
{
    [Fact]
    public void APointerShownForAMenuHidesTheOverlaysAfterAMoment()
    {
        var w = new GameMenuWatch();
        Assert.False(w.Step(pointerShown: false, altDown: false, 0));
        Assert.False(w.Step(true, false, 100)); // a brief flash does not count
        Assert.False(w.Step(true, false, 399));
        Assert.True(w.Step(true, false, 400));
        Assert.False(w.Step(false, false, 500)); // menu closed: back at once
    }

    [Fact]
    public void APointerShownWithAltIsNoMenuUntilAltIsLetGo()
    {
        var w = new GameMenuWatch();
        Assert.False(w.Step(true, true, 0));
        Assert.False(w.Step(true, true, 5_000)); // Alt held: the user wants to click an overlay
        Assert.False(w.Step(true, false, 5_100)); // let go, the pointer stays: a menu after all, after the moment
        Assert.True(w.Step(true, false, 5_400));
    }

    private static readonly Rectangle Screen = new(0, 0, 1920, 1080), Work = new(0, 0, 1920, 1040);

    [Fact]
    public void ADraggedOverlaySnapsToTheScreenEdges()
    {
        Assert.Equal(new Point(0, 0), OverlaySnap.Snap(new Rectangle(9, 7, 200, 100), [], Work, Screen, 12));
        Assert.Equal(new Point(1720, 940), OverlaySnap.Snap(new Rectangle(1710, 930, 200, 100), [], Work, Screen, 12)); // above the taskbar
        Assert.Equal(new Point(500, 500), OverlaySnap.Snap(new Rectangle(500, 500, 200, 100), [], Work, Screen, 12)); // far from all
    }

    [Fact]
    public void ADraggedOverlaySnapsToTheOthers()
    {
        var meter = new Rectangle(1500, 300, 300, 400);
        // left of the meter, level with it: its right edge to the meter's left edge, tops aligned
        Assert.Equal(new Point(1388, 300), OverlaySnap.Snap(new Rectangle(1380, 305, 112, 30), [meter], Work, Screen, 12));
        // under the meter: its top to the meter's bottom, left edges aligned
        Assert.Equal(new Point(1500, 700), OverlaySnap.Snap(new Rectangle(1494, 709, 112, 30), [meter], Work, Screen, 12));
        // far below: no side-by-side snap, the left edges still align
        Assert.Equal(new Point(1500, 900), OverlaySnap.Snap(new Rectangle(1495, 900, 112, 30), [meter], Work, Screen, 12));
    }

    [Theory]
    [InlineData(600_041u, true)] // Dying Dramata's Nest
    [InlineData(610_010u, true)] // Submerged Life Temple
    [InlineData(620_011u, true)]
    [InlineData(1_010u, false)] // Verteron
    [InlineData(0u, false)]
    public void InstancesAreTheirZoneIds(uint zone, bool instance) => Assert.Equal(instance, KitZones.IsInstance(zone));
}
