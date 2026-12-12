namespace DaevaKit.Kit;

/// <summary>What the zone ids say.</summary>
public static class KitZones
{
    /// <summary>A dungeon, raid or other instance (600xxx–6xxxxx: their ids in the game data); open world maps have
    /// other ids.</summary>
    public static bool IsInstance(uint zone) => zone is >= 600_000 and < 700_000;
}
