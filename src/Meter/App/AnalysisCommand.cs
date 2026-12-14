using CubeRadar.Core.Capture;
using DpsMeter.Meter;

namespace DpsMeter.App;

/// <summary><c>DpsMeter analysis &lt;file.pcapng …&gt; [--boss name] [--anonymous] [--html file] [--markdown] [--global]</c>:
/// strengths and weaknesses of every raid member over the boss pulls of the recordings (one block per boss). <c>--global</c>:
/// the damage of the kills against all players worldwide (NotMeter; fetched now, waits up to a minute). <c>--pulls</c>: a line
/// per pull, <c>--story</c>: every pull told as in the pull view. <c>--images folder</c>: the tabs as PNG (<c>--pull N</c>
/// the pull to show, else the one that got furthest; <c>--open 2,5</c> opens those deaths; <c>--hover 0.6,3</c> the
/// hover box at 60 % of the pull on lane 3; <c>--tall</c> a long image of the pull tab).</summary>
public static class AnalysisCommand
{
    public static int Run(string[] args, TextWriter w)
    {
        var files = new List<string>();
        string? boss = null, html = null, images = null;
        var anonymous = false;
        var markdown = false;
        IDpsBenchmarks? global = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--boss" && i + 1 < args.Length) boss = args[++i];
            else if (args[i] is "--anonym" or "--anonymous") anonymous = true;
            else if (args[i] == "--markdown") markdown = true;
            else if (args[i] == "--global") global = NotMeterData.Shared;
            else if (args[i] is "--story" or "--pulls" or "--tall" or "--fights") { }
            else if (args[i] is "--pull" or "--open" or "--hover" && i + 1 < args.Length) i++;
            else if (args[i] == "--html" && i + 1 < args.Length) html = args[++i];
            else if (args[i] is "--bilder" or "--images" && i + 1 < args.Length) images = args[++i];
            else files.Add(args[i]);
        }
        if (files.Count == 0)
        {
            w.WriteLine(L.T("Usage: DpsMeter analysis <file.pcapng …> [--boss name] [--anonymous] [--html file] [--markdown]",
                "Aufruf: DpsMeter auswertung <datei.pcapng …> [--boss Name] [--anonym] [--html datei] [--markdown]"));
            return 2;
        }
        var engine = new MeterEngine(GameData.Load())
            { MaxFights = 10_000, MaxBossFights = 10_000, Streamer = anonymous, Detailed = args.Contains("--fights") };
        var history = new History(null);
        engine.FightEnded += f => history.Add(f);
        engine.RunFinished += r => history.Add(r);
        var any = false;
        using (var pipe = new Pipeline(engine, tickWithPackets: true))
            foreach (var file in files.Where(f => CaptureFiles.Readable(f, w)))
            {
                // the next recording: what the last one knew of the entities would mislead (see NewRecording)
                if (any) engine.NewRecording();
                any = true;
                CaptureFileSource.ReadAll(file, raw => pipe.OnPacket(raw, "replay"));
            }
        var fights = engine.AllFights();
        if (args.Contains("--fights"))
            foreach (var f in fights.Where(f => f.HasBoss))
                w.WriteLine($"fight {f.Id} {DateTimeOffset.FromUnixTimeMilliseconds(f.StartMs).ToLocalTime():HH:mm:ss} {Fmt.Duration(f.DurationMs(0))} " +
                            $"active={f.Active} players={f.Players.Count} pull={RaidAnalysis.IsPull(f)} boss={RaidAnalysis.BossName(f)} " +
                            $"bossDamage={f.Enemies.Values.Where(e => e.Boss).Sum(e => e.Damage)}");
        if (args.Contains("--fights"))
            foreach (var (k, v) in engine.Counters.Where(kv => !kv.Key.Contains(" · ")).OrderBy(kv => kv.Key)) w.WriteLine($"counter {k}: {v:#,0}");
        if (global is not null)
        {
            var kills = engine.KillsForBenchmarks();
            NotMeterData.Shared.Prepare(kills, TimeSpan.FromSeconds(60));
            w.WriteLine($"NotMeter: {kills.Count(k => global.Board(k.Boss, k.Class, k.Power) is not null)} of {kills.Count} kills with a board");
        }
        var reports = boss is not null
            ? [RaidAnalysis.Analyze(engine, fights, boss, global)]
            : fights.Where(f => f.HasBoss).Select(RaidAnalysis.BossName).Where(n => n.Length > 0).Distinct()
                .Select(b => RaidAnalysis.Analyze(engine, fights, b, global)).Where(r => r.Pulls > 0).ToList();
        foreach (var r in reports)
        {
            w.WriteLine(RaidText.Format(r, markdown));
            if (args.Contains("--pulls"))
                foreach (var p in r.PullList)
                    w.WriteLine($"  pull {p.N} {DateTimeOffset.FromUnixTimeMilliseconds(p.StartMs).ToLocalTime():HH:mm:ss} {Fmt.Duration(p.DurationMs)} " +
                                $"{(p.Kill ? "kill" : Fmt.Pct(p.HpLeft))} deaths {p.Deaths} dps " +
                                string.Join(", ", p.Dps.Select(kv => $"{kv.Key} {Fmt.Compact(kv.Value)}")));
            if (args.Contains("--story"))
                foreach (var p in r.PullList)
                {
                    w.WriteLine();
                    w.WriteLine(RaidText.Pull(r, p, markdown, hpSteps: true));
                }
            w.WriteLine();
        }
        if (images is not null && reports.Count > 0)
        {
            // the analysis window's tabs as images (README); the report with the most pulls
            Directory.CreateDirectory(images);
            var main = reports.MaxBy(r => r.Pulls)!;
            using var canvas = new AnalysisCanvas(main, history);
            var pull = args.SkipWhile(a => a != "--pull").Skip(1).Select(a => int.TryParse(a, out var n) ? n : 0).FirstOrDefault();
            var height = args.Contains("--tall") ? 2400 : 900;
            foreach (var (tab, name) in new[] { (AnalysisCanvas.PullsTab, "analysis-pulls.png"), (0, "analysis.png"), (1, "analysis-deaths.png"),
                         (2, "analysis-group.png"), (3, "analysis-history.png") })
            {
                canvas.Tab = tab;
                if (tab == AnalysisCanvas.PullsTab)
                {
                    // the pull asked for, else the one that got furthest
                    var best = pull > 0 ? pull - 1 : main.PullList.Select((p, i) => (p, i)).OrderBy(x => x.p.HpLeft).First().i;
                    canvas.SelectPull(best);
                    foreach (var open in args.SkipWhile(a => a != "--open").Skip(1).Take(1).SelectMany(a => a.Split(',')))
                        if (int.TryParse(open, out var d)) canvas.OpenDeath(d);
                }
                using var bmp = new System.Drawing.Bitmap(1180, tab == AnalysisCanvas.PullsTab ? height : 900);
                using (var g = System.Drawing.Graphics.FromImage(bmp)) canvas.Draw(g, bmp.Size);
                if (tab == AnalysisCanvas.PullsTab && args.SkipWhile(a => a != "--hover").Skip(1).FirstOrDefault() is { } hover)
                {
                    // the hover box: "<part of the pull>,<lane>"
                    var parts = hover.Split(',');
                    canvas.HoverTimeline(double.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), parts.Length > 1 ? int.Parse(parts[1]) : 0);
                    using var g = System.Drawing.Graphics.FromImage(bmp);
                    canvas.Draw(g, bmp.Size);
                }
                var path = Path.Combine(images, name);
                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                w.WriteLine(path);
            }
        }
        if (html is not null)
        {
            File.WriteAllText(html, RaidHtml.Page(reports));
            w.WriteLine(L.T("Written: ", "Geschrieben: ") + Path.GetFullPath(html));
        }
        return 0;
    }
}
