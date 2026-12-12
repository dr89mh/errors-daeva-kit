using System.Buffers.Binary;

namespace DaevaKit.Kit;

/// <summary>A board of supply requests: its kind (1: emergency, daily; 2: weekly; 3 and 4: of the season), from when to
/// when it runs (Unix ms), how many requests it has and how many are done.</summary>
public sealed record KitSupply(uint Board, int Kind, long StartMs, long EndMs, int Requests, int Done);

/// <summary>What the game sends of a character's day and week besides its counters, each with when it came (Unix ms;
/// 0: not seen): the Kinah gained today (towards the daily cap), the Abyss points gained and their cap, the duty missions
/// done today and the supply boards.</summary>
public sealed record KitDaily(
    long KinahToday = 0, long KinahMs = 0,
    long AbyssGained = 0, long AbyssLimit = 0, long AbyssMs = 0,
    int DutyDone = 0, long DutyMs = 0,
    IReadOnlyList<KitSupply>? Supply = null, long SupplyMs = 0);

/// <summary>Which of the frames read by <see cref="DailyFrames"/>.</summary>
public enum DailyKind { KinahToday, AbyssPoints, DutyBoard, Supply }

/// <summary>
/// The frames of the day and the week, from our own captures (07.12. and 12.12.2026, checked against what the game and
/// the Shugo app showed): <c>A5 FF</c> the Kinah gained today i64 and when i64; <c>AB FF</c> the Abyss points gained i64
/// and their cap i64; <c>1C 8D</c> the duty board: a state u32 and the missions done today u32, then the missions;
/// <c>56 E2</c> the supply boards: their number u8, per board its id u32, its kind u8, start and end i64 (Unix ms), the
/// number of requests (varint), per request the board u32, the request u32 and a value u32 and a bit "done" in a bit
/// buffer shared by the whole frame (a new byte where the next bit needs one).
/// </summary>
public static class DailyFrames
{
    /// <summary>Puts what the frame holds into <paramref name="into"/>, with <paramref name="nowMs"/> as when it came.</summary>
    public static bool TryApply(DailyKind kind, ReadOnlySpan<byte> b, long nowMs, KitDaily into, out KitDaily changed)
    {
        changed = into;
        switch (kind)
        {
            case DailyKind.KinahToday:
            {
                if (b.Length < 16) return false;
                var kinah = BinaryPrimitives.ReadInt64LittleEndian(b);
                if (kinah is < 0 or > 1_000_000_000_000) return false;
                changed = into with { KinahToday = kinah, KinahMs = nowMs };
                return true;
            }
            case DailyKind.AbyssPoints:
            {
                if (b.Length < 16) return false;
                var gained = BinaryPrimitives.ReadInt64LittleEndian(b);
                var limit = BinaryPrimitives.ReadInt64LittleEndian(b[8..]);
                if (gained < 0 || limit is <= 0 or > 1_000_000_000_000) return false;
                changed = into with { AbyssGained = gained, AbyssLimit = limit, AbyssMs = nowMs };
                return true;
            }
            case DailyKind.DutyBoard:
            {
                if (b.Length < 8) return false;
                var done = BinaryPrimitives.ReadUInt32LittleEndian(b[4..]);
                if (done > 100) return false;
                changed = into with { DutyDone = (int)done, DutyMs = nowMs };
                return true;
            }
            case DailyKind.Supply:
            {
                if (!TryParseSupply(b, out var boards)) return false;
                changed = into with { Supply = boards, SupplyMs = nowMs };
                return true;
            }
            default:
                return false;
        }
    }

    public static bool TryParseSupply(ReadOnlySpan<byte> b, out List<KitSupply> boards)
    {
        boards = new List<KitSupply>();
        if (b.Length < 1) return false;
        var n = b[0];
        if (n is 0 or > 32) return false;
        var i = 1;
        int bits = 0, left = 0;
        for (var k = 0; k < n; k++)
        {
            if (b.Length - i < 21) return false;
            var board = BinaryPrimitives.ReadUInt32LittleEndian(b[i..]);
            var kind = b[i + 4];
            var start = BinaryPrimitives.ReadInt64LittleEndian(b[(i + 5)..]);
            var end = BinaryPrimitives.ReadInt64LittleEndian(b[(i + 13)..]);
            i += 21;
            if (!Varint(b, ref i, out var count) || count > 1000) return false;
            var done = 0;
            for (var r = 0; r < count; r++)
            {
                if (b.Length - i < 12 || BinaryPrimitives.ReadUInt32LittleEndian(b[i..]) != board) return false;
                i += 12;
                if (left == 0)
                {
                    if (i >= b.Length) return false;
                    bits = b[i++];
                    left = 8;
                }
                if ((bits & 1) != 0) done++;
                bits >>= 1;
                left--;
            }
            if (board != 0) boards.Add(new KitSupply(board, kind, start, end, count, done));
        }
        return true;
    }

    private static bool Varint(ReadOnlySpan<byte> b, ref int i, out int v)
    {
        v = 0;
        for (var shift = 0; shift < 32; shift += 7)
        {
            if (i >= b.Length) return false;
            var x = b[i++];
            v |= (x & 0x7f) << shift;
            if (x < 0x80) return true;
        }
        return false;
    }
}
