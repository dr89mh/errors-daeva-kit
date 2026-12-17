namespace DpsMeter.Meter;

/// <summary>
/// The game server's clock, from the heartbeat (<c>00 36</c>: 8 bytes, the server's time in Unix ms, every 50 ms), to turn
/// times the server sends (the end of a buff) into the capture clock. A heartbeat held up on the way (a lag spike: up to
/// 1.5 s on the raid of 14.12.26) makes the server look behind; the least held-up heartbeat of the last ten seconds counts.
/// Not thread-safe: the owner locks.
/// </summary>
public sealed class ServerClock
{
    private const long WindowMs = 10_000;
    /// <summary>(capture time, server minus capture) of the recent heartbeats, the best offset first.</summary>
    private readonly LinkedList<(long At, long Offset)> _best = new();

    /// <summary>Server time minus capture time (0: no heartbeat yet).</summary>
    public long Offset => _best.First?.Value.Offset ?? 0;

    public bool Known => _best.Count > 0;

    public void OnHeartbeat(long serverMs, long captureMs)
    {
        if (serverMs is < 1_000_000_000_000 or > 10_000_000_000_000) return;
        var offset = serverMs - captureMs;
        // a monotone queue: the front is the largest offset of the window
        while (_best.Last is { } last && last.Value.Offset <= offset) _best.RemoveLast();
        _best.AddLast((captureMs, offset));
        while (_best.First is { } first && first.Value.At < captureMs - WindowMs) _best.RemoveFirst();
    }

    /// <summary>A server time on the capture clock, null while the clock is not known (or for no time).</summary>
    public long? ToCapture(long serverMs) => Known && serverMs > 0 ? serverMs - Offset : null;

    public void Reset() => _best.Clear();
}
