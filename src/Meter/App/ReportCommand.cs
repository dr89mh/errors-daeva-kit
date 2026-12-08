using CubeRadar.Core.Capture;
using CubeRadar.Core.Dump;
using CubeRadar.Core.Protocol;
using DpsMeter.Protocol;
using DpsMeter.Meter;

namespace DpsMeter.App;

/// <summary><c>DpsMeter bericht &lt;file.pcapng …&gt; [--skills] [--min 30]</c>: replays recordings as fast as possible and prints every
/// fight with its players, and for boss fights the damage on the boss against its HP (a check of the counting).</summary>
public static class ReportCommand
{
    public static int Run(string[] args, TextWriter w)
    {
        var files = new List<string>();
        var skills = false;
        var detailed = false;
        var buffs = false;
        var ttk = false;
        var deaths = false;
        var minSeconds = 20;
        var test = 0;
        var from = 0;
        var cold = false;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--skills") skills = true;
            else if (args[i] == "--diag") detailed = true;
            else if (args[i] == "--buffs") buffs = true;
            else if (args[i] == "--ttk") ttk = true;
            else if (args[i] is "--deaths" or "--tode") deaths = true;
            else if (args[i] == "--min" && i + 1 < args.Length && int.TryParse(args[++i], out var m)) minSeconds = m;
            else if (args[i] == "--test" && i + 1 < args.Length && int.TryParse(args[++i], out var t)) test = t; // DPS test from the first own hit
            // a meter switched on later: the packets of the first seconds are skipped
            else if (args[i] == "--from" && i + 1 < args.Length && int.TryParse(args[++i], out var f)) from = f;
            else if (args[i] == "--cold") cold = true; // with --from: without what the kit keeps for a late meter
            else files.Add(args[i]);
        }
        if (files.Count == 0)
        {
            w.WriteLine(L.T("Usage: DpsMeter report <file.pcapng …> [--skills] [--buffs] [--ttk] [--min <seconds>]",
                "Aufruf: DpsMeter bericht <datei.pcapng …> [--skills] [--buffs] [--ttk] [--min <sekunden>]"));
            return 2;
        }
        var data = GameData.Load();
        foreach (var file in files)
        {
            if (!CaptureFiles.Readable(file, w)) continue;
            var engine = new MeterEngine(data) { MaxFights = 10_000, MaxBossFights = 10_000, Detailed = detailed };
            if (test > 0)
            {
                engine.StartTest(test);
                engine.TestFinished += (id, s, cls, dps, _) => w.WriteLine($"   DPS test finished: fight {id}, {s} s, class {ClassInfo.Tag(cls)}, {dps:#,0} DPS");
            }
            using (var pipe = new Pipeline(engine, tickWithPackets: true))
            {
                var started = DateTime.Now;
                // --ttk: every 10 s of a boss fight the predicted time to kill, checked against the real kill afterwards
                var samples = new List<(int Fight, long Ms, double Hp, double? Eta)>();
                long next = 0, first = 0;
                // --from: the kit's look at the skipped packets, replayed when the meter "starts"
                var keep = new CatchUpBuffer();
                var kit = new DumpSession(OpcodeBook.Empty, new DumpOptions { WriteHeartbeats = false }, jsonlPath: null)
                {
                    Tap = (GameFlow flow, in FrameMeta meta, ReadOnlySpan<byte> body) =>
                        keep.OnFrame(Op.KindOf(meta.Opcode), meta.Opcode, body, flow.TimeMs),
                };
                var caughtUp = from == 0;
                CaptureFileSource.ReadAll(file, raw =>
                {
                    var at = (long)raw.Timeval.Seconds * 1000 + (long)raw.Timeval.MicroSeconds / 1000;
                    if (first == 0) first = at;
                    if (at - first < from * 1000L)
                    {
                        kit.OnPacket(raw, "replay");
                        return;
                    }
                    if (!caughtUp)
                    {
                        caughtUp = true;
                        if (!cold) CatchUpBuffer.Replay(keep.Frames(), engine.OnEvent);
                    }
                    pipe.OnPacket(raw, "replay");
                    if (!ttk) return;
                    var ms = (long)raw.Timeval.Seconds * 1000 + (long)raw.Timeval.MicroSeconds / 1000;
                    if (ms < next) return;
                    next = ms + 10_000;
                    if (engine.View(MeterEngine.Follow, Mode.Damage)?.Info is { Active: true, BossBar: { Dead: false } b } info)
                        samples.Add((info.Id, ms, b.Fraction, b.KillSeconds));
                });
                if (ttk) PrintTtk(engine, samples, w);
                w.WriteLine($"== {Path.GetFileName(file)}: {pipe.Packets:#,0} " + L.T("packets", "Pakete") +
                            $", {(DateTime.Now - started).TotalSeconds:0.0} s");
            }
            Print(engine, data, w, skills, minSeconds, buffs, deaths);
        }
        return 0;
    }

    private static void Print(MeterEngine engine, GameData data, TextWriter w, bool skills, int minSeconds, bool buffs, bool deaths)
    {
        var fights = engine.AllFights();
        var shown = fights.Where(f => f.HasBoss || f.DurationMs(0) >= minSeconds * 1000L).ToList();
        w.WriteLine(L.T($"{fights.Count} fights, {shown.Count} shown (bosses and ≥ {minSeconds} s)",
            $"{fights.Count} Kämpfe, {shown.Count} gezeigt (Bosse und ≥ {minSeconds} s)"));
        foreach (var f in shown)
        {
            var seconds = f.DurationMs(0) / 1000.0;
            var total = f.Players.Values.Sum(c => c.Damage);
            var start = DateTimeOffset.FromUnixTimeMilliseconds(f.StartMs).ToLocalTime();
            w.WriteLine();
            w.WriteLine($"#{f.Id} {start:HH:mm:ss}  {f.Title("?")}  [{data.ZoneName(f.Zone) ?? f.Zone.ToString()}]  " +
                        $"{Fmt.Duration(f.DurationMs(0))}  Σ {Fmt.Full(total)}  {Fmt.Full((long)(total / seconds))}/s");
            foreach (var en in f.Enemies.Values.Where(e => e.Boss).OrderByDescending(e => e.Damage))
            {
                var lost = en.MaxHp > 0 && en.Hp >= 0 ? en.MaxHp - en.Hp : 0;
                // a wipe keeps the HP the pull got to (the game resets it to full, the meter does not take that)
                var check = lost > en.MaxHp / 50 && en.Damage > 0 ? $"  {L.T("check", "Abgleich")} {en.Damage / (double)lost:P1} " +
                                       L.T("of the HP lost", "der verlorenen HP") : "";
                w.WriteLine($"   Boss {en.Name} ({en.Code}): HP {Fmt.Full(en.MaxHp)}, " + L.T("left", "übrig") +
                            $" {Fmt.Full(Math.Max(0, en.Hp))}{(en.Dead ? " †" : "")}, " +
                            L.T("damage", "Schaden") + $" {Fmt.Full(en.Damage)}{check}");
            }
            // the debuffs tab of the meter
            if (buffs && engine.View(f.Id, Mode.Debuffs) is { Rows.Count: > 0 } dv)
                w.WriteLine($"   {L.T("Debuffs on the boss", "Debuffs auf dem Boss")}: " +
                            string.Join(", ", dv.Rows.Select(r => $"{r.Name} {r.Share:P0}")));
            foreach (var c in f.Players.Values.OrderByDescending(c => c.Damage))
            {
                var share = total > 0 ? c.Damage / (double)total : 0;
                w.WriteLine($"   {(c.IsSelf ? "*" : " ")}{engine.PlayerName(c),-22} {ClassInfo.Tag(c.Class),-4}" +
                            $"{Fmt.Full(c.Damage),14} {Fmt.Full((long)(c.Damage / seconds)),10}/s {share,7:P1}" +
                            $"   {L.T("heal", "Heil")} {Fmt.Full(c.Healing),11}   {L.T("taken", "erlitten")} {Fmt.Full(c.Taken),11}" +
                            (c.Deaths > 0 ? $"  †{c.Deaths}" : ""));
                if (buffs) PrintBuffs(engine, f, c, w);
                if (deaths && c.Deaths > 0 && engine.Detail(f.Id, c.Entity, null, Mode.Deaths) is { } dd)
                    foreach (var d in dd.DeathList)
                    {
                        w.WriteLine($"        † {Fmt.Duration(d.FightMs)} {d.SkillName} ← {d.Source} {Fmt.Full(d.KillingBlow)} [{d.Skill}]" +
                                    $"{(d.Avoidable ? " (" + L.T("avoidable", "vermeidbar") + ")" : "")} maxHP {Fmt.Full(d.MaxHp)}");
                        foreach (var l in d.Lines.TakeLast(6))
                            w.WriteLine($"            -{l.BeforeMs / 1000.0:0.0}s {(l.Heal ? "+" : "-")}{Fmt.Full(l.Amount),9} {l.Name,-30} ← {l.Source,-22} HP {(l.Hp >= 0 ? Fmt.Full(l.Hp) : "?")}");
                    }
                if (!skills) continue;
                foreach (var s in c.Dealt.Values.OrderByDescending(s => s.Total).Take(25))
                {
                    var hits = Math.Max(1, s.Hits);
                    w.WriteLine($"        {engine.SkillLabel(s.Code, s.Periodic, Mode.Damage),-34} {Fmt.Full(s.Total),13}" +
                                $" {s.Total / (double)Math.Max(1, c.Damage),7:P1}  ×{s.Hits,-4} {L.T("crit", "krit")} {s.Crits / (double)hits,5:P0}" +
                                $"  {L.T("back", "Rücken")} {s.Back / (double)hits,4:P0}  perf {s.Perfect / (double)hits,4:P0}" +
                                $"  {L.T("dbl", "Wucht")} {s.Double / (double)hits,4:P0}  {L.T("multi", "mehrf")} {s.Multi / (double)hits,4:P0}" +
                                $"  max {Fmt.Full(s.Max)}{(s.Misses > 0 ? $"  miss {s.Misses}" : "")}  [{s.Code}]");
                }
            }
        }
        if (buffs && engine.View(MeterEngine.Total, Mode.Debuffs) is { Rows.Count: > 0 } all)
        {
            w.WriteLine();
            w.WriteLine($"{L.T("All fights", "Alle Kämpfe")}, {L.T("debuffs on the boss", "Debuffs auf dem Boss")}: " +
                        string.Join(", ", all.Rows.Select(r => $"{r.Name} {r.Share:P0}")));
        }
        w.WriteLine();
        foreach (var (k, v) in engine.Counters.Where(kv => !kv.Key.Contains(" · ")).OrderBy(kv => kv.Key)) w.WriteLine($"   {k}: {v:#,0}");
        foreach (var g in engine.Counters.Where(kv => kv.Key.Contains(" · ")).GroupBy(kv => kv.Key[..kv.Key.IndexOf(" · ")]))
        {
            w.WriteLine("   -- " + g.Key);
            foreach (var (k, v) in g.OrderByDescending(kv => kv.Value).Take(12)) w.WriteLine($"      {v,12:#,0}  {k[(k.IndexOf(" · ") + 3)..]}");
        }
    }

    private static void PrintBuffs(MeterEngine engine, Fight f, Combatant c, TextWriter w)
    {
        if (engine.Detail(f.Id, c.Entity, null, Mode.Debuffs) is { Effects.Count: > 0 } u)
            w.WriteLine($"        {L.T("debuffs on the boss", "Debuffs auf dem Boss")}: up {u.Share:P0} " +
                        string.Join(", ", u.Effects.Take(6).Select(e => $"{e.Name} {(double.IsNaN(e.Uptime) ? "–" : e.Uptime.ToString("P0"))}" +
                                                                       (e.DotDamage > 0 ? $" (DoT {Fmt.Full(e.DotDamage)})" : ""))));
        foreach (var mode in new[] { Mode.Buffs, Mode.BuffsReceived })
        {
            if (engine.Detail(f.Id, c.Entity, null, mode) is not { } d || d.Effects.Count == 0) continue;
            w.WriteLine(mode == Mode.Buffs
                ? $"        {L.T("party damage under the party buffs", "Gruppenschaden unter den Gruppen-Buffs")}: {Fmt.Full(d.Support)} ({d.Share:P1})"
                : $"        {L.T("own damage under others' buffs", "eigener Schaden unter fremden Buffs")}: {Fmt.Full(d.Buffed)} ({d.Share:P1})");
            foreach (var e in d.Effects.Take(14))
                w.WriteLine($"          {e.Kind,-6} {e.Name,-34} {(e.From is null ? "" : "← " + e.From),-20} up {(double.IsNaN(e.Uptime) ? "  –  " : e.Uptime.ToString("P0")),5}" +
                            $"  ×{e.Applications,-5} {L.T("targets", "Ziele")} {e.Targets,-2}  {L.T("dmg under", "Schaden darunter")} {Fmt.Full(e.DamageUnder),13} {e.Share,6:P1}  [{e.Buff}]");
        }
    }

    private static void PrintTtk(MeterEngine engine, List<(int Fight, long Ms, double Hp, double? Eta)> samples, TextWriter w)
    {
        var fights = engine.AllFights().ToDictionary(f => f.Id);
        foreach (var g in samples.GroupBy(s => s.Fight))
        {
            var f = fights[g.Key];
            var boss = f.Enemies.Values.Where(e => e.Boss).MaxBy(e => e.Damage);
            var kill = boss is { Dead: true, DiedMs: > 0 } ? boss.DiedMs : (long?)null;
            w.WriteLine($"-- TTK #{f.Id} {f.Title("?")}: " + (kill is null ? L.T("no kill", "kein Kill") : L.T("killed", "getötet") +
                        $" {Fmt.Duration(kill.Value - f.StartMs)}"));
            var errors = g.Where(s => kill is not null).Select(s => (Eta: s.Eta, Real: (kill!.Value - s.Ms) / 1000.0)).ToList();
            if (errors.Count > 0)
                w.WriteLine($"   TTKSTAT n={errors.Count} none={errors.Count(e => e.Eta is null)} " +
                            $"mae={errors.Where(e => e.Eta is not null).Select(e => Math.Abs(e.Eta!.Value - e.Real)).DefaultIfEmpty().Average():0.0} " +
                            $"mape={errors.Where(e => e.Eta is not null).Select(e => Math.Abs(e.Eta!.Value - e.Real) / Math.Max(10, e.Real)).DefaultIfEmpty().Average():P0} " +
                            $"within25={errors.Count(e => e.Eta is { } x && Math.Abs(x - e.Real) <= 0.25 * Math.Max(20, e.Real)) / (double)errors.Count:P0}");
            foreach (var s in g)
            {
                var actual = kill is { } k ? $"  {L.T("actual", "tatsächlich")} {Fmt.Duration(k - s.Ms)}" : "";
                var err = kill is { } k2 && s.Eta is { } e ? $"  ({(e - (k2 - s.Ms) / 1000.0):+0;-0} s)" : "";
                w.WriteLine($"   {Fmt.Duration(s.Ms - f.StartMs),6}  HP {s.Hp,6:P1}  ETA {(s.Eta is { } x ? Fmt.Duration((long)(x * 1000)) : "–"),6}{actual}{err}");
            }
        }
    }
}

/// <summary>Capture files the reader can open (an empty pcapng without an interface block cannot be read).</summary>
public static class CaptureFiles
{
    public static bool Readable(string file, TextWriter w)
    {
        try
        {
            CaptureFileSource.ReadAll(file, _ => throw new OperationCanceledException());
            return true;
        }
        catch (OperationCanceledException)
        {
            return true;
        }
        catch (Exception ex) when (ex is SharpPcap.PcapException or IOException)
        {
            w.WriteLine($"== {Path.GetFileName(file)}: " + L.T("cannot be read", "nicht lesbar") + $" ({ex.Message})");
            return false;
        }
    }
}
