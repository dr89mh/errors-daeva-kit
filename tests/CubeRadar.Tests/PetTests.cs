using System.Buffers.Binary;
using DaevaKit.Kit;

namespace CubeRadar.Tests;

/// <summary>The pet collection frame <c>00 90</c> and whose pets it are.</summary>
public class PetTests
{
    /// <summary>A frame like the game's: the pet out now, the pets with their levels, the souls, then the genus part.</summary>
    private static byte[] Frame(uint active, (uint Id, int Level)[] pets, (uint Id, int Souls)[] souls)
    {
        var b = new List<byte>();
        void U32(uint v)
        {
            var x = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(x, v);
            b.AddRange(x);
        }
        void Var(int v)
        {
            while (v >= 0x80)
            {
                b.Add((byte)(v | 0x80));
                v >>= 7;
            }
            b.Add((byte)v);
        }
        U32(active);
        Var(pets.Length);
        foreach (var p in pets)
        {
            U32(p.Id);
            U32(p.Id);
            U32((uint)p.Level);
        }
        Var(souls.Length);
        foreach (var s in souls)
        {
            U32(s.Id);
            U32((uint)s.Souls);
        }
        b.AddRange([0x06, 0x01, 0, 0, 0, 0, 0x02, 0, 0, 0, 0]); // the genus part, not read
        return b.ToArray();
    }

    private static readonly (uint, int)[] ManyPets = Enumerable.Range(0, 202).Select(i => ((uint)(1002 + i), 1 + i % 3)).ToArray();

    [Fact]
    public void ReadsLevelsAndSouls()
    {
        var frame = Frame(1214, ManyPets, [(1002, 0), (1003, 13), (1004, 0)]);
        Assert.True(PetFrames.TryParse(frame, out var pets));
        Assert.Equal(1214u, pets.Active);
        Assert.Equal(202, pets.Pets.Count);
        Assert.Equal(new KitPet(1003, 2, 13), pets.Pets[1]);
        Assert.Equal(new KitPet(1010, 3, 0), pets.Pets[8]); // no soul count: none
    }

    [Fact]
    public void SomethingElseIsNoPetCollection()
    {
        Assert.False(PetFrames.TryParse([], out _));
        Assert.False(PetFrames.TryParse([1, 0, 0, 0, 0xFF, 0xFF, 0xFF, 0x7F], out _)); // far too many pets
        Assert.False(PetFrames.TryParse(Frame(0, [(1002, 1), (1003, 2)], [])[..20], out _)); // cut off
    }

    [Fact]
    public void ThePetsBelongToTheCharacterThatLogsIn()
    {
        var t = new CounterTracker();
        t.OnFrame(true, [1, 0x04, 0x37, 0, 0, 0, 5], 1_000); // a counter list: id 55, count 5
        t.OnPets(Frame(1002, [(1002, 3), (1003, 1)], [(1003, 7)]), 1_000);
        t.OnSelf("Aerin", 1_050);
        var k = Assert.Single(t.All);
        Assert.Equal("Aerin", k.Character);
        Assert.NotNull(k.Pets);
        Assert.Equal(2, k.Pets!.Pets.Count);
        Assert.Equal(1_000, k.PetsMs);

        // into an instance: the counters come again, the pets do not, and stay
        t.OnFrame(true, [1, 0x04, 0x37, 0, 0, 0, 4], 9_000);
        t.OnSelf("Aerin", 9_010);
        Assert.Equal(2, t.Current!.Pets!.Pets.Count);

        // another character: not Aerin's pets
        t.OnFrame(true, [1, 0x04, 0x37, 0, 0, 0, 2], 20_000);
        t.OnSelf("Borka", 20_010);
        Assert.Null(t.Current!.Pets);
    }

    [Fact]
    public void AnOldCollectionIsNotTheNextCharacters()
    {
        var t = new CounterTracker();
        t.OnPets(Frame(0, [(1002, 3)], []), 1_000);
        t.OnFrame(true, [1, 0x04, 0x37, 0, 0, 0, 5], 500_000);
        t.OnSelf("Borka", 500_000); // minutes later: the own info of that log-in was missed
        Assert.Null(t.Current!.Pets);
    }
}
