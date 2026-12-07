using System.Runtime.InteropServices;
using RaidAnsager.Analysis;
using RaidAnsager.App;
using RaidAnsager.Engine;

namespace RaidAnsager;

internal static class Program
{
    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);

    /// <summary>The announcer's commands: "DaevaKit ansager analyse …" and so on.</summary>
    public static int Cli(string[] args)
    {
        // English, like the kit; "--lang de" is left for comparing with old German logs
        L.Lang = "en";
        var lang = Array.IndexOf(args, "--lang");
        if (lang >= 0 && lang + 1 < args.Length)
        {
            L.Lang = args[lang + 1];
            args = args.Where((_, i) => i != lang && i != lang + 1).ToArray();
        }
        var cmd = args.Length > 0 ? args[0].ToLowerInvariant() : "";
        switch (cmd)
        {
            case "analyse":
            case "analyze":
            {
                Console();
                string? outDir = null;
                var files = new List<string>();
                for (var i = 1; i < args.Length; i++)
                {
                    if (args[i] == "--out" && i + 1 < args.Length) outDir = args[++i];
                    else files.Add(args[i]);
                }
                return AnalyseCommand.Run(files, outDir, System.Console.Out);
            }
            case "pruefen":
            case "check":
            {
                Console();
                var problems = new List<string>();
                var mods = ModLoader.LoadAll(AppPaths.ModFolders, problems);
                foreach (var m in mods)
                    System.Console.WriteLine($"{m.Id} {m.Version}: {m.Bosses.Count} bosses, " +
                                             $"{m.Bosses.Sum(b => b.Triggers.Count)} triggers ({m.Source})");
                foreach (var p in problems) System.Console.WriteLine("Problem: " + p);
                return problems.Count == 0 ? 0 : 1;
            }
            case "hochladen":
            case "upload":
            {
                Console();
                var (sent, error) = Uploader.UploadAsync(Settings.Load()).GetAwaiter().GetResult();
                System.Console.WriteLine(error ?? L.T($"{sent} fight log(s) uploaded to {Uploader.Service}", $"{sent} Kampfprotokoll(e) hochgeladen nach {Uploader.Service}"));
                return error is null ? 0 : 1;
            }
            case "abholen":
            case "collect":
            {
                Console();
                System.Console.WriteLine(L.T($"Collecting uploads from {Uploader.Service} …", $"Hole Uploads von {Uploader.Service} …"));
                var (fresh, total, error) = Uploader.CollectAsync(args.Contains("--loeschen") || args.Contains("--delete"), System.Console.Out)
                    .GetAwaiter().GetResult();
                if (error is not null)
                {
                    System.Console.WriteLine(error);
                    return 1;
                }
                System.Console.WriteLine(L.T($"{fresh} new of {total} upload(s) → {Uploader.Inbox}", $"{fresh} neu von {total} Upload(s) → {Uploader.Inbox}"));
                if (args.Contains("--ohne-analyse") || args.Contains("--no-analysis")) return 0;
                // the uploads of all members plus the own logs
                return AnalyseCommand.Run([Uploader.Inbox, AppPaths.Fights], null, System.Console.Out);
            }
            case "export":
            {
                Console();
                var (path, files) = LogExport.Create();
                System.Console.WriteLine(L.T($"{files} fight log(s) → {path}", $"{files} Kampfprotokoll(e) → {path}"));
                return 0;
            }
            case "vorschau":
            case "preview":
                Console();
                return PreviewCommand.Run(args, System.Console.Out);
            case "sprachtest":
            case "voicetest":
                Console();
                return PreviewCommand.Speech(args, System.Console.Out);
            default:
                return Usage();
        }
    }

    private static void Console()
    {
        AttachConsole(-1);
        System.Console.OutputEncoding = System.Text.Encoding.UTF8;
        System.Console.WriteLine();
    }

    private static int Usage()
    {
        Console();
        System.Console.WriteLine(L.T("""
            Raid announcer (Errors Daeva Kit)
              DaevaKit ansager analyze <file.pcapng …> [--out <folder>]
                                                   boss fights: logs, statistics, draft mod
              DaevaKit ansager preview <file.pcapng> [--mod <file>] [--all]
                                                   no sound: list of callouts and overlay images
              DaevaKit ansager check                    load and check the boss mods
            """, """
            Raid-Ansager (Errors Daeva Kit)
              DaevaKit ansager analyse <datei.pcapng …> [--out <ordner>]
                                                   Boss-Kämpfe auswerten: Protokolle, Statistik, Mod-Entwurf
              DaevaKit ansager vorschau <datei.pcapng> [--mod <datei>] [--alle]
                                                   ohne Ton: Ansageliste und Overlay-Bilder
              DaevaKit ansager pruefen                  Boss-Mods laden und prüfen
              --lang en|de                         Sprache für diesen Aufruf
            """));
        return 2;
    }
}
