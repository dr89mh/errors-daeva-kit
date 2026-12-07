using System.Drawing.Imaging;
using System.Globalization;
using System.Speech.Synthesis;
using System.Text;
using CubeRadar.Core.Capture;
using RaidAnsager.App;
using RaidAnsager.Engine;

namespace RaidAnsager.Analysis;

/// <summary>
/// Test tools without screen or speakers:
/// <c>preview &lt;pcapng&gt; [--mod file.json] [--all] [--out folder] [--step s] [--max n]</c> replays a recording as fast as
/// possible, writes every callout to callouts.txt and an overlay PNG every few seconds of fight time;
/// <c>voicetest &lt;file.wav&gt;</c> speaks a sample into a WAV file.
/// </summary>
public static class PreviewCommand
{
    private sealed class LogOutput(List<string> lines, Func<long> now) : IAnnouncerOutput
    {
        public void Say(string text, bool urgent) => lines.Add($"{Stamp(now())}  SAY{(urgent ? "! " : "  ")} {text}");
        public void Sound(string kind) => lines.Add($"{Stamp(now())}  SOUND {kind}");
        public void Show(string text, string color) => lines.Add($"{Stamp(now())}  SHOW  {text}");
        private static string Stamp(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime().ToString("HH:mm:ss.f", CultureInfo.InvariantCulture);
    }

    public static int Run(string[] args, TextWriter con)
    {
        string? capture = null, modFile = null, outDir = null;
        double step = 2;
        var allBosses = false;
        var max = 60;
        for (var i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--mod" when i + 1 < args.Length: modFile = args[++i]; break;
                case "--out" when i + 1 < args.Length: outDir = args[++i]; break;
                case "--step" when i + 1 < args.Length: step = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--max" when i + 1 < args.Length: max = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--all" or "--alle": allBosses = true; break;
                default: capture = args[i]; break;
            }
        }
        if (capture is null) return 2;
        outDir ??= Path.Combine(AppPaths.Fights, "preview_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
        Directory.CreateDirectory(outDir);

        var data = GameData.Load();
        var problems = new List<string>();
        var mods = ModLoader.LoadAll(AppPaths.ModFolders, problems);
        if (modFile is not null)
        {
            var extra = ModLoader.Parse(File.ReadAllText(modFile), modFile);
            problems.AddRange(ModLoader.Check(extra));
            mods.RemoveAll(m => m.Id == extra.Id);
            mods.Add(extra);
        }
        foreach (var p in problems) con.WriteLine("Mod note: " + p);

        var lines = new List<string>();
        Announcer? engine = null;
        long now = 0;
        engine = new Announcer(data, mods, new LogOutput(lines, () => now), new AnnouncerOptions { SayUnknown = true, AllBosses = allBosses, InstanceBossesOnly = true });
        var fights = new List<Fight>();
        var logs = new FightLogWriter(Path.Combine(outDir, "fights"), data);
        engine.FightEnded += f =>
        {
            fights.Add(f);
            logs.Write(f);
            lines.Add($"---- end {f.Def.Name}: {f.Outcome} ({FightReport.Clock((f.EndMs - f.PullMs) / 1000.0)})");
        };
        var frames = 0;
        long nextFrame = 0;
        using (var pipe = new Pipeline(engine, tickWithPackets: true))
        {
            CaptureFileSource.ReadAll(capture, raw =>
            {
                now = (long)raw.Timeval.Seconds * 1000 + (long)raw.Timeval.MicroSeconds / 1000;
                pipe.OnPacket(raw, "datei");
                if (frames >= max || now < nextFrame) return;
                var st = engine.Snapshot();
                if (st.Bosses.Count == 0) return;
                nextFrame = now + (long)(step * 1000);
                using var bmp = OverlayForm.Draw(st, null, 1.0, moveMode: false);
                var stamp = DateTimeOffset.FromUnixTimeMilliseconds(now).ToLocalTime().ToString("HHmmss_f", CultureInfo.InvariantCulture);
                bmp.Save(Path.Combine(outDir, $"overlay_{frames:000}_{stamp}.png"), ImageFormat.Png);
                frames++;
            });
            engine.Flush("end of the recording");
        }
        File.WriteAllLines(Path.Combine(outDir, "callouts.txt"), lines, new UTF8Encoding(true));
        con.WriteLine($"{lines.Count} lines in callouts.txt, {frames} overlay images, {fights.Count} fights → {outDir}");
        return 0;
    }

    public static int Speech(string[] args, TextWriter con)
    {
        var file = args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "raidansager_voicetest.wav");
        using var tts = new SpeechSynthesizer();
        var en = tts.GetInstalledVoices().Where(v => v.Enabled).Select(v => v.VoiceInfo)
            .FirstOrDefault(v => v.Culture.Name.StartsWith("en", StringComparison.OrdinalIgnoreCase));
        if (en is not null) tts.SelectVoice(en.Name);
        tts.Rate = 2;
        tts.SetOutputToWaveFile(file);
        tts.Speak("Pass the purple circle. Bingo in five.");
        tts.SetOutputToNull();
        con.WriteLine($"Voice: {en?.Name ?? "default"}; {new FileInfo(file).Length:N0} bytes → {file}");
        return 0;
    }
}
