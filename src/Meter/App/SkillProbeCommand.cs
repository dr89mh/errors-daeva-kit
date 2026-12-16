using System.Buffers.Binary;
using CubeRadar.Core.Capture;
using CubeRadar.Core.Dump;
using CubeRadar.Core.Protocol;
using DpsMeter.Meter;
using DpsMeter.Protocol;

namespace DpsMeter.App;

/// <summary><c>DaevaKit meter skillprobe &lt;file&gt; [--family 1306,1313] [--from s] [--to s] [--scan]</c> (hidden): the
/// own casts of some skill families, the own buffs with their stacks, and with <c>--scan</c> every other frame that
/// carries one of those skill codes (to find cooldown or charge frames). For setting up the class helpers after a patch.</summary>
public static class SkillProbeCommand
{
    public static int Run(string[] args, TextWriter w)
    {
        if (args.Length < 1) return 2;
        var data = GameData.Load();
        var families = (Arg(args, "--family") ?? "1306,1313,1335,1317")
            .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(uint.Parse).ToHashSet();
        var from = double.TryParse(Arg(args, "--from"), out var f) ? f : 0;
        var to = double.TryParse(Arg(args, "--to"), out var tt) ? tt : double.MaxValue;
        var scan = args.Contains("--scan");
        var allBuffs = args.Contains("--all-buffs");
        var cd = args.Contains("--cd");
        // --ambush: the Ambush helper's tracker over the recording, its state every 500 ms and when it would sound
        var ambush = args.Contains("--ambush") ? new AmbushTracker() : null;
        long lastShown = 0;
        var late = args.Contains("--late");
        var events = new List<GameEvent>();
        uint self = 0;
        long serverOffset = 0;
        long t0 = -1;
        var scanned = new Dictionary<ushort, int>();
        using var session = new DumpSession(OpcodeBook.Empty, new DumpOptions { WriteHeartbeats = false }, jsonlPath: null);
        session.Tap = (GameFlow flow, in FrameMeta meta, ReadOnlySpan<byte> body) =>
        {
            events.Clear();
            CombatDecoder.Decode(meta.Opcode, body, flow.TimeMs, events);
            if (t0 < 0) t0 = flow.TimeMs;
            var s = (flow.TimeMs - t0) / 1000.0;
            foreach (var e in events)
                if (e is SelfEvent se) self = se.Entity;
            if (Op.KindOf(meta.Opcode) == Frame.Heartbeat && body.Length == 8)
                serverOffset = System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(body) - flow.TimeMs;
            if (ambush is not null)
            {
                if (Op.KindOf(meta.Opcode) == Frame.Heartbeat && body.Length == 8 && !(late && s < from))
                    ambush.OnServerTime(System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(body), flow.TimeMs);
                // --late: the kit started at --from (no frames before it), as when it is started in the middle of a session
                if (AmbushTracker.Wants(Op.KindOf(meta.Opcode)) && !(late && s < from))
                    foreach (var e in events)
                    {
                        if (e is SelfEvent && s >= from) w.WriteLine($"{s,9:0.000} SELF  {((SelfEvent)e).Entity} ({Op.KindOf(meta.Opcode)})");
                        ambush.OnEvent(e);
                    }
                if (s < from || s > to) return;
                var now = flow.TimeMs;
                if (ambush.TakeWarning(now, 1_500)) w.WriteLine($"{s,9:0.000} SOUND Bloodlust runs out in ≤1.5 s");
                if (ambush.TakeInsigniaFull(now)) w.WriteLine($"{s,9:0.000} SOUND 5 Insignia");
                var v = ambush.View(now);
                if (now - lastShown >= 500 && (v.Stacks > 0 || v.Insignia > 0))
                {
                    lastShown = now;
                    w.WriteLine($"{s,9:0.000} VIEW  bloodlust {v.Stacks}/{v.MaxStacks} {v.RemainMs,5} of {v.DurationMs,5} ms · insignia {v.Insignia}/{v.MaxInsignia}");
                }
                return;
            }
            if (s < from || s > to) return;
            foreach (var e in events)
                switch (e)
                {
                    case CastEvent c when c.Actor == self && families.Contains(c.Skill / 10_000):
                        w.WriteLine($"{s,9:0.000} CAST  {c.Skill} {data.SkillName(c.Skill)} kind {c.Kind}{(c.Auto ? " auto" : "")}");
                        break;
                    case BuffEvent b when b.Target == self && (allBuffs || families.Contains(b.Skill / 10_000) ||
                                                                 families.Contains(b.Source / 10_000)):
                        w.WriteLine($"{s,9:0.000} BUFF  {b.Buff} {data.SkillName(b.Skill) ?? "?"} inst {b.Stack} lvl {b.Level} x {b.Extra} dur {b.DurationMs} " +
                                    $"src {b.Source} {data.SkillName(b.Source)} caster {(b.Caster == self ? "self" : b.Caster.ToString())}" +
                                    (b.Expiry > 0 && serverOffset != 0 ? $" ends in {b.Expiry - serverOffset - b.TimeMs}" : $" exp {b.Expiry} srvoff {serverOffset}"));
                        break;
                    case BuffEvent b when b.Caster == self && b.Target != self && families.Contains(b.Skill / 10_000):
                        w.WriteLine($"{s,9:0.000} DEBUF {b.Buff} {data.SkillName(b.Skill) ?? "?"} on {b.Target} inst {b.Stack} lvl {b.Level} x {b.Extra} dur {b.DurationMs}");
                        break;
                    case BuffEndEvent x when x.Target == self && (allBuffs || families.Contains(x.Buff / 100_000)):
                        w.WriteLine($"{s,9:0.000} END   {x.Buff}");
                        break;
                }
            if (cd && Op.KindOf(meta.Opcode) == Frame.Cooldowns && Cooldowns.TryRead(body, out var list))
                w.WriteLine($"{s,9:0.000} CD    " + string.Join("  ", list.Select(c => $"{c.Skill} {data.SkillName(c.Skill)} {c.RemainMs}ms")));
            if (cd && meta.Opcode is 0x0138 or 0x0638)
                w.WriteLine($"{s,9:0.000} {meta.Opcode:X4}  [{body.Length}] {Wire.Hex(body, 40)}" +
                            (body.Length >= 7 ? $"  skill@3 {BinaryPrimitives.ReadUInt32LittleEndian(body[3..])} {data.SkillName(BinaryPrimitives.ReadUInt32LittleEndian(body[3..]))}" : "") +
                            (body.Length >= 6 ? $"  skill@2 {BinaryPrimitives.ReadUInt32LittleEndian(body[2..])} {data.SkillName(BinaryPrimitives.ReadUInt32LittleEndian(body[2..]))}" : ""));
            if (!scan || self == 0) return;
            var kind = Op.KindOf(meta.Opcode);
            if (kind is Frame.Cast or Frame.Hit or Frame.Dot or Frame.Buffs or Frame.Buff or Frame.BuffEnd) return;
            // every u32 in the body that looks like a skill code of one of the families
            for (var o = 0; o + 4 <= body.Length; o++)
            {
                var v = BinaryPrimitives.ReadUInt32LittleEndian(body[o..]);
                if (v < 10_000_000 || v > 99_999_999 || !families.Contains(v / 10_000)) continue;
                if (scanned.GetValueOrDefault(meta.Opcode) >= 400) break;
                scanned[meta.Opcode] = scanned.GetValueOrDefault(meta.Opcode) + 1;
                w.WriteLine($"{s,9:0.000} FRAME {meta.Opcode:X4} {kind} [{body.Length}] @{o} {v} {data.SkillName(v)}: {Wire.Hex(body, 64)}");
                break;
            }
        };
        CaptureFileSource.ReadAll(args[0], raw => session.OnPacket(raw, "replay"));
        w.WriteLine($"self {self}");
        foreach (var (op, n) in scanned.OrderByDescending(kv => kv.Value)) w.WriteLine($"frame {op:X4} ×{n}");
        return 0;
    }

    private static string? Arg(string[] args, string name) =>
        Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}
