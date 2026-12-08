using CubeRadar.Core.Dump;
using CubeRadar.Core.Protocol;
using DpsMeter.Protocol;
using CubeRadar.Core.Capture;
using DpsMeter.Meter;

namespace DpsMeter.App;

/// <summary><c>DaevaKit meter classprobe &lt;file …&gt;</c>: every time a player's class changes, with the skill that
/// changed it (to find skills that are credited to the wrong player).</summary>
public static class ClassProbeCommand
{
    public static int Run(string[] args, TextWriter w)
    {
        var data = GameData.Load();
        if (args.Contains("--jobs")) return Jobs(args.Where(a => a != "--jobs"), w);
        foreach (var file in args)
        {
            if (!CaptureFiles.Readable(file, w)) continue;
            var engine = new MeterEngine(data) { MaxFights = 10_000, MaxBossFights = 10_000 };
            var e = engine.EntityTable;
            var counts = new Dictionary<(uint Entity, int From, int To, uint Skill, string Via), int>();
            long now = 0;
            e.ClassChanged = (entity, from, to, skill, via) =>
            {
                var key = (entity, from, to, skill, via);
                counts[key] = counts.GetValueOrDefault(key) + 1;
                if (counts[key] == 1)
                    w.WriteLine($"{DateTimeOffset.FromUnixTimeMilliseconds(now).ToLocalTime():HH:mm:ss} " +
                                $"{(entity == e.Self ? "SELF " : "")}{entity} {ClassInfo.Tag(from)}→{ClassInfo.Tag(to)} " +
                                $"via {via} {skill} {data.SkillName(skill) ?? "?"}");
            };
            using (var pipe = new Pipeline(engine, tickWithPackets: true))
                CaptureFileSource.ReadAll(file, raw =>
                {
                    now = (long)raw.Timeval.Seconds * 1000 + (long)raw.Timeval.MicroSeconds / 1000;
                    pipe.OnPacket(raw, "replay");
                });
            w.WriteLine($"== {Path.GetFileName(file)}: self {e.Self}, {counts.Values.Sum()} class changes");
            foreach (var (k, n) in counts.OrderByDescending(kv => kv.Value).Take(25))
                w.WriteLine($"  {n,5}×  {(k.Entity == e.Self ? "SELF " : "")}{k.Entity} {ClassInfo.Tag(k.From)}→{ClassInfo.Tag(k.To)} " +
                            $"via {k.Via} {k.Skill} {data.SkillName(k.Skill) ?? "?"}");
        }
        return 0;
    }

    /// <summary><c>--jobs</c>: per player the class its player record says (pcId) next to the classes of the skills it
    /// used on others, to check the record against what the player really plays.</summary>
    private static int Jobs(IEnumerable<string> files, TextWriter w)
    {
        foreach (var file in files)
        {
            if (!CaptureFiles.Readable(file, w)) continue;
            var events = new List<GameEvent>();
            // per entity the record it has now; skills count for that record (an id can be another character later)
            var pc = new Dictionary<uint, (string Name, uint PcId, PlayerFaction Faction, bool Self)>();
            var used = new Dictionary<(uint Entity, string Name), Dictionary<int, int>>();
            var records = new Dictionary<(uint Entity, string Name), (uint PcId, PlayerFaction Faction, bool Self)>();
            using var session = new DumpSession(OpcodeBook.Empty, new DumpOptions { WriteHeartbeats = false }, jsonlPath: null);
            uint self = 0;
            session.Tap = (GameFlow flow, in FrameMeta meta, ReadOnlySpan<byte> body) =>
            {
                events.Clear();
                CombatDecoder.Decode(meta.Opcode, body, flow.TimeMs, events);
                foreach (var e in events)
                    switch (e)
                    {
                        case SelfEvent s: self = s.Entity; break;
                        case PlayerEvent p:
                            pc[p.Entity] = (p.Name, p.PcId, p.Faction, p.Entity == self);
                            records[(p.Entity, p.Name)] = (p.PcId, p.Faction, p.Entity == self);
                            break;
                        case CastEvent c when c.Target != c.Actor && c.Target != 0: Use(c.Actor, c.Skill); break;
                        case HitEvent h when h.Target != h.Actor: Use(h.Actor, h.Skill); break;
                    }
            };
            void Use(uint actor, uint skill)
            {
                if (Skills.ClassOf(skill) is not (> 10 and var k) || !pc.TryGetValue(actor, out var rec)) return;
                if (!used.TryGetValue((actor, rec.Name), out var d)) used[(actor, rec.Name)] = d = new Dictionary<int, int>();
                d[k] = d.GetValueOrDefault(k) + 1;
            }
            CaptureFileSource.ReadAll(file, raw => session.OnPacket(raw, "replay"));
            int agree = 0, differ = 0, none = 0;
            foreach (var ((id, name), (pcId, faction, isSelf)) in records.OrderBy(kv => kv.Key.Entity))
            {
                var job = ClassInfo.FromJob((int)pcId);
                if (!used.TryGetValue((id, name), out var d) || d.Count == 0) { none++; continue; }
                var top = d.MaxBy(kv => kv.Value).Key;
                if (top == job) agree++; else differ++;
                if (top != job || ShowAll)
                    w.WriteLine($"  {(isSelf ? "SELF " : "")}{id,8} pcId {pcId,3} {faction,-9} job {ClassInfo.Tag(job)}  skills " +
                                string.Join(" ", d.OrderByDescending(kv => kv.Value).Select(kv => $"{ClassInfo.Tag(kv.Key)}:{kv.Value}")));
            }
            w.WriteLine($"== {Path.GetFileName(file)}: {agree} agree, {differ} differ, {none} without skills");
        }
        return 0;
    }

    private static bool ShowAll => Environment.GetEnvironmentVariable("CLASSPROBE_ALL") == "1";
}
