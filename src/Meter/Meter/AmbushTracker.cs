using CubeRadar.Core.Protocol;
using DpsMeter.Protocol;

namespace DpsMeter.Meter;

/// <summary>What the Ambush helper shows at one moment.</summary>
/// <param name="Known">Bloodlust has been seen since the kit started (before that the box says "press Ambush").</param>
/// <param name="Stacks">Bloodlust stacks up now.</param>
/// <param name="RemainMs">Time until the next stack runs out (0 when none is up).</param>
/// <param name="DurationMs">Full time of that stack since its last refresh, for the bar.</param>
/// <param name="LastCastMs">Last own cast of any skill (for "only in fights"), 0 when none.</param>
public readonly record struct AmbushView(bool Known, int Stacks, int MaxStacks, long RemainMs, long DurationMs, long LastCastMs);

/// <summary>
/// The Assassin's Bloodlust stacks (season 2; Bloodlust in the Global client, Killing Intent in some guides; KR 살의).
/// Only reads what the game sends
/// about the user's own character: the own casts and buffs. It never presses anything; the overlay shows the state and
/// warns before Bloodlust runs out. Thread-safe: fed on the capture thread, read on the UI thread.
///
/// Worked out on the Global recording of 16.12.26 (season 2, first day): Bloodlust is the effect 130000021 on the
/// user, 7 s, one stack from Savage Fang or Ambush; every Ambush sets all stacks up to 7 s from then and adds one (three
/// at most). Every stack is an instance of its own (<see cref="BuffEvent.Stack"/> is the instance number). The game
/// sends nothing about Ambush's cooldown or charges, so the helper shows none. Insignia (130000011 on the user, 15 s
/// each, five at most, all used up by Insignia Explosion without an end frame; KR 문양) is only counted by the meter
/// (Buffs received): the helper showed it until 17.12.26, but it stacks so fast that nobody needs to watch it.
/// Since 18.12.26 the kit's box (the buff alerts) uses <see cref="BuffTracker"/> for every own buff; this one is kept for
/// <c>skillprobe --ambush</c> and its tests (both share <see cref="BuffStacks"/>).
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
    /// <summary>Insignia (season 2, 16.12.26); the meter's Buffs received, not the helper.</summary>
    public const uint InsigniaBuff = 130000011;
    public const int MaxStacks = 3;

    private readonly object _gate = new();
    private uint _self;
    private bool _known;
    /// <summary>Bloodlust up now, per instance (game time, ms).</summary>
    private readonly BuffStacks _intent = new();
    private long _lastCast;
    /// <summary>The server's clock, from the heartbeat.</summary>
    private readonly ServerClock _clock = new();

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

    /// <summary>The heartbeat (<c>00 36</c>, every 50 ms): the server's clock, to turn a buff's end (server time) into the
    /// capture clock.</summary>
    public void OnServerTime(long serverMs, long packetMs)
    {
        lock (_gate) _clock.OnHeartbeat(serverMs, packetMs);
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
                    }
                    _self = s.Entity;
                    break;
                case CastEvent c when c.Actor == _self && _self != 0:
                    _lastCast = c.TimeMs;
                    break;
                case BuffEvent b when IsIntent(b, _self):
                    _known = true;
                    _intent.Land(b, _clock);
                    break;
                case BuffEndEvent x when x.Target == _self && _self != 0:
                    if (x.Buff == IntentBuff || x.Buff / 100_000 == BloodlustFamily) _intent.Clear();
                    break;
            }
    }

    public AmbushView View(long now)
    {
        lock (_gate)
        {
            var s = _intent.View(now, MaxStacks);
            return new AmbushView(_known, s.Stacks, MaxStacks, s.RemainMs, s.DurationMs, _lastCast);
        }
    }

    /// <summary>True once per run-out when Bloodlust has <paramref name="leadMs"/> or less left (the warning sound).
    /// A stack that lasts hardly longer than the lead gives none (it would sound right after the press).</summary>
    public bool TakeWarning(long now, long leadMs)
    {
        lock (_gate) return _intent.TakeWarning(now, leadMs);
    }
}
