using System.Globalization;
using System.Runtime.InteropServices;
using DaevaKit.Kit;

namespace DaevaKit;

internal static class Program
{
    public static string Version => typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "0";

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);

    [STAThread]
    private static int Main(string[] args)
    {
        // the downloaded new version, started by the old one to put itself in its place
        if (args.Length > 0 && args[0] == Updater.InstallFlag) return Updater.RunInstaller(args[1..]);
        var afterUpdate = args.Contains(Updater.AfterUpdateFlag);
        var minimized = args.Contains("--minimized");
        args = args.Where(a => a != Updater.AfterUpdateFlag && a != "--minimized").ToArray();

        var settings = KitSettings.Load();
        var cmd = args.Length > 0 ? args[0].ToLowerInvariant() : "";
        switch (cmd)
        {
            case "":
                return KitApp.Run(settings, replay: null, afterUpdate: afterUpdate, minimized: minimized);
            case "replay":
            case "wiedergabe":
            {
                if (args.Length < 2) return Usage();
                var speed = 1.0;
                var from = 0.0;
                string[]? only = null;
                for (var i = 2; i < args.Length - 1; i++)
                {
                    if (args[i] == "--speed" && double.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var s)) speed = s;
                    if (args[i] == "--from" && double.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) from = f;
                    if (args[i] is "--only" or "--module" or "--nur") only = args[i + 1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                }
                return KitApp.Run(settings, new ReplayRequest(args[1], speed, only, from), afterUpdate: false, minimized: false);
            }
            // the commands of the modules (reports, previews, analysis …): output in the console
            case "meter":
                Console();
                return DpsMeter.Program.Cli(args[1..]);
            case "ansager":
                Console();
                return RaidAnsager.Program.Cli(args[1..]);
            case "radar":
                Console();
                CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
                CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
                return CubeRadar.Cli.RadarCli.Run(args[1..]);
            case "shared":
                // the guild's admin: what members shared (after "DaevaKit ansager collect")
                Console();
                return SharedCommand.Run(System.Console.Out);
            case "checklist-preview":
                // development: the checklist window and the overlay with made-up characters (--real: yours) as pictures
                // (nothing is saved)
                return args.Length < 2 ? Usage() : ChecklistForm.Preview(args[1], args.Contains("--real"));
            case "menus":
            {
                // development: the menus of the switched-off modules, as the kit window shows them under ⋯
                Console();
                var modules = KitApp.PreviewModules(KitSettings.Load());
                foreach (var m in modules)
                {
                    var items = new System.Windows.Forms.ToolStripMenuItem().DropDownItems;
                    m.FillMenu(items);
                    System.Console.WriteLine($"{m.Name}: {items.Count} items");
                    foreach (var item in items.OfType<System.Windows.Forms.ToolStripMenuItem>())
                        System.Console.WriteLine($"  {(item.Checked ? "[x]" : "[ ]")} {item.Text}{(item.HasDropDownItems ? " ▸" : "")}");
                }
                return 0;
            }
            case "logo-preview":
                // development: the frames of the animated logo in the window header as a picture
                Console();
                return args.Length < 2 ? Usage() : KitStyle.LogoPicture(args[1]);
            case "hub-preview":
                // development: the kit window with made-up states as a picture (no window on the screen)
                Console();
                return args.Length < 2 ? Usage() : HubForm.Picture(args[1], args[2..]);
            case "bar-preview":
                Console();
                return args.Length < 2 ? Usage() : QuickBar.Picture(args[1], args.Contains("--upright"), args.Contains("--icons"));
            case "combat-colors-preview":
                Console();
                return args.Length < 2 ? Usage() : CombatColorsForm.Picture(args[1], args[2..]);
            case "combat-preview":
                Console();
                return args.Length < 3 ? Usage() : CombatPreview.Run(args[1..]);
            case "party-preview":
                // development: the party list at a moment of a recording, as a picture and as text (no window)
                Console();
                return args.Length < 3 ? Usage() : PartyPreview.Run(args[1..]);
            case "ambush-preview":
                // development: the buff alerts' box as a picture (no window)
                Console();
                return args.Length < 2 ? Usage() : AmbushPreview.Run(args[1..]);
            case "buffs-window-preview":
                // development: the "Buffs to watch" window as a picture (no window on the screen, nothing saved)
                Console();
                return args.Length < 2 ? Usage() : BuffAlertsPreview.Window(args[1..]);
            case "cooldowns-preview":
                // development: the cooldown icons as a picture (no window)
                Console();
                return args.Length < 2 ? Usage() : CooldownsPreview.Run(args[1..]);
            case "cooldowns-window-preview":
                // development: the "Skills to track" window as a picture (no window on the screen, nothing saved)
                Console();
                return args.Length < 2 ? Usage() : CooldownsWindowPreview.Run(args[1..]);
            case "sounds":
                // the built-in sounds as .wav files, to listen to them outside the kit
                Console();
                return args.Length < 2 ? Usage() : ExportSounds(args[1], args.Length > 3 && args[2] == "--volume" && int.TryParse(args[3], out var v) ? v : 60);
            case "report-preview":
                // development: the "Report a problem" dialog as a picture (nothing is sent)
                return args.Length < 2 ? Usage() : ProblemReport.Preview(args[1]);
            default:
                return Usage();
        }
    }

    /// <summary><c>DaevaKit sounds &lt;folder&gt; [--volume 60]</c>: every built-in sound as a .wav.</summary>
    private static int ExportSounds(string folder, int volumePct)
    {
        Directory.CreateDirectory(folder);
        var cues = new[]
        {
            (CubeRadar.Core.Audio.KitSounds.Cue.Found, "new cube"),
            (CubeRadar.Core.Audio.KitSounds.Cue.Warn, "Bloodlust warning"),
        };
        var styles = CubeRadar.Core.Audio.KitSounds.Styles;
        for (var i = 0; i < styles.Count; i++)
            foreach (var (cue, what) in cues)
            {
                var file = Path.Combine(folder, $"{i + 1} {styles[i].Name} - {what}.wav");
                File.WriteAllBytes(file, CubeRadar.Core.Audio.KitSounds.Wav(styles[i].Id, cue, volumePct));
                System.Console.WriteLine(file);
            }
        return 0;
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
        System.Console.WriteLine($"""
            Errors Daeva Kit {Version}
              DaevaKit                                  start (window, quick bar and icon in the notification area)
              DaevaKit replay <file.pcapng> [--speed 4] [--from S] [--only meter,ansager,radar,ping,chars,party,combat,cooldowns]
                                                        play a recording in the switched-on modules (for testing)
              DaevaKit party-preview <file.pcapng> <out.png> [--at S] [--every S] [--numbers] [--apart] [--anon]
                                                        the party list S seconds into a recording, as text and picture
              DaevaKit combat-preview <file.pcapng> <folder> [--from S] [--seconds N] [--fps 30] [--taken] [--demo]
                                     [--motion arc|stack|spread|fountain]
                                                        your damage numbers of a moment of a recording as PNG frames
              DaevaKit combat-colors-preview <out.png> [key=#hex …]
                                                        the colour window of the damage numbers as a picture
              DaevaKit meter …                          commands of the DPS meter (report, analysis, preview …)
              DaevaKit ansager …                        commands of the raid announcer (analyze, preview, check …)
              DaevaKit radar …                          commands of the cube radar (dump, census, devices …)
              DaevaKit sounds <folder> [--volume 60]    the built-in sounds (radar, buff alerts) as .wav files
              DaevaKit shared                           admin: problem reports and DPS test results members shared
                                                        (collect them first with: DaevaKit ansager collect)
            """);
        return 2;
    }
}

/// <summary>Play a recording instead of reading the network.</summary>
/// <summary>A recording to play: <see cref="From"/> seconds into it it starts in real time (what comes before is read at
/// once, so the modules know the zone, the players and the fight).</summary>
internal sealed record ReplayRequest(string File, double Speed, string[]? Only, double From = 0);
