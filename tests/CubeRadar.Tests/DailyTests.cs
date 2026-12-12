using System.Buffers.Binary;
using DaevaKit.Kit;

namespace CubeRadar.Tests;

/// <summary>The frames of the day (Kinah today, Abyss points, duty board, supply) and whose they are at a log-in.</summary>
public class DailyTests
{
    private static byte[] Two(long a, long b)
    {
        var x = new byte[16];
        BinaryPrimitives.WriteInt64LittleEndian(x, a);
        BinaryPrimitives.WriteInt64LittleEndian(x.AsSpan(8), b);
        return x;
    }

    private static byte[] Duty(int state, int done)
    {
        var x = new byte[40];
        BinaryPrimitives.WriteUInt32LittleEndian(x, (uint)state);
        BinaryPrimitives.WriteUInt32LittleEndian(x.AsSpan(4), (uint)done);
        return x;
    }

    /// <summary>A supply frame like the game's: per board its header and requests, a bit "done" per request in a bit
    /// buffer shared by the frame (a new byte right after the request that needs one).</summary>
    private static byte[] Supply(params (uint Board, byte Kind, long End, bool[] Done)[] boards)
    {
        var b = new List<byte> { (byte)boards.Length };
        int used = 8, at = -1;
        void Put(Span<byte> x) => b.AddRange(x.ToArray());
        foreach (var (board, kind, end, done) in boards)
        {
            var head = new byte[21];
            BinaryPrimitives.WriteUInt32LittleEndian(head, board);
            head[4] = kind;
            BinaryPrimitives.WriteInt64LittleEndian(head.AsSpan(5), end - 86_400_000);
            BinaryPrimitives.WriteInt64LittleEndian(head.AsSpan(13), end);
            Put(head);
            b.Add((byte)done.Length);
            for (var r = 0; r < done.Length; r++)
            {
                var e = new byte[12];
                BinaryPrimitives.WriteUInt32LittleEndian(e, board);
                BinaryPrimitives.WriteUInt32LittleEndian(e.AsSpan(4), (uint)(1_010_000 + r));
                Put(e);
                if (used == 8)
                {
                    b.Add(0);
                    at = b.Count - 1;
                    used = 0;
                }
                if (done[r]) b[at] |= (byte)(1 << used);
                used++;
            }
        }
        return b.ToArray();
    }

    private static bool[] Done(int count, params int[] done) => Enumerable.Range(0, count).Select(done.Contains).ToArray();

    [Fact]
    public void ReadsTheSupplyBoards()
    {
        // 10 + 10 requests: the bits of the second board start in the first board's last byte
        var frame = Supply((5402214, 1, 1_000, Done(10, 9)), (5402221, 2, 2_000, Done(10, 7, 8, 9)), (0, 5, 0, []));
        Assert.True(DailyFrames.TryParseSupply(frame, out var boards));
        Assert.Equal([new KitSupply(5402214, 1, 1_000 - 86_400_000, 1_000, 10, 1), new KitSupply(5402221, 2, 2_000 - 86_400_000, 2_000, 10, 3)],
            boards);
        Assert.False(DailyFrames.TryParseSupply(frame.AsSpan(0, 100), out _));
    }

    [Fact]
    public void ReadsKinahAbyssPointsAndTheDutyBoard()
    {
        var d = new KitDaily();
        Assert.True(DailyFrames.TryApply(DailyKind.KinahToday, Two(6834, 1_765_000_000_000), 5, d, out d));
        Assert.True(DailyFrames.TryApply(DailyKind.AbyssPoints, Two(590_157, 5_500_000), 6, d, out d));
        Assert.True(DailyFrames.TryApply(DailyKind.DutyBoard, Duty(1, 5), 7, d, out d));
        Assert.Equal(new KitDaily(6834, 5, 590_157, 5_500_000, 6, 5, 7), d);
        Assert.False(DailyFrames.TryApply(DailyKind.AbyssPoints, Two(5, 0), 8, d, out _));
        Assert.False(DailyFrames.TryApply(DailyKind.DutyBoard, [1, 0, 0], 8, d, out _));
    }

    private static CounterTracker LoggedIn(string name, long at)
    {
        var t = new CounterTracker();
        t.OnFrame(true, [1, 0x04, 0x37, 0, 0, 0, 5], at);
        t.OnSelf(name, at + 50);
        return t;
    }

    [Fact]
    public void AtALogInTheFramesAreTheNextCharactersEvenTheOneBeforeTheList()
    {
        var t = LoggedIn("Aerin", 1_000);
        t.OnDaily(DailyKind.AbyssPoints, Two(331, 5_500_000), 60_000);
        t.Flush(62_000);
        Assert.Equal(331, t.Current!.Daily!.AbyssGained);

        // change of character: the Abyss points come 100 ms before the list, the rest after it
        t.OnDaily(DailyKind.AbyssPoints, Two(590_157, 5_500_000), 100_000);
        t.OnFrame(true, [1, 0x04, 0x37, 0, 0, 0, 5], 100_100);
        t.OnDaily(DailyKind.DutyBoard, Duty(1, 5), 100_100);
        t.Flush(103_000);
        t.OnSelf("Brannoc", 103_000);
        var b = t.Current!;
        Assert.Equal("Brannoc", b.Character);
        Assert.Equal(590_157, b.Daily!.AbyssGained);
        Assert.Equal(5, b.Daily.DutyDone);
        Assert.Equal(331, t.All.Single(k => k.Character == "Aerin").Daily!.AbyssGained);
    }

    [Fact]
    public void WhilePlayingAChangeGoesToTheCharacterAfterAShortWait()
    {
        var t = LoggedIn("Aerin", 1_000);
        t.OnDaily(DailyKind.KinahToday, Two(5_000, 0), 60_000);
        t.Flush(60_500);
        Assert.Equal(0, t.Current!.Daily!.KinahMs); // still waiting for a list that does not come
        t.Flush(61_600);
        Assert.Equal(5_000, t.Current!.Daily!.KinahToday);
        Assert.Equal(60_000, t.Current.Daily.KinahMs);
    }
}
