using System.Buffers.Binary;

namespace DaevaKit.Kit;

/// <summary>A product on a page of a shop: its item, how many, the discount step (0: −10 %, 1: −20 %, 2: −30 %, 3:
/// −50 % at the Black Cloud Merchant), the price before and now, and whether it is sold out for you.</summary>
public readonly record struct KitShopSlot(uint Product, uint Item, int Count, int Discount, long Price, long SalePrice, bool SoldOut);

/// <summary>A page of a shop as the game sent it when you opened it (the Black Cloud Merchant: Special, Pets, Skins),
/// and when its products change (<see cref="RefreshMs"/>, Unix ms).</summary>
public sealed record KitShop(byte Page, IReadOnlyList<KitShopSlot> Slots, long RefreshMs);

/// <summary>
/// The shop page frame <c>91 56</c>, from our own capture of the Black Cloud Merchant (12.12.2026; every page matched
/// the screenshots, the sold-out marks too): the page u8, the number of products u8, then per product its id u32, the
/// item u32, the count u32, u32 (0), the discount step u8, the currency u8, the price u64 and the price now u64 and two
/// bits (shown, sold out) in a bit buffer shared by all products (a new byte where the next bit needs one, so every
/// fourth product brings one); at the end when the products change, u64 Unix ms.
/// </summary>
public static class ShopFrames
{
    private const int SlotBytes = 34, MaxSlots = 64;

    public static bool TryParse(ReadOnlySpan<byte> b, out KitShop shop)
    {
        shop = new KitShop(0, [], 0);
        if (b.Length < 2) return false;
        var page = b[0];
        var count = b[1];
        if (count is 0 or > MaxSlots) return false;
        var slots = new List<KitShopSlot>(count);
        var o = 2;
        int bits = 0, left = 0;
        for (var i = 0; i < count; i++)
        {
            if (b.Length - o < SlotBytes) return false;
            var product = BinaryPrimitives.ReadUInt32LittleEndian(b[o..]);
            var item = BinaryPrimitives.ReadUInt32LittleEndian(b[(o + 4)..]);
            var n = BinaryPrimitives.ReadUInt32LittleEndian(b[(o + 8)..]);
            var discount = b[o + 16];
            var price = BinaryPrimitives.ReadInt64LittleEndian(b[(o + 18)..]);
            var sale = BinaryPrimitives.ReadInt64LittleEndian(b[(o + 26)..]);
            o += SlotBytes;
            var soldOut = false;
            for (var k = 0; k < 2; k++)
            {
                if (left == 0)
                {
                    if (o >= b.Length) return false;
                    bits = b[o++];
                    left = 8;
                }
                if (k == 1) soldOut = (bits & 1) != 0;
                bits >>= 1;
                left--;
            }
            if (item == 0 || n > 1_000_000 || price < 0 || sale < 0) return false;
            slots.Add(new KitShopSlot(product, item, (int)n, discount, price, sale, soldOut));
        }
        if (b.Length - o < 8) return false;
        shop = new KitShop(page, slots, BinaryPrimitives.ReadInt64LittleEndian(b[o..]));
        return true;
    }
}
