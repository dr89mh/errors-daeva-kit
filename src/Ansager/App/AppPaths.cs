using DaevaKit.Kit;

namespace RaidAnsager.App;

public static class AppPaths
{
    public static string Root { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RaidAnsager");

    static AppPaths()
    {
        // English names since the Daeva Kit; the former raid announcer used German ones
        KitFiles.MoveOld(Root, ("einstellungen.json", "settings.json"), ("fehler.log", "errors.log"),
            ("kaempfe", "fights"), ("mitschnitte", "captures"), ("hochgeladen.txt", "uploaded.txt"));
    }

    /// <summary>Boss mods of the user (a newer version replaces the built-in one).</summary>
    public static string Mods => Path.Combine(Root, "mods");

    /// <summary>Log of every pull (.txt readable, .jsonl for analysis, .draft.json draft mod).</summary>
    public static string Fights => Path.Combine(Root, "fights");

    /// <summary>Raw pcapng recordings of the time spent in a mod zone.</summary>
    public static string Raw => Path.Combine(Root, "captures");

    public static string Settings => Path.Combine(Root, "settings.json");

    public static string ExeDir => AppContext.BaseDirectory;

    /// <summary>Mods next to the exe (for handing out an updated mod together with the program).</summary>
    public static string ExeMods => Path.Combine(ExeDir, "mods");

    public static IEnumerable<string> ModFolders => [ExeMods, Mods];
}
