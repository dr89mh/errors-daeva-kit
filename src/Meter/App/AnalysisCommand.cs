using CubeRadar.Core.Capture;
using DpsMeter.Meter;

namespace DpsMeter.App;

/// <summary><c>DpsMeter auswertung &lt;file.pcapng …&gt; [--boss name] [--anonym] [--html file] [--markdown]</c>: strengths
/// and weaknesses of every raid member over the boss pulls of the recordings (one block per boss).</summary>
public static class AnalysisCommand
{
    public static int Run(string[] args, TextWriter w)
    {
        var files = new List<string>();
        string? boss = null, html = null, images = null;
        var anonymous = false;
        var markdown = false;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--boss" && i + 1 < args.Length) boss = args[++i];
            else if (args[i] is "--anonym" or "--anonymous") anonymous = true;
            else if (args[i] == "--markdown") markdown = true;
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
        var engine = new MeterEngine(GameData.Load()) { MaxFights = 10_000, MaxBossFights = 10_000, Streamer = anonymous };
        var history = new History(null);
        engine.FightEnded += f => history.Add(f);
        engine.RunFinished += r => history.Add(r);
        using (var pipe = new Pipeline(engine, tickWithPackets: true))
            foreach (var file in files.Where(f => CaptureFiles.Readable(f, w)))
                CaptureFileSource.ReadAll(file, raw => pipe.OnPacket(raw, "replay"));
        var fights = engine.AllFights();
        var reports = boss is not null
            ? [RaidAnalysis.Analyze(engine, fights, boss)]
            : fights.Where(f => f.HasBoss).Select(RaidAnalysis.BossName).Where(n => n.Length > 0).Distinct()
                .Select(b => RaidAnalysis.Analyze(engine, fights, b)).Where(r => r.Pulls > 0).ToList();
        foreach (var r in reports)
        {
            w.WriteLine(RaidText.Format(r, markdown));
            if (args.Contains("--pulls"))
                foreach (var p in r.PullList)
                    w.WriteLine($"  pull {p.N} {DateTimeOffset.FromUnixTimeMilliseconds(p.StartMs).ToLocalTime():HH:mm:ss} {Fmt.Duration(p.DurationMs)} " +
                                $"{(p.Kill ? "kill" : Fmt.Pct(p.HpLeft))} deaths {p.Deaths} dps " +
                                string.Join(", ", p.Dps.Select(kv => $"{kv.Key} {Fmt.Compact(kv.Value)}")));
            w.WriteLine();
        }
        if (images is not null && reports.Count > 0)
        {
            // the analysis window's tabs as images (README); the report with the most pulls
            Directory.CreateDirectory(images);
            var main = reports.MaxBy(r => r.Pulls)!;
            using var canvas = new AnalysisCanvas(main, history);
            foreach (var (tab, name) in new[] { (0, "analysis.png"), (1, "analysis-deaths.png"), (2, "analysis-group.png"), (3, "analysis-history.png") })
            {
                canvas.Tab = tab;
                using var bmp = new System.Drawing.Bitmap(1180, 900);
                using (var g = System.Drawing.Graphics.FromImage(bmp)) canvas.Draw(g, bmp.Size);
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
