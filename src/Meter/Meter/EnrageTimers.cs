namespace DpsMeter.Meter;

/// <summary>
/// Enrage timers of bosses: seconds from the pull (the start of the meter's fight) by NPC code. The meter's kill bar compares
/// them with the time the party needs at its damage.
/// Eternal Ludra: 10 min (from the guild, 2026-12-07), taken for every difficulty (600081 / 600082 Normal / 600083 Hard).
/// </summary>
public static class EnrageTimers
{
    private static readonly Dictionary<uint, int> Seconds = new()
    {
        [2301038] = 600, // Eternal Ludra, zone 600081
        [2301014] = 600, // Eternal Ludra, Normal (600082)
        [2300290] = 600, // Eternal Ludra, Hard (600083)
        [2090719] = 600, // Eternal Ludra (no zone in the game data)
    };

    public static int? Of(uint code) => Seconds.TryGetValue(code, out var s) ? s : null;
}
