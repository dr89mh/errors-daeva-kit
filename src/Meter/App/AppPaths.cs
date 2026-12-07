using DaevaKit.Kit;

namespace DpsMeter.App;

public static class AppPaths
{
    public static string Root { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DpsMeter");

    private static readonly string AnnouncerRoot =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RaidAnsager");

    static AppPaths()
    {
        // English names since the Daeva Kit; the former DPS meter used German ones
        KitFiles.MoveOld(Root, ("einstellungen.json", "settings.json"), ("fehler.log", "errors.log"),
            ("namen.json", "names.json"), ("verlauf", "history"));
        KitFiles.MoveOld(Path.Combine(Root, "history"), ("kaempfe.jsonl", "fights.jsonl"), ("laeufe.jsonl", "runs.jsonl"));
        KitFiles.MoveOld(AnnouncerRoot, ("mitschnitte", "captures"));
    }

    public static string Settings => Path.Combine(Root, "settings.json");

    public static string ErrorLog => Path.Combine(Root, "errors.log");

    /// <summary>Skill icons from the game data CDN (see <see cref="SkillIcons"/>).</summary>
    public static string Icons => Path.Combine(Root, "icons");

    /// <summary>Boss fights and runs (personal bests), see <see cref="History"/>.</summary>
    public static string History => Path.Combine(Root, "history");

    public static string Names => Path.Combine(Root, "names.json");

    /// <summary>Opcode tables: the one from GitHub (cached) and the user's own (wins).</summary>
    public static string OpcodesOnline => Path.Combine(Root, "opcodes-online.json");

    public static string OpcodesOwn => Path.Combine(Root, "opcodes.json");

    /// <summary>The recordings of the raid announcer.</summary>
    public static string AnnouncerRecordings => Path.Combine(AnnouncerRoot, "captures");
}
