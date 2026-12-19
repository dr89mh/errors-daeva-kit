using System.Text.Json;
using DaevaKit.Kit;

namespace DaevaKit;

/// <summary>Where the kit keeps its own files. The modules keep theirs where they always were (see README).</summary>
internal static class KitPaths
{
    public static string Root { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DaevaKit");

    public static string Settings => Path.Combine(Root, "settings.json");

    public static string ErrorLog => Path.Combine(Root, "errors.log");

    /// <summary>The own buffs the kit has seen per class (the list in "Buffs to watch").</summary>
    public static string BuffsSeen => Path.Combine(Root, "buffs-seen.json");
    /// <summary>The own skills the cooldown icons have seen (uses, cooldown), per character.</summary>
    public static string CooldownsSeen => Path.Combine(Root, "cooldowns-seen.json");

    /// <summary>The first test builds used German file names; take those files over once.</summary>
    public static void MoveOldFiles() =>
        KitFiles.MoveOld(Root, ("einstellungen.json", "settings.json"), ("fehler.log", "errors.log"));
}

/// <summary>The kit's settings: which modules are on, quick bar, window positions, updates.</summary>
internal sealed class KitSettings
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Module id → switched on. Missing ids take the default of the module.</summary>
    public Dictionary<string, bool> Modules { get; set; } = new();

    public bool AutoUpdate { get; set; } = true;

    /// <summary>Open the kit window at start (off: only the tray icon, e.g. when started with Windows).</summary>
    public bool ShowWindowAtStart { get; set; } = true;

    public int? HubX { get; set; }
    public int? HubY { get; set; }

    /// <summary>The quick bar: "game" (only while Aion 2 or the kit is in front), "always" or "off".</summary>
    public string Bar { get; set; } = QuickBar.ModeGame;

    /// <summary>The quick bar with the module icons only, without their names (the name shows when the mouse is on it).</summary>
    public bool BarIconsOnly { get; set; }
    /// <summary>The quick bar standing upright (for a screen edge), the modules one below the other.</summary>
    public bool BarVertical { get; set; }
    public int? BarX { get; set; }
    public int? BarY { get; set; }

    public int? PingX { get; set; }
    public int? PingY { get; set; }
    public bool PingLocked { get; set; }

    /// <summary>The party list: place, locked (click-through) and what it shows.</summary>
    public int? PartyX { get; set; }
    public int? PartyY { get; set; }
    public bool PartyLocked { get; set; }
    public bool PartyShowSelf { get; set; } = true;
    public bool PartyShowForce { get; set; } = true;
    public bool PartyShowMana { get; set; } = true;
    /// <summary>HP as numbers ("24.5k") instead of percent.</summary>
    public bool PartyNumbers { get; set; }
    public bool PartyOnlyInstances { get; set; }
    /// <summary>Damage numbers: place (top left), locked (click-through), size, and what pops up.</summary>
    public int? CombatX { get; set; }
    public int? CombatY { get; set; }
    public bool CombatLocked { get; set; } = true;
    public double CombatScale { get; set; } = 1.0;
    public bool CombatHeals { get; set; } = true;
    public bool CombatTaken { get; set; }
    public bool CombatTicks { get; set; } = true;
    /// <summary>12.4k instead of 12,431.</summary>
    public bool CombatShort { get; set; } = true;
    public bool CombatIcons { get; set; } = true;
    /// <summary>How the damage numbers move: "arc" (up and to the side, the default), "stack" (straight up), "spread" (V)
    /// or "fountain".</summary>
    public string CombatMotion { get; set; } = "arc";
    /// <summary>The user's own colours by kind ("crit" → "#FF9624"); a kind not in it has the kit's colour.</summary>
    public Dictionary<string, string> CombatColors { get; set; } = new();

    /// <summary>The buff alerts (once the Ambush helper; the names stay for the settings file): its box and the warning sound.
    /// AmbushLeadMs: how early for Bloodlust until the Assassin's list is saved.</summary>
    public int? AmbushX { get; set; }
    public int? AmbushY { get; set; }
    public bool AmbushLocked { get; set; }
    public bool AmbushSound { get; set; } = true;
    public int AmbushLeadMs { get; set; } = 1500;
    public int AmbushVolume { get; set; } = 60;
    /// <summary>The style of the sound (KitSounds.Styles; "beep" = the old beep).</summary>
    public string AmbushSoundStyle { get; set; } = DaevaKit.AmbushSound.DefaultStyle;
    /// <summary>Show the box only in fights (own skills in the last 30 s), not the whole time.</summary>
    public bool AmbushOnlyFights { get; set; } = true;
    /// <summary>Buff alerts: the buffs in the box per class id (11..19); a class not in here has the suggestions
    /// (BuffPresets). AmbushLeadMs is Bloodlust's lead until the Assassin's list is saved.</summary>
    public Dictionary<int, List<DpsMeter.Meter.WatchedBuff>>? BuffWatches { get; set; }

    /// <summary>Skill cooldowns: the icons per class id (11..19) with their places, their size, lock and when they show;
    /// the sound when a skill is ready again (the skills with a sound are ticked in its list), and how early.</summary>
    public Dictionary<int, List<CooldownWatch>>? CooldownWatches { get; set; }
    public int CooldownSize { get; set; } = 52;
    public bool CooldownLocked { get; set; }
    public bool CooldownOnlyFights { get; set; } = true;
    public bool CooldownHideReady { get; set; }
    public string CooldownSoundStyle { get; set; } = "chime";
    public int CooldownVolume { get; set; } = 60;
    public int CooldownSoundLeadMs { get; set; }

    /// <summary>The other group of the force in a box of its own, with its own place.</summary>
    public bool PartyForceApart { get; set; }
    public int? PartyForceX { get; set; }
    public int? PartyForceY { get; set; }

    /// <summary>Overlays snap to the screen edges and to each other while dragged.</summary>
    public bool SnapOverlays { get; set; } = true;

    /// <summary>Overlays hide while a game menu is open (the radar has its own option for this).</summary>
    public bool HideOverlaysInMenus { get; set; }

    /// <summary>Saved overlay layouts: name ("Raid", "Farm", "Stream") → overlay id → place.</summary>
    public Dictionary<string, Dictionary<string, OverlayPlace>> Layouts { get; set; } = new();

    public bool Enabled(string id, bool fallback) => Modules.TryGetValue(id, out var on) ? on : fallback;

    public static KitSettings Load()
    {
        KitPaths.MoveOldFiles();
        try
        {
            if (File.Exists(KitPaths.Settings))
                return JsonSerializer.Deserialize<KitSettings>(File.ReadAllText(KitPaths.Settings), Json) ?? new KitSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            KitLog.Write("settings", ex);
        }
        return new KitSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(KitPaths.Root);
            var tmp = KitPaths.Settings + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, KitPaths.Settings, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            KitLog.Write("settings", ex);
        }
    }
}

/// <summary>Errors of the kit itself (the modules write into their own logs).</summary>
internal static class KitLog
{
    private static readonly object Gate = new();

    public static void Write(string where, Exception ex)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(KitPaths.Root);
                File.AppendAllText(KitPaths.ErrorLog, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{where}] Version {Program.Version}\n{ex}\n\n");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // nowhere to write: give up quietly
        }
    }
}
