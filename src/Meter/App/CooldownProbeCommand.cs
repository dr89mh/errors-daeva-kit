using System.Globalization;
using CubeRadar.Core.Capture;
using CubeRadar.Core.Dump;
using CubeRadar.Core.Protocol;
using DpsMeter.Meter;
using DpsMeter.Protocol;

namespace DpsMeter.App;

/// <summary><c>DaevaKit meter cdprobe &lt;file…&gt; [--trace 13060000] [--casts] [--hex] [--seen file.json]</c> (hidden): the cooldown
/// icons' tracker over recordings, as the kit sees it live: per own skill the casts, the uses and the cooldown the game
/// started. <c>--trace</c> prints one skill's casts and frames with the icon's state right after each; <c>--casts</c> every
/// own cast with its cooldown fields (<c>--hex</c>: and the frame). <c>--seen</c> writes what was seen.</summary>
public static class CooldownProbeCommand
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static int Run(string[] args, TextWriter w)
    {
        var files = args.TakeWhile(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
        if (files.Count == 0) return 2;
        var data = GameData.Load();
        var tracker = new CooldownTracker();
        var trace = uint.TryParse(Arg(args, "--trace"), out var tr) ? tr : 0;
        var casts = args.Contains("--casts");
        var hex = args.Contains("--hex");
        uint self = 0;
        int full = 0, partial = 0;
        var events = new List<GameEvent>();
        foreach (var file in files)
        {
            long t0 = -1;
            using var session = new DumpSession(OpcodeBook.Empty, new DumpOptions { WriteHeartbeats = false }, jsonlPath: null);
            session.Tap = (GameFlow flow, in FrameMeta meta, ReadOnlySpan<byte> body) =>
            {
                if (t0 < 0) t0 = flow.TimeMs;
                var s = ((flow.TimeMs - t0) / 1000.0).ToString("0.000", Inv).PadLeft(9);
                var kind = Op.KindOf(meta.Opcode);
                if (kind == Frame.Cooldowns && Cooldowns.TryRead(body, out var list))
                {
                    tracker.OnCooldowns(list, flow.TimeMs);
                    foreach (var c in list.Where(c => trace != 0 && CooldownTracker.FamilyOf(c.Skill) == trace))
                        w.WriteLine($"{s} FRAME  {c.RemainMs,6} ms left  → {Show(tracker.View(trace, flow.TimeMs))}");
                    return;
                }
                if (kind == Frame.Charges && Charges.TryRead(body, out var ch))
                {
                    tracker.OnCharges(ch, flow.TimeMs);
                    if (casts || trace != 0 && CooldownTracker.FamilyOf(ch.Skill) == trace)
                        w.WriteLine($"{s} CHARGE {ch.Skill} ready {ch.Count} next {(ch.RemainMs < 0 ? "–" : ch.RemainMs)}" +
                                    (trace != 0 ? $"  → {Show(tracker.View(trace, flow.TimeMs))}" : ""));
                    return;
                }
                if (!CooldownTracker.Wants(kind)) return;
                events.Clear();
                CombatDecoder.Decode(meta.Opcode, body, flow.TimeMs, events);
                foreach (var e in events)
                {
                    tracker.OnEvent(e);
                    if (e is SelfEvent se) self = se.Entity;
                    if (e is not CastEvent k || k.Actor != self || self == 0) continue;
                    if (k.Full) full++;
                    else partial++;
                    var traced = trace != 0 && CooldownTracker.FamilyOf(k.Skill) == trace && (k.CooldownMs > 0 || k.Charges >= 0 || k.RechargeMs > 0);
                    if (casts || traced)
                        w.WriteLine($"{s} CAST   {k.Skill} {Trim(data.SkillName(k.Skill) ?? "?"),-22} kind {k.Kind}" +
                                    (k.Full ? $" cd {k.CooldownMs} charges {k.Charges} recharge {k.RechargeMs}" : " (tail unread)") +
                                    (traced ? $"  → {Show(tracker.View(trace, flow.TimeMs))}" : "") +
                                    (hex ? $"  [{Convert.ToHexString(body)}]" : ""));
                }
            };
            CaptureFileSource.ReadAll(file, raw => session.OnPacket(raw, "replay"));
        }
        w.WriteLine($"own casts read to the end: {full}, not: {partial}");
        w.WriteLine($"class {tracker.Class}");
        w.WriteLine($"{"code",-9} {"skill",-22} {"uses",4} {"casts",6} {"cooldown",8}");
        foreach (var s in tracker.Seen().OrderBy(s => s.Code))
            w.WriteLine($"{s.Code,-9} {Trim(data.SkillName(s.Family) ?? data.SkillName(s.Code) ?? "?"),-22} {s.Uses,4} {s.Casts,6} {Sec(s.CooldownMs),8}");
        if (Arg(args, "--seen") is { } path) tracker.SaveSeen(path);
        return 0;
    }

    private static string Show(CooldownState v) =>
        $"{v.Charges}/{v.Uses} " + (!v.Known ? "not seen" : v.RemainMs > 0 ? $"{Sec(v.RemainMs)} left" : "ready") + $" (cd {Sec(v.CooldownMs)})";

    private static string Sec(long ms) => ms > 0 ? (ms / 1000.0).ToString("0.00", Inv) : "–";

    private static string Trim(string s) => s.Length > 22 ? s[..21] + "…" : s;

    private static string? Arg(string[] args, string name) =>
        Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}
