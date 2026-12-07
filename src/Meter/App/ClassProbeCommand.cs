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
}
