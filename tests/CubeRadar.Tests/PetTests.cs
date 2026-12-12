using System.Buffers.Binary;
using DaevaKit.Kit;

namespace CubeRadar.Tests;

/// <summary>The pet collection frame <c>00 90</c>, whose pets it are and the changes while playing.</summary>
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

    /// <summary>A change frame like the game's: <c>0D 90</c>/<c>0E 90</c> = 01, id, souls; <c>14 90</c> = 00 00, id,
    /// level, then more (not read).</summary>
    private static byte[] Change(PetChange kind, uint id, int value)
    {
        var b = new byte[kind == PetChange.Level ? 23 : 9];
        var at = kind == PetChange.Level ? 2 : 1;
        if (kind != PetChange.Level) b[0] = 1;
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at), id);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at + 4), (uint)value);
        if (kind == PetChange.Level) b[at + 8] = 3;
        return b;
    }

    private static CounterTracker LoggedIn(params (uint Id, int Level, int Souls)[] pets)
    {
        var t = new CounterTracker();
        t.OnFrame(true, [1, 0x04, 0x37, 0, 0, 0, 5], 1_000);
        t.OnPets(Frame(0, pets.Select(p => (p.Id, p.Level)).ToArray(), pets.Select(p => (p.Id, p.Souls)).ToArray()), 1_000);
        t.OnSelf("Aerin", 1_050);
        return t;
    }

    [Fact]
    public void SoulsAndLevelsChangeWhilePlaying()
    {
        var t = LoggedIn((1116, 1, 24), (1079, 2, 70), (1219, 3, 0));
        // bought souls: 24 + 5 reach level 2, which uses up 25 (4 are left)
        t.OnPetChange(PetChange.Souls, Change(PetChange.Souls, 1116, 5), 60_000);
        Assert.Equal(new KitPet(1116, 1, 29), t.Current!.Pets!.Pets[0]);
        t.OnPetChange(PetChange.Level, Change(PetChange.Level, 1116, 2), 60_050);
        t.OnPetChange(PetChange.SoulsUsed, Change(PetChange.SoulsUsed, 1116, 25), 60_050);
        Assert.Equal(new KitPet(1116, 2, 4), t.Current!.Pets!.Pets[0]);
        Assert.Equal(60_050, t.Current.PetsMs); // newer than the stored collection: the character takes it

        // 70 + 5 reach the highest level: no souls left
        t.OnPetChange(PetChange.Souls, Change(PetChange.Souls, 1079, 5), 90_000);
        t.OnPetChange(PetChange.Level, Change(PetChange.Level, 1079, 3), 90_000);
        t.OnPetChange(PetChange.SoulsUsed, Change(PetChange.SoulsUsed, 1079, 75), 90_000);
        Assert.Equal(new KitPet(1079, 3, 0), t.Current!.Pets!.Pets[1]);
        Assert.Equal(3, t.Current.Pets.Pets.Count);
    }

    [Fact]
    public void ANewPetComesIn()
    {
        var t = LoggedIn((1002, 3, 0));
        t.OnPetChange(PetChange.Souls, Change(PetChange.Souls, 1161, 5), 60_000);
        Assert.Equal(new KitPet(1161, 0, 5), t.Current!.Pets!.Pets[1]);
        t.OnPetChange(PetChange.Level, Change(PetChange.Level, 1161, 1), 60_000);
        t.OnPetChange(PetChange.SoulsUsed, Change(PetChange.SoulsUsed, 1161, 5), 60_000);
        Assert.Equal(new KitPet(1161, 1, 0), t.Current!.Pets!.Pets[1]);
    }

    [Fact]
    public void WithoutTheCollectionOfThisLogInNothingChanges()
    {
        // the kit started in the middle of the game: no collection to change, the next log-in brings it
        var t = new CounterTracker();
        t.OnFrame(true, [1, 0x04, 0x37, 0, 0, 0, 5], 1_000);
        t.OnSelf("Aerin", 1_050);
        t.OnPetChange(PetChange.Souls, Change(PetChange.Souls, 1116, 5), 60_000);
        Assert.Null(t.Current!.Pets);
        Assert.False(PetFrames.TryParseChange(PetChange.Level, Change(PetChange.Level, 1116, 0), out _, out _)); // no level 0
        Assert.False(PetFrames.TryParseChange(PetChange.Souls, [1, 2, 3], out _, out _));
    }

    [Theory]
    [InlineData(1, 25)]
    [InlineData(2, 75)]
    [InlineData(3, 0)]
    public void SoulsForTheNextLevel(int level, int souls) => Assert.Equal(souls, PetFrames.SoulsToLevelUp(level));
}
