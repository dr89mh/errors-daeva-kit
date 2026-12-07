using System.Diagnostics;
using CubeRadar.Core.Capture;
using CubeRadar.Core.Dump;
using CubeRadar.Core.Protocol;
using DpsMeter.Meter;
using DpsMeter.Protocol;
using SharpPcap;

namespace DpsMeter.App;

/// <summary>Packets → TCP streams → game frames (Cube Radar core) → <see cref="GameEvent"/>s → <see cref="MeterEngine"/>.</summary>
public sealed class Pipeline : IDisposable
{
    private readonly MeterEngine _engine;
    private readonly DumpSession _session;
    private readonly List<GameEvent> _events = new();

    public Pipeline(MeterEngine engine, bool tickWithPackets = false)
    {
        _engine = engine;
        TickWithPackets = tickWithPackets;
        _session = new DumpSession(OpcodeBook.Empty, new DumpOptions { WriteHeartbeats = false }, jsonlPath: null);
        _session.Tap = (GameFlow flow, in FrameMeta meta, ReadOnlySpan<byte> body) =>
        {
            _events.Clear();
            CombatDecoder.Decode(meta.Opcode, body, flow.TimeMs, _events);
            foreach (var e in _events)
            {
                if (e is PongEvent pong)
                {
                    if (!TickWithPackets && Live) Ping.OnPong(pong.Echoed);
                    continue;
                }
                _engine.OnEvent(e);
            }
        };
        _session.FlowLocked += _ => Connected = true;
    }

    /// <summary>Replay / report: advance the engine clock with every packet instead of a wall clock.</summary>
    public bool TickWithPackets { get; }

    /// <summary>Packets come from the network card of this PC (not from a file): only then the ping means something.</summary>
    public bool Live { get; init; }

    /// <summary>Round trip to the game server, from the ping the client sends every 10 s.</summary>
    public PingMeter Ping { get; } = new();

    /// <summary>A game stream has been recognised.</summary>
    public bool Connected { get; private set; }

    public long Packets => _session.Packets;

    public long LastPacketMs => _session.LastPacketMs;

    public void OnPacket(RawCapture raw, string iface, string? desc = null)
    {
        try
        {
            _session.OnPacket(raw, iface, desc);
            if (TickWithPackets) _engine.Tick((long)raw.Timeval.Seconds * 1000 + (long)raw.Timeval.MicroSeconds / 1000);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorLog.Write("packet", ex); // one bad packet must not stop the capture thread
        }
    }

    /// <summary>Feeds a capture file. <paramref name="speed"/> 0 = as fast as possible, 1 = real time.</summary>
    public static Task Replay(Pipeline p, string path, double speed, ReplayClock clock, CancellationToken ct) => Task.Run(() =>
    {
        var real = Stopwatch.StartNew();
        long? first = null;
        CaptureFileSource.ReadAll(path, raw =>
        {
            var ms = (long)raw.Timeval.Seconds * 1000 + (long)raw.Timeval.MicroSeconds / 1000;
            if (first is null)
            {
                first = ms;
                clock.Start(ms, speed);
            }
            if (speed > 0)
            {
                var wait = (ms - first.Value) / speed - real.ElapsedMilliseconds;
                if (wait > 1) ct.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(Math.Min(wait, 60_000)));
            }
            p.OnPacket(raw, "replay");
        }, ct);
        clock.Finished = true;
    }, ct);

    public void Dispose() => _session.Dispose();
}

/// <summary>The engine clock: wall clock live, capture time during a replay (0 until the first packet).</summary>
public sealed class ReplayClock(bool live)
{
    private readonly Stopwatch _real = new();
    private long _firstMs;
    private double _speed = 1;
    private bool _started;

    public bool Live { get; } = live;

    public volatile bool Finished;

    public void Start(long firstPacketMs, double speed)
    {
        _firstMs = firstPacketMs;
        _speed = speed <= 0 ? 1 : speed;
        _real.Restart();
        _started = true;
    }

    public long Now() => Live
        ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        : _started ? _firstMs + (long)(_real.ElapsedMilliseconds * _speed) : 0;
}

/// <summary>
/// The game client pings the server every 10 s with its own clock in it (milliseconds of the Windows performance counter
/// plus 2^24 seconds); the server's answer (<c>03 36</c>) carries it back. Now minus the echoed time is the round trip.
/// Only for the PC the game runs on: a replay or another PC has a different clock.
/// </summary>
public sealed class PingMeter
{
    private const long Offset = 16_777_216_000;
    private double _smooth = double.NaN;
    private long _lastTick;

    /// <summary>Round trip in milliseconds (smoothed), NaN when unknown or older than 30 s.</summary>
    public double Ms => Environment.TickCount64 - Volatile.Read(ref _lastTick) < 30_000 ? _smooth : double.NaN;

    /// <summary>The last raw value (diagnostics).</summary>
    public double Last { get; private set; } = double.NaN;

    public void OnPong(long echoed)
    {
        var now = Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency + Offset;
        var rtt = now - echoed;
        if (rtt is < 1 or > 1000) return; // another clock (an older client, another PC): show nothing
        Last = rtt;
        _smooth = double.IsNaN(_smooth) ? rtt : _smooth + 0.25 * (rtt - _smooth);
        Volatile.Write(ref _lastTick, Environment.TickCount64);
    }
}
