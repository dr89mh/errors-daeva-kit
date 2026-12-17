using CubeRadar.Core.Capture;
using CubeRadar.Core.Dump;
using CubeRadar.Core.Protocol;
using DpsMeter.Meter;
using DpsMeter.Protocol;

namespace DpsMeter.App;

/// <summary><c>DpsMeter buffprobe &lt;file&gt;</c>: what the buff frames of a recording say (for working out the protocol).</summary>
public static class BuffProbeCommand
{
    public static int Run(string[] args, TextWriter w)
    {
        if (args.Length < 1) return 2;
        var data = GameData.Load();
        var events = new List<GameEvent>();
        var players = new Dictionary<uint, string>();
        var cls = new Dictionary<uint, int>();
        var npcs = new Dictionary<uint, uint>();
        var buffs = new List<BuffEvent>();
        var ends = new List<BuffEndEvent>();
        var frames = new Dictionary<string, int>();
        // the end the server gives, on the capture clock, minus the landing (null without a heartbeat yet)
        var clock = new ServerClock();
        var serverEnds = new Dictionary<BuffEvent, long?>(ReferenceEqualityComparer.Instance);
        using var session = new DumpSession(OpcodeBook.Empty, new DumpOptions { WriteHeartbeats = false }, jsonlPath: null);
        session.Tap = (GameFlow flow, in FrameMeta meta, ReadOnlySpan<byte> body) =>
        {
            if (Op.KindOf(meta.Opcode) == Frame.Heartbeat && body.Length == 8)
                clock.OnHeartbeat(System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(body), flow.TimeMs);
            events.Clear();
            CombatDecoder.Decode(meta.Opcode, body, flow.TimeMs, events);
            if (Op.KindOf(meta.Opcode) is Frame.Buffs or Frame.Buff or Frame.BuffEnd)
            {
                // a frame that decodes to nothing does not end where its layout says
                var key = $"{meta.Opcode:X4} {(events.Count > 0 ? "ok" : "rejected")}";
                frames[key] = frames.GetValueOrDefault(key) + 1;
                if (events.Count == 0 && args.Contains("--raw")) w.WriteLine($"?? {meta.Opcode:X4} [{body.Length}] {Wire.Hex(body, 200)}");
            }
            foreach (var e in events)
                switch (e)
                {
                    case PlayerEvent p: players[p.Entity] = p.Name; break;
                    case SpawnEvent s when s.NpcCode != 0 && !s.Summonish: npcs[s.Entity] = s.NpcCode; break;
                    case CastEvent c when Skills.ClassOf(c.Skill) is > 10 and var k: cls[c.Actor] = k; break;
                    case BuffEvent b:
                        buffs.Add(b);
                        serverEnds[b] = clock.ToCapture(b.Expiry) - b.TimeMs;
                        break;
                    case BuffEndEvent x: ends.Add(x); break;
                }
        };
        CaptureFileSource.ReadAll(args[0], raw => session.OnPacket(raw, "replay"));
        foreach (var (k, v) in frames.OrderBy(kv => kv.Key)) w.WriteLine($"{k,-28} {v,10:#,0}");
        w.WriteLine($"buff events {buffs.Count:#,0}, end events {ends.Count:#,0}");

        string Who(uint id) => players.TryGetValue(id, out var n) ? $"P:{ClassInfo.Tag(cls.GetValueOrDefault(id))}"
            : npcs.TryGetValue(id, out var c) ? (data.IsBoss(c) ? "BOSS" : "NPC") : cls.ContainsKey(id) ? $"p?{ClassInfo.Tag(cls[id])}" : "?";

        // --targets <effect id>: every landing of one effect with its target and caster
        if (Array.IndexOf(args, "--targets") is var ti and >= 0 && uint.TryParse(args.ElementAtOrDefault(ti + 1), out var only))
        {
            foreach (var b in buffs.Where(b => b.Buff == only))
                w.WriteLine($"{b.TimeMs,14} target {b.Target,8} {Who(b.Target),-8} caster {b.Caster,8} {Who(b.Caster),-8} inst {b.Stack,6} dur {b.DurationMs}" +
                            (serverEnds[b] is { } left ? $"  server: ends in {left}" : ""));
            return 0;
        }

        var groups = buffs.GroupBy(b => b.Buff).OrderByDescending(g => g.Count()).ToList();
        w.WriteLine($"distinct effect ids {groups.Count}");
        foreach (var g in groups.Take(int.TryParse(args.ElementAtOrDefault(1), out var top) ? top : 80))
        {
            var b = g.First();
            var name = data.SkillName(b.Skill) ?? data.SkillName(b.Buff) ?? "?";
            var targets = string.Join(",", g.GroupBy(x => Who(x.Target)).Select(t => $"{t.Key}×{t.Count()}"));
            var casters = string.Join(",", g.GroupBy(x => Who(x.Caster)).Select(t => $"{t.Key}×{t.Count()}"));
            var dur = g.Where(x => x.DurationMs >= 0).Select(x => x.DurationMs).DefaultIfEmpty(-1).Average();
            var self = g.Count(x => x.Caster == x.Target);
            var endCount = ends.Count(x => x.Buff == g.Key);
            w.WriteLine($"{g.Key,11} {name,-30} ×{g.Count(),-5} dur {dur / 1000,6:0.0}s  self {self,-4} ends {endCount,-4} " +
                        $"src {g.Select(x => x.Source).Distinct().Count()}  T[{targets}]  C[{casters}]");
        }
        return 0;
    }
}
