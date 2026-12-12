using System.Buffers.Binary;

namespace DaevaKit.Kit;

/// <summary>A pet of the collection: its id (1002 …), its level and the souls gathered towards the next level (0 at the
/// highest level).</summary>
public readonly record struct KitPet(uint Id, int Level, int Souls);

/// <summary>The pet collection of a character as the game sent it at the log-in, and the pet out now (0: none).</summary>
public sealed record KitPets(uint Active, IReadOnlyList<KitPet> Pets)
{
    /// <summary>The collection with one pet changed; a pet not in it yet comes in at level 0 (its first souls).</summary>
    public KitPets With(uint id, Func<KitPet, KitPet> change)
    {
        var list = Pets.ToList();
        var i = list.FindIndex(p => p.Id == id);
        if (i >= 0) list[i] = change(list[i]);
        else list.Add(change(new KitPet(id, 0, 0)));
        return this with { Pets = list };
    }
}

/// <summary>What changed a pet while playing.</summary>
public enum PetChange
{
    /// <summary><c>0D 90</c>: souls gained (one "Obtained 5 … Soul Points" in the chat).</summary>
    Souls,
    /// <summary><c>14 90</c>: the pet reached a level.</summary>
    Level,
    /// <summary><c>0E 90</c>: the souls the new level used up (what is left over stays).</summary>
    SoulsUsed,
}

/// <summary>
/// The pet collection frame <c>00 90</c>, found in our own capture of a log-in (07.12.2026) and checked against the
/// collection shown in the game: sent once at the log-in, just before the own info.
/// <list type="bullet">
/// <item>the pet out now, u32;</item>
/// <item>the number of pets (varint), then per pet its id u32, the id once more u32 and its level u32;</item>
/// <item>the number of soul counts (varint), then per pet its id u32 and the souls gathered u32 (a pet without one has
/// none);</item>
/// <item>then the genus bonuses and presets (not read).</item>
/// </list>
/// </summary>
public static class PetFrames
{
    private const int MaxPets = 4000;

    public static bool TryParse(ReadOnlySpan<byte> b, out KitPets pets)
    {
        pets = new KitPets(0, []);
        var o = 0;
        if (b.Length < 5) return false;
        var active = BinaryPrimitives.ReadUInt32LittleEndian(b);
        o = 4;
        if (!Varint(b, ref o, out var count) || count > MaxPets || b.Length - o < (long)count * 12) return false;
        var levels = new List<(uint Id, int Level)>((int)count);
        for (var i = 0; i < (int)count; i++)
        {
            var id = BinaryPrimitives.ReadUInt32LittleEndian(b[o..]);
            var level = BinaryPrimitives.ReadUInt32LittleEndian(b[(o + 8)..]);
            o += 12;
            if (id == 0 || level > 100) return false;
            levels.Add((id, (int)level));
        }
        var souls = new Dictionary<uint, int>();
        if (Varint(b, ref o, out var soulCount) && soulCount <= MaxPets && b.Length - o >= (long)soulCount * 8)
        {
            for (var i = 0; i < (int)soulCount; i++)
            {
                var id = BinaryPrimitives.ReadUInt32LittleEndian(b[o..]);
                var n = BinaryPrimitives.ReadUInt32LittleEndian(b[(o + 4)..]);
                o += 8;
                if (n <= 1_000_000) souls[id] = (int)n;
            }
        }
        pets = new KitPets(active, levels.Select(p => new KitPet(p.Id, p.Level, souls.GetValueOrDefault(p.Id))).ToList());
        return true;
    }

    /// <summary>
    /// A change while playing, from our own capture of buying pet souls (12.12.2026; the names in the chat matched the
    /// ids): <c>0D 90</c> = 01, pet id u32, souls gained u32; <c>14 90</c> = 00 00, pet id u32, the new level u32, …;
    /// <c>0E 90</c> = 01, pet id u32, souls used up u32 (25 for level 2, 75 for level 3). <paramref name="value"/> is the
    /// souls or the level.
    /// </summary>
    public static bool TryParseChange(PetChange kind, ReadOnlySpan<byte> b, out uint id, out int value)
    {
        id = 0;
        value = 0;
        var at = kind == PetChange.Level ? 2 : 1;
        if (b.Length < at + 8) return false;
        id = BinaryPrimitives.ReadUInt32LittleEndian(b[at..]);
        var n = BinaryPrimitives.ReadUInt32LittleEndian(b[(at + 4)..]);
        if (id == 0 || n > (kind == PetChange.Level ? 100u : 1_000_000u) || kind == PetChange.Level && n == 0) return false;
        value = (int)n;
        return true;
    }

    /// <summary>The collection after a change.</summary>
    public static KitPets Apply(KitPets pets, PetChange kind, uint id, int value) => kind switch
    {
        PetChange.Souls => pets.With(id, p => p with { Souls = p.Souls + value }),
        PetChange.Level => pets.With(id, p => p with { Level = value }),
        _ => pets.With(id, p => p with { Souls = Math.Max(0, p.Souls - value) }),
    };

    /// <summary>The souls a pet needs at a level to reach the next one (0 at the highest, 3): 25, then 75 more.</summary>
    public static int SoulsToLevelUp(int level) => level switch
    {
        1 => 25,
        2 => 75,
        _ => 0,
    };

    private static bool Varint(ReadOnlySpan<byte> b, ref int o, out ulong value)
    {
        value = 0;
        for (var shift = 0; shift < 35 && o < b.Length; shift += 7)
        {
            var x = b[o++];
            value |= (ulong)(x & 0x7F) << shift;
            if ((x & 0x80) == 0) return true;
        }
        return false;
    }
}
