using System.Globalization;
using System.Runtime.InteropServices;
using DpsMeter.App;
using DpsMeter.Meter;

namespace DpsMeter;

internal static class Program
{
    public static string Version => typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "0";

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);

    /// <summary>The meter's commands: "DaevaKit meter bericht …" and so on.</summary>
    public static int Cli(string[] args)
    {
        // English, like the kit; "--lang de" is left for comparing with old German reports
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
            case "bericht":
            case "report":
                Console();
                return ReportCommand.Run(args[1..], System.Console.Out);
            case "vorschau":
            case "preview":
                Console();
                return PreviewCommand.Run(args[1..], System.Console.Out);
            case "auswertung":
            case "analysis":
                Console();
                return AnalysisCommand.Run(args[1..], System.Console.Out);
            case "frameprobe":
                Console();
                return FrameProbeCommand.Run(args[1..], System.Console.Out);
            case "buffprobe":
                Console();
                return BuffProbeCommand.Run(args[1..], System.Console.Out);
            case "skillprobe":
                Console();
                return SkillProbeCommand.Run(args[1..], System.Console.Out);
            case "stackprobe":
                Console();
                return StackProbeCommand.Run(args[1..], System.Console.Out);
            case "cdprobe":
                Console();
                return CooldownProbeCommand.Run(args[1..], System.Console.Out);
            case "wipeprobe":
                Console();
                return WipeProbeCommand.Run(args[1..], System.Console.Out);
            case "classprobe":
                Console();
                return ClassProbeCommand.Run(args[1..], System.Console.Out);
            case "spur":
            case "trace":
                Console();
                return TraceCommand.Run(args[1..], System.Console.Out);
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
        System.Console.WriteLine("""
            DPS meter (Errors Daeva Kit)
              DaevaKit meter report <file.pcapng …> [--skills] [--buffs] [--ttk] [--deaths] [--min 20] [--diag]
                                                        every fight as text, boss damage against boss HP;
                                                        --buffs buffs and debuffs, --ttk time to kill against the kill,
                                                        --deaths the last seconds before every death
              DaevaKit meter analysis <file.pcapng …> [--boss name] [--markdown] [--html file] [--images folder]
                                [--pulls] [--story] [--pull N] [--anonymous]
                                                        raid analysis: every pull, strengths and weaknesses of every member
              DaevaKit meter preview <file.pcapng> [--fight N] [--player name] [--buffer name] [--at seconds]
                                           [--out folder] [--anonymous]   meter and details as PNG images
            Hotkeys: Ctrl+Alt+D show/hide, Ctrl+Alt+N new fight, Ctrl+Alt+L click-through (clicks go to the game)
            """);
        return 2;
    }
}
