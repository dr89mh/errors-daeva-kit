using CubeRadar.Core.Capture;
using CubeRadar.Core.Dump;
using CubeRadar.Core.Protocol;
using DpsMeter.Meter;
using DpsMeter.Protocol;

namespace DpsMeter.App;

/// <summary><c>DaevaKit meter wipeprobe &lt;file …&gt;</c>: what the game sends around a wipe (boss HP jumps back up,
/// boss spawns, deaths and the first sign of life after them) next to the meter's fight starts and ends.</summary>
public static class WipeProbeCommand
{
    public static int Run(string[] args, TextWriter w)
    {
        var data = GameData.Load();
        var all = args.Contains("--all"); // every HP packet of the bosses
        foreach (var file in args.Where(a => a != "--all"))
        {
            if (!CaptureFiles.Readable(file, w)) continue;
            w.WriteLine($"== {Path.GetFileName(file)}");
            var engine = new MeterEngine(data) { MaxFights = 10_000, MaxBossFights = 10_000 };
            var e = engine.EntityTable;
            engine.ResetTrace = (t, what) => w.WriteLine($"{DateTimeOffset.FromUnixTimeMilliseconds(t).ToLocalTime():HH:mm:ss.f} ENGINE {what}");
            var bossHp = new Dictionary<uint, (long Hp, long Max, long Low)>();
            var dead = new Dictionary<uint, long>();
            var inFight = false;
            long fightStart = 0;
            var events = new List<GameEvent>();
            string T(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime().ToString("HH:mm:ss.f");
            string Who(uint p) => (p == e.Self ? "SELF " : "") + (e.Name(p) ?? "#" + p);

            void Alive(uint p, long t, string how)
            {
                if (!dead.Remove(p, out var died)) return;
                w.WriteLine($"{T(t)}   alive  {Who(p)} after {(t - died) / 1000.0:0.0} s ({how}), dead now {dead.Count}");
            }

            void Check(long t)
            {
                var now = engine.InFight;
                if (now == inFight) return;
                inFight = now;
                if (now) fightStart = t;
                w.WriteLine(now ? $"{T(t)} FIGHT START" : $"{T(t)} FIGHT END ({(t - fightStart) / 1000.0:0} s)");
            }

            using var session = new DumpSession(OpcodeBook.Empty, new DumpOptions { WriteHeartbeats = false }, jsonlPath: null);
            session.Tap = (GameFlow flow, in FrameMeta meta, ReadOnlySpan<byte> body) =>
            {
                events.Clear();
                CombatDecoder.Decode(meta.Opcode, body, flow.TimeMs, events);
                foreach (var ev in events)
                {
                    if (ev is PongEvent) continue;
                    switch (ev)
                    {
                        case SpawnEvent s when data.IsBoss(s.NpcCode):
                            w.WriteLine($"{T(s.TimeMs)} spawn  boss {s.Entity} {data.NpcName(s.NpcCode)} ({s.NpcCode}) max {s.HpMax:#,0}");
                            bossHp[s.Entity] = (s.HpMax, s.HpMax, s.HpMax);
                            break;
                        case HpEvent h when e.NpcOf(h.Entity) is { } npc && data.IsBoss(npc.Code):
                        {
                            var max = Math.Max(npc.MaxHp, h.MaxHp);
                            var (hp, _, low) = bossHp.GetValueOrDefault(h.Entity, (max, max, max));
                            if (all) w.WriteLine($"{T(h.TimeMs)} hp     {h.Entity} {h.Hp:#,0} / {max:#,0} (frame max {h.MaxHp:#,0})");
                            if (max > 0 && h.Hp - hp > max / 20)
                                w.WriteLine($"{T(h.TimeMs)} bossHP {h.Entity} {data.NpcName(npc.Code)} UP {hp * 100.0 / max:0.0}% → {h.Hp * 100.0 / max:0.0}% " +
                                            $"(low {low * 100.0 / max:0.0}%), dead players {dead.Count}");
                            bossHp[h.Entity] = (h.Hp, max, h.Hp > hp + max / 20 ? h.Hp : Math.Min(low, h.Hp));
                            break;
                        }
                        case KillEvent k when e.IsPlayer(k.Entity):
                            dead[k.Entity] = k.TimeMs;
                            w.WriteLine($"{T(k.TimeMs)}   died   {Who(k.Entity)}, dead now {dead.Count}");
                            break;
                        case KillEvent k when e.NpcOf(k.Entity) is { } npc && data.IsBoss(npc.Code):
                            w.WriteLine($"{T(k.TimeMs)} KILL   boss {k.Entity} {data.NpcName(npc.Code)}");
                            break;
                        case CastEvent c:
                            Alive(c.Actor, c.TimeMs, "cast " + c.Skill);
                            break;
                        case HitEvent h when h.Amount > 0 && h.Actor != h.Target && !h.Periodic:
                            Alive(h.Actor, h.TimeMs, "hit " + h.Skill);
                            break;
                        case HpEvent h when h.Hp > 0:
                            Alive(h.Entity, h.TimeMs, "hp " + h.Hp);
                            break;
                        case MemberEvent m when m.Hp > 0:
                            Alive(m.Entity, m.TimeMs, "member hp " + m.Hp);
                            break;
                        case ZoneEvent z:
                            w.WriteLine($"{T(z.TimeMs)} zone   {z.Zone} {data.ZoneName(z.Zone)}");
                            dead.Clear();
                            break;
                    }
                    engine.OnEvent(ev);
                    Check(ev.TimeMs);
                }
            };
            CaptureFileSource.ReadAll(file, raw =>
            {
                session.OnPacket(raw, "replay");
                var ms = (long)raw.Timeval.Seconds * 1000 + (long)raw.Timeval.MicroSeconds / 1000;
                engine.Tick(ms);
                Check(ms);
            });
        }
        return 0;
    }
}
