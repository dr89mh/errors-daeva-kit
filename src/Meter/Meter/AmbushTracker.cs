using CubeRadar.Core.Protocol;
using DpsMeter.Protocol;

namespace DpsMeter.Meter;

/// <summary>What the Ambush helper shows at one moment.</summary>
/// <param name="Known">Bloodlust has been seen since the kit started (before that the box says "press Ambush").</param>
/// <param name="Stacks">Bloodlust stacks up now.</param>
/// <param name="RemainMs">Time until the next stack runs out (0 when none is up).</param>
/// <param name="DurationMs">Full time of that stack since its last refresh, for the bar.</param>
/// <param name="Insignia">Insignia stacks up now.</param>
/// <param name="LastCastMs">Last own cast of any skill (for "only in fights"), 0 when none.</param>
public readonly record struct AmbushView(bool Known, int Stacks, int MaxStacks, long RemainMs, long DurationMs, int Insignia,
    int MaxInsignia, long LastCastMs);

/// <summary>
/// The Assassin's Bloodlust and Insignia stacks (season 2; Bloodlust in the Global client, Killing Intent in some guides;
/// KR names 살의 and 문양). Only reads what the game sends
/// about the user's own character: the own casts and buffs. It never presses anything; the overlay shows the state and
/// warns before Bloodlust runs out. Thread-safe: fed on the capture thread, read on the UI thread.
///
/// Worked out on the Global recording of 16.12.26 (season 2, first day): Bloodlust is the effect 130000021 on the
/// user, 7 s, one stack from Savage Fang or Ambush; every Ambush sets all stacks up to 7 s from then and adds one (three
/// at most). Insignia is 130000011 on the user, 15 s each, five at most; Insignia Explosion uses them all up without an
/// end frame. Every stack is an instance of its own (<see cref="BuffEvent.Stack"/> is the instance number). The game
/// sends nothing about Ambush's cooldown or charges, so the helper shows none.
/// </summary>
public sealed class AmbushTracker
{
    public const int Assassin = 13;
    /// <summary>Ambush: skill codes 1306xxxx.</summary>
    public const uint AmbushFamily = 1306;
    /// <summary>Insignia Explosion: skill codes 1313xxxx.</summary>
    public const uint ExplosionFamily = 1313;
    /// <summary>Surging Bloodlust (1317xxxx): the game data's name for Bloodlust, in case its effect gets an id there.</summary>
    public const uint BloodlustFamily = 1317;
    /// <summary>Bloodlust (season 2, 16.12.26).</summary>
    public const uint IntentBuff = 130000021;
    /// <summary>Insignia (season 2, 16.12.26).</summary>
    public const uint InsigniaBuff = 130000011;
    public const int MaxStacks = 3;
    public const int MaxInsignia = 5;

    private readonly object _gate = new();
    private uint _self;
    private bool _known;
    /// <summary>Bloodlust up now, per instance (game time, ms).</summary>
    private readonly Dictionary<uint, Span> _intent = new();
    /// <summary>Insignia up now, per instance.</summary>
    private readonly Dictionary<uint, Span> _insignia = new();

    /// <summary>One stack: its first start, its last refresh and its end.</summary>
    private readonly record struct Span(long First, long Refresh, long End);
    private long _lastCast;
    private long _warnedEnd;
    private bool _fiveTaken;
    /// <summary>Server clock minus capture clock, from the heartbeat (0 = not known yet).</summary>
    private long _serverOffset;

    /// <summary>The frames the tracker needs, decoded with <see cref="CombatDecoder"/> (and the heartbeat:
    /// <see cref="OnServerTime"/>).</summary>
    public static bool Wants(Frame kind) => kind is Frame.SelfInfo or Frame.UserState or Frame.Cast or Frame.Buffs or
        Frame.Buff or Frame.BuffEnd;

    /// <summary>The user's own buff. No upper limit on the time: the game's duration counts from a stack's first start, so a
    /// stack kept up for a minute says more than 60 s.</summary>
    private static bool Mine(BuffEvent b, uint self) =>
        self != 0 && b.Target == self && (b.Caster == self || b.Caster == 0) && b.DurationMs >= 1_000;

    /// <summary>Bloodlust: the user's own buff 130000021 (or one of the Surging Bloodlust family, up to a minute).</summary>
    public static bool IsIntent(BuffEvent b, uint self) =>
        Mine(b, self) && (b.Buff == IntentBuff || b.Skill / 10_000 == BloodlustFamily && b.DurationMs <= 60_000);

    public static bool IsInsignia(BuffEvent b, uint self) => Mine(b, self) && b.Buff == InsigniaBuff;

    /// <summary>The heartbeat (<c>00 36</c>, every 50 ms): the server's clock, to turn a buff's end (server time) into the
    /// capture clock.</summary>
    public void OnServerTime(long serverMs, long packetMs)
    {
        if (serverMs is < 1_000_000_000_000 or > 10_000_000_000_000) return;
        lock (_gate) _serverOffset = serverMs - packetMs;
    }

    public void OnEvent(GameEvent e)
    {
        lock (_gate)
            switch (e)
            {
                case SelfEvent s:
                    if (s.Entity != _self)
                    {
                        // a new character or instance: the old buffs are gone
                        _intent.Clear();
                        _insignia.Clear();
                    }
                    _self = s.Entity;
                    break;
                case CastEvent c when c.Actor == _self && _self != 0:
                    _lastCast = c.TimeMs;
                    if (c.Skill / 10_000 == ExplosionFamily && !c.Auto) _insignia.Clear();
                    break;
                case BuffEvent b when IsIntent(b, _self):
                    _known = true;
                    Land(_intent, b, _serverOffset);
                    break;
                case BuffEvent b when IsInsignia(b, _self):
                    Land(_insignia, b, _serverOffset);
                    break;
                case BuffEndEvent x when x.Target == _self && _self != 0:
                    if (x.Buff == IntentBuff || x.Buff / 100_000 == BloodlustFamily) _intent.Clear();
                    if (x.Buff == InsigniaBuff) _insignia.Clear();
                    break;
            }
    }

    /// <summary>A stack landed or was refreshed. Its end comes with it in server time (always 7 s after a refresh for
    /// Bloodlust); with the heartbeat's clock that is exact. The game's duration counts from the stack's first start (a
    /// refresh after 5.85 s of a 7 s stack says 12,851 ms): without the heartbeat the end is the first start plus it, which
    /// is wrong for a stack that started before the kit (16.12.: 8 s too long after a start of the kit in the game).</summary>
    private static void Land(Dictionary<uint, Span> stacks, BuffEvent b, long serverOffset)
    {
        if (serverOffset != 0 && b.Expiry > 0)
        {
            var at = b.Expiry - serverOffset;
            if (at > b.TimeMs - 1_000 && at - b.TimeMs <= b.DurationMs + 1_000)
            {
                stacks[b.Stack] = new Span(b.TimeMs, b.TimeMs, Math.Max(at, b.TimeMs + 1));
                return;
            }
        }
        var first = stacks.TryGetValue(b.Stack, out var was) && was.End > b.TimeMs ? was.First : b.TimeMs;
        var end = first + b.DurationMs;
        if (end <= b.TimeMs) (first, end) = (b.TimeMs, b.TimeMs + b.DurationMs); // not the stack we knew
        stacks[b.Stack] = new Span(first, b.TimeMs, end);
    }

    public AmbushView View(long now)
    {
        lock (_gate)
        {
            Prune(now);
            var stacks = Math.Min(_intent.Count, MaxStacks);
            var next = _intent.Values.OrderBy(v => v.End).FirstOrDefault();
            return new AmbushView(_known, stacks, MaxStacks, stacks > 0 ? next.End - now : 0, stacks > 0 ? next.End - next.Refresh : 0,
                Math.Min(_insignia.Count, MaxInsignia), MaxInsignia, _lastCast);
        }
    }

    private void Prune(long now)
    {
        foreach (var key in _intent.Where(kv => kv.Value.End <= now).Select(kv => kv.Key).ToList()) _intent.Remove(key);
        foreach (var key in _insignia.Where(kv => kv.Value.End <= now).Select(kv => kv.Key).ToList()) _insignia.Remove(key);
    }

    /// <summary>True once per run-out when Bloodlust has <paramref name="leadMs"/> or less left (the warning sound).
    /// A stack that lasts hardly longer than the lead gives none (it would sound right after the press).</summary>
    public bool TakeWarning(long now, long leadMs)
    {
        lock (_gate)
        {
            Prune(now);
            var due = _intent.Values.Where(v => v.End - now <= leadMs && v.End - v.Refresh >= leadMs + 500)
                .Select(v => v.End).DefaultIfEmpty(0).Max();
            // stacks of one press end within a few ms of each other (16.12.: 851.591 and 851.592): one sound for them
            if (due == 0 || due <= _warnedEnd + 500) return false;
            _warnedEnd = due;
            return true;
        }
    }

    /// <summary>True once each time the Insignia stacks reach five (the optional "Insignia full" sound).</summary>
    public bool TakeInsigniaFull(long now)
    {
        lock (_gate)
        {
            Prune(now);
            var full = _insignia.Count >= MaxInsignia;
            if (!full)
            {
                _fiveTaken = false;
                return false;
            }
            if (_fiveTaken) return false;
            _fiveTaken = true;
            return true;
        }
    }
}
