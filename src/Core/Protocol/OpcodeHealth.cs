namespace CubeRadar.Core.Protocol;

/// <summary>
/// Notices a game patch that moved the opcodes: the game talks, but its frames stay unknown to the kit's table. In our
/// captures of December 2026 the table knew 43–64 % of all frames other than the heartbeat; after a patch that moves
/// the opcodes it would know next to none (a few may land on a known opcode by chance).
/// </summary>
public sealed class OpcodeHealth
{
    /// <summary>Frames (heartbeats not counted) before the share is judged.</summary>
    public const int MinFrames = 1500;
    /// <summary>Below this share of known frames the table is taken as outdated.</summary>
    public const double MinKnown = 0.10;

    private int _frames, _known;

    /// <summary>Counts one frame of the game (capture thread).</summary>
    public void OnFrame(ushort opcode, Frame kind)
    {
        if (opcode == FrameDecoder.HeartbeatOpcode || _frames >= int.MaxValue / 2) return;
        _frames++;
        if (kind != Frame.None) _known++;
    }

    /// <summary>Starts over (a new table is in use, or a new game connection).</summary>
    public void Reset()
    {
        _frames = 0;
        _known = 0;
    }

    /// <summary>Enough frames came and hardly any is known.</summary>
    public bool Outdated
    {
        get
        {
            int frames = _frames, known = _known;
            return frames >= MinFrames && known < frames * MinKnown;
        }
    }

    /// <summary>Share of the frames so far that the table knows (NaN before the first).</summary>
    public double KnownShare => _frames == 0 ? double.NaN : (double)_known / _frames;
}
