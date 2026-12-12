using System.Buffers.Binary;
using DaevaKit.Kit;

namespace CubeRadar.Tests;

/// <summary>The shop page frame <c>91 56</c> (the Black Cloud Merchant) and the tracker keeping the pages.</summary>
public class ShopTests
{
    /// <summary>A page like the game's: per product 34 bytes, then its two bits (shown, sold out) in a bit buffer shared
    /// by all products, then when the products change.</summary>
    private static byte[] Page(byte page, long refreshMs, params (uint Item, int Discount, bool SoldOut)[] slots)
    {
        var b = new List<byte> { page, (byte)slots.Length };
        int bits = 0, used = 8, at = -1;
        void Bit(bool on)
        {
            if (used == 8)
            {
                b.Add(0);
                at = b.Count - 1;
                bits = 0;
                used = 0;
            }
            if (on) bits |= 1 << used;
            used++;
            b[at] = (byte)bits;
        }
        void Put(Span<byte> x) => b.AddRange(x.ToArray());
        var n = 0;
        foreach (var s in slots)
        {
            var x = new byte[34];
            BinaryPrimitives.WriteUInt32LittleEndian(x, (uint)(120_000 + n++));
            BinaryPrimitives.WriteUInt32LittleEndian(x.AsSpan(4), s.Item);
            BinaryPrimitives.WriteUInt32LittleEndian(x.AsSpan(8), 1);
            x[16] = (byte)s.Discount;
            x[17] = 0x5d;
            BinaryPrimitives.WriteInt64LittleEndian(x.AsSpan(18), 100_000);
            BinaryPrimitives.WriteInt64LittleEndian(x.AsSpan(26), 100_000 - 10_000 * (s.Discount + 1));
            Put(x);
            Bit(true);
            Bit(s.SoldOut);
        }
        var t = new byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(t, refreshMs);
        Put(t);
        b.AddRange([0, 0, 0, 0]);
        return b.ToArray();
    }

    private static readonly (uint, int, bool)[] TenPets =
    [
        (534760167, 0, false), (534760163, 0, true), (534760114, 1, false), (534760025, 3, false), (534760098, 1, true),
        (534760153, 2, true), (534760071, 1, true), (534760108, 0, false), (534760101, 0, true), (534760137, 2, false),
    ];

    [Fact]
    public void ReadsAPage()
    {
        Assert.True(ShopFrames.TryParse(Page(0x68, 1_765_573_200_000, TenPets), out var shop));
        Assert.Equal(0x68, shop.Page);
        Assert.Equal(1_765_573_200_000, shop.RefreshMs);
        Assert.Equal(10, shop.Slots.Count);
        Assert.Equal([534760163u, 534760098, 534760153, 534760071, 534760101],
            shop.Slots.Where(s => s.SoldOut).Select(s => s.Item));
        Assert.Equal(new KitShopSlot(120_003, 534760025, 1, 3, 100_000, 60_000, false), shop.Slots[3]);
    }

    [Fact]
    public void TheSoldOutBitsCrossTheByteBetweenProducts()
    {
        // 2 bits each: products 4 and 8 start a new byte
        var slots = Enumerable.Range(0, 9).Select(i => (534760000u + (uint)i, 0, i is 3 or 4 or 8)).ToArray();
        Assert.True(ShopFrames.TryParse(Page(0x65, 1, slots), out var shop));
        Assert.Equal([3, 4, 8], shop.Slots.Select((s, i) => (s, i)).Where(x => x.s.SoldOut).Select(x => x.i));
    }

    [Fact]
    public void ACutPageIsNone()
    {
        var page = Page(0x68, 1, TenPets);
        Assert.False(ShopFrames.TryParse(page.AsSpan(0, page.Length - 12), out _));
        Assert.False(ShopFrames.TryParse([0x68, 0], out _));
        Assert.False(ShopFrames.TryParse([0x68], out _));
    }

    private static CounterTracker LoggedIn(string name)
    {
        var t = new CounterTracker();
        t.OnFrame(true, [1, 0x04, 0x37, 0, 0, 0, 5], 1_000);
        t.OnSelf(name, 1_050);
        return t;
    }

    [Fact]
    public void KeepsThePagesUntilTheirProductsChange()
    {
        var t = LoggedIn("Aerin");
        t.OnShop(Page(0x65, 3_600_000, (534760023, 0, true)), 10_000);
        t.OnShop(Page(0x68, 3_600_000, TenPets), 12_000);
        Assert.Equal([0x65, 0x68], t.Current!.Shop!.Select(p => (int)p.Page));
        Assert.Equal(12_000, t.Current.ShopMs);

        // opened again after the change: the new pets page, the old special page is gone
        t.OnShop(Page(0x68, 7_200_000, (534760201, 0, false)), 3_700_000);
        var page = Assert.Single(t.Current!.Shop!);
        Assert.Equal(534760201u, page.Slots.Single().Item);
    }

    [Fact]
    public void AnotherCharacterHasItsOwnShop()
    {
        var t = LoggedIn("Aerin");
        t.OnShop(Page(0x65, 3_600_000, (534760023, 0, true)), 10_000);
        t.OnSelf("Brannoc", 20_000);
        t.OnShop(Page(0x68, 3_600_000, TenPets), 30_000);
        Assert.Equal("Brannoc", t.Current!.Character);
        Assert.Equal(0x68, Assert.Single(t.Current.Shop!).Page);
        Assert.Equal(0x65, Assert.Single(t.All.Single(k => k.Character == "Aerin").Shop!).Page);
    }

    [Fact]
    public void BeforeTheLogInNothingIsKept()
    {
        var t = new CounterTracker();
        t.OnShop(Page(0x68, 3_600_000, TenPets), 10_000);
        Assert.Null(t.Current);
    }
}
