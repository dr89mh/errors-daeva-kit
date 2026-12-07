namespace DpsMeter.Protocol;

/// <summary>
/// Combat power (CP) of the players. Layouts as in ZDYoung0519/NOIA2 (GPL-3.0), checked against our own raid captures:
/// <list type="bullet">
/// <item>player info (<c>45 36</c>): after the last <c>F4 CB 1F</c>, two u32 and the CP as u64 (sometimes one byte
/// later);</item>
/// <item>own info (<c>33 36</c>): after that marker the CP and a second, slightly higher value, each as u64;</item>
/// <item><c>56 36</c>: the own CP as u32 at the start, sent again whenever it changes.</item>
/// </list>
/// </summary>
public static class PowerMessages
{
    private static ReadOnlySpan<byte> Marker => [0xF4, 0xCB, 0x1F];

    private static bool Plausible(long v) => v is >= 1_000 and <= 10_000_000;

    /// <summary>CP of another player from its info frame, 0 if not found.</summary>
    public static long OfPlayer(ReadOnlySpan<byte> b)
    {
        var m = b.LastIndexOf(Marker);
        if (m < 0) return 0;
        for (var o = m + 11; o <= m + 14 && o + 8 <= b.Length; o++)
        {
            var v = BitConverter.ToUInt32(b[o..]);
            if (Plausible(v) && BitConverter.ToUInt32(b[(o + 4)..]) == 0) return v;
        }
        return 0;
    }

    /// <summary>Own CP from the own info frame: the first pair "CP, 0, about the same, 0" after the marker.</summary>
    public static long OfSelf(ReadOnlySpan<byte> b)
    {
        var m = b.LastIndexOf(Marker);
        if (m < 0) return 0;
        for (var o = m + 11; o <= m + 200 && o + 16 <= b.Length; o++)
        {
            long v = BitConverter.ToUInt32(b[o..]);
            if (!Plausible(v) || BitConverter.ToUInt32(b[(o + 4)..]) != 0 || BitConverter.ToUInt32(b[(o + 12)..]) != 0) continue;
            long v2 = BitConverter.ToUInt32(b[(o + 8)..]);
            if (v2 >= v && v2 <= v + v / 10) return v;
        }
        return 0;
    }

    /// <summary>Own CP from <c>56 36</c>, 0 if implausible.</summary>
    public static long OfPowerFrame(ReadOnlySpan<byte> b) =>
        b.Length >= 4 && BitConverter.ToUInt32(b) is var v && Plausible(v) ? v : 0;
}
