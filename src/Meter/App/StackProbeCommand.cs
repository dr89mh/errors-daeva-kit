using CubeRadar.Core.Capture;
using CubeRadar.Core.Dump;
using CubeRadar.Core.Protocol;
using DpsMeter.Meter;
using DpsMeter.Protocol;

namespace DpsMeter.App;

/// <summary><c>DaevaKit meter stackprobe &lt;file.pcapng …&gt; [--min 20] [--class ASN]</c> (hidden): every player's own
/// buffs (on themselves, from themselves) per class: how many instances are up at once (stacks), how long they last, how
/// often they ran out and came back within a few seconds (a buff the player keeps up). For finding the buffs and stacks
/// worth a warning (the buff alerts) after a patch.</summary>
public static class StackProbeCommand
{
    private sealed class Stat
    {
        public int Landings;
        public int NewInstances;
        public readonly HashSet<uint> Players = [];
        public readonly Dictionary<int, int> Concurrent = new();
        public readonly HashSet<byte> Levels = [];
        public readonly HashSet<long> Extras = [];
        public readonly List<long> Durations = [];
        /// <summary>Gaps (ms) between "all instances gone" and the next landing, when under 30 s.</summary>
        public readonly List<long> Gaps = [];
        /// <summary>Time with at least one instance up, per player.</summary>
        public readonly Dictionary<uint, long> UpMs = new();
        public int EarlyEnds;
        public int Bursts;
        public int Partial;
    }

    public static int Run(string[] args, TextWriter w)
    {
        var files = args.Where(a => a.EndsWith(".pcapng", StringComparison.OrdinalIgnoreCase)).ToList();
        if (files.Count == 0) return 2;
        var min = int.TryParse(Arg(args, "--min"), out var m) ? m : 20;
        var onlyClass = Arg(args, "--class");
        // --trace <effect id>: every landing of one effect (the first 400), to see how its stacks come and go
        var trace = uint.TryParse(Arg(args, "--trace"), out var tr) ? tr : 0;
        var traced = 0;
        var data = GameData.Load();
        var stats = new Dictionary<(int Cls, uint Buff), Stat>();
        var clsCount = new Dictionary<int, HashSet<string>>();
        var castSpan = new Dictionary<uint, (long First, long Last)>();
        foreach (var file in files)
        {
            var events = new List<GameEvent>();
            var players = new Dictionary<uint, string>();
            var cls = new Dictionary<uint, int>();
            var clock = new ServerClock();
            // per (player, buff): instance -> end; and when the last instance went
            var live = new Dictionary<(uint P, uint B), Dictionary<uint, long>>();
            var upSince = new Dictionary<(uint P, uint B), long>();
            var goneAt = new Dictionary<(uint P, uint B), long>();
            var spans = new Dictionary<uint, (long First, long Last)>();
            var burst = new Dictionary<(uint P, uint B), (long At, HashSet<uint> Live, HashSet<uint> Touched)>();

            void Close((uint P, uint B) key, long now)
            {
                if (!live.TryGetValue(key, out var inst)) return;
                var end = inst.Count == 0 ? now : Math.Min(now, inst.Values.Max());
                if (upSince.Remove(key, out var since) && cls.TryGetValue(key.P, out var k) && stats.TryGetValue((k, key.B), out var st))
                    st.UpMs[key.P] = st.UpMs.GetValueOrDefault(key.P) + Math.Max(0, end - since);
                goneAt[key] = end;
                inst.Clear();
            }

            using var session = new DumpSession(OpcodeBook.Empty, new DumpOptions { WriteHeartbeats = false }, jsonlPath: null);
            session.Tap = (GameFlow flow, in FrameMeta meta, ReadOnlySpan<byte> body) =>
            {
                if (Op.KindOf(meta.Opcode) == Frame.Heartbeat && body.Length == 8)
                    clock.OnHeartbeat(System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(body), flow.TimeMs);
                events.Clear();
                CombatDecoder.Decode(meta.Opcode, body, flow.TimeMs, events);
                foreach (var e in events)
                    switch (e)
                    {
                        case PlayerEvent p:
                            players[p.Entity] = p.Name;
                            if (ClassInfo.FromRecord(p.PcId, p.Faction) is > 0 and var rc) cls[p.Entity] = rc;
                            break;
                        case CastEvent c when Skills.ClassOf(c.Skill) is > 10 and var k:
                            if (!cls.ContainsKey(c.Actor)) cls[c.Actor] = k;
                            spans[c.Actor] = spans.TryGetValue(c.Actor, out var sp) ? (sp.First, c.TimeMs) : (c.TimeMs, c.TimeMs);
                            break;
                        case BuffEvent b when b.Target == b.Caster && players.ContainsKey(b.Target) && cls.TryGetValue(b.Target, out var pk):
                        {
                            if (onlyClass is not null && !ClassInfo.Tag(pk).Equals(onlyClass, StringComparison.OrdinalIgnoreCase)) break;
                            var key = (b.Target, b.Buff);
                            if (!stats.TryGetValue((pk, b.Buff), out var st)) stats[(pk, b.Buff)] = st = new Stat();
                            if (!live.TryGetValue(key, out var inst)) live[key] = inst = new Dictionary<uint, long>();
                            // what ran out before this landing
                            if (inst.Count > 0)
                            {
                                var ended = inst.Where(kv => kv.Value <= b.TimeMs).ToList();
                                if (ended.Count == inst.Count)
                                {
                                    var last = ended.Max(kv => kv.Value);
                                    if (upSince.Remove(key, out var since))
                                        st.UpMs[b.Target] = st.UpMs.GetValueOrDefault(b.Target) + Math.Max(0, last - since);
                                    goneAt[key] = last;
                                }
                                foreach (var x in ended) inst.Remove(x.Key);
                            }
                            if (inst.Count == 0)
                            {
                                if (goneAt.TryGetValue(key, out var gone) && b.TimeMs - gone is >= 0 and < 30_000) st.Gaps.Add(b.TimeMs - gone);
                                upSince[key] = b.TimeMs;
                            }
                            var end = clock.ToCapture(b.Expiry) is { } at && at > b.TimeMs - 1_000 && at - b.TimeMs <= b.DurationMs + 1_000
                                ? at
                                : b.TimeMs + Math.Max(0, b.DurationMs);
                            // bursts: the landings of one player and buff at one time; partial = a live stack left out
                            if (!burst.TryGetValue(key, out var bu) || bu.At != b.TimeMs)
                            {
                                if (bu.At != 0 && bu.Live.Except(bu.Touched).Any()) st.Partial++;
                                if (bu.At != 0) st.Bursts++;
                                burst[key] = bu = (b.TimeMs, inst.Keys.ToHashSet(), []);
                            }
                            bu.Touched.Add(b.Stack);
                            if (!inst.ContainsKey(b.Stack)) st.NewInstances++;
                            inst[b.Stack] = Math.Max(end, b.TimeMs + 1);
                            if (trace == b.Buff && traced++ < 400)
                                w.WriteLine($"{b.TimeMs,14} P{b.Target,-8} inst {b.Stack,-6} up {inst.Count,2}  ends in {end - b.TimeMs,6}  dur {b.DurationMs,6}  " +
                                            $"others end in [{string.Join(",", inst.Where(kv => kv.Key != b.Stack).Select(kv => kv.Value - b.TimeMs).Order())}]");
                            st.Landings++;
                            st.Players.Add(b.Target);
                            st.Concurrent[inst.Count] = st.Concurrent.GetValueOrDefault(inst.Count) + 1;
                            st.Levels.Add(b.Level);
                            if (st.Extras.Count < 12) st.Extras.Add(b.Extra);
                            st.Durations.Add(end - b.TimeMs);
                            break;
                        }
                        case BuffEndEvent x when cls.TryGetValue(x.Target, out var ek) && stats.TryGetValue((ek, x.Buff), out var est):
                            est.EarlyEnds++;
                            Close((x.Target, x.Buff), x.TimeMs);
                            break;
                    }
            };
            CaptureFileSource.ReadAll(file, raw => session.OnPacket(raw, "replay"));
            foreach (var key in live.Keys.ToList()) Close(key, long.MaxValue);
            foreach (var (p, k) in cls.Where(kv => players.ContainsKey(kv.Key)))
            {
                if (!clsCount.TryGetValue(k, out var set)) clsCount[k] = set = [];
                set.Add(players[p]);
            }
            foreach (var (p, sp) in spans)
                castSpan[p] = castSpan.TryGetValue(p, out var old) ? (old.First, old.Last + (sp.Last - sp.First)) : (0, sp.Last - sp.First);
        }

        foreach (var group in stats.Where(kv => kv.Value.Landings >= min).GroupBy(kv => kv.Key.Cls).OrderBy(g => ClassInfo.Tag(g.Key)))
        {
            w.WriteLine();
            w.WriteLine($"== {ClassInfo.Tag(group.Key)} ({clsCount.GetValueOrDefault(group.Key)?.Count ?? 0} players)");
            foreach (var (key, st) in group.OrderByDescending(kv => kv.Value.Concurrent.Keys.Max()).ThenByDescending(kv => kv.Value.Landings))
            {
                var name = data.SkillName(key.Buff / 10) ?? data.SkillName(key.Buff) ?? "?";
                var maxInst = st.Concurrent.Keys.Max();
                var hist = string.Join(" ", st.Concurrent.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}:{kv.Value}"));
                var dur = st.Durations.Count > 0 ? st.Durations.Order().ElementAt(st.Durations.Count / 2) / 1000.0 : 0;
                var gaps = st.Gaps.Count;
                var gapMed = gaps > 0 ? st.Gaps.Order().ElementAt(gaps / 2) / 1000.0 : 0;
                // up time against the time the players were casting
                var active = st.Players.Sum(p => castSpan.TryGetValue(p, out var s) ? s.Last : 0);
                var up = active > 0 ? 100.0 * st.UpMs.Values.Sum() / active : 0;
                w.WriteLine($"  {key.Buff,10} {name,-28} ×{st.Landings,-6} new {st.NewInstances,-5} p{st.Players.Count} dur {dur,5:0.0}s " +
                            $"max {maxInst} bursts {st.Bursts} partial {st.Partial} [{hist}] up {up,5:0}% drops<30s {gaps,-4} (med {gapMed:0.0}s) ends {st.EarlyEnds,-4} " +
                            $"lvl {string.Join(",", st.Levels.Order())} x {string.Join(",", st.Extras.Order().Take(6))}");
            }
        }
        return 0;
    }

    private static string? Arg(string[] args, string name) =>
        Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}
