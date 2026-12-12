using System.Buffers.Binary;

namespace DaevaKit.Kit;

/// <summary>A pet of the collection: its id (1002 …), its level and the souls gathered towards the next level (0 at the
/// highest level).</summary>
public readonly record struct KitPet(uint Id, int Level, int Souls);

/// <summary>The pet collection of a character as the game sent it at the log-in, and the pet out now (0: none).</summary>
public sealed record KitPets(uint Active, IReadOnlyList<KitPet> Pets);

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
