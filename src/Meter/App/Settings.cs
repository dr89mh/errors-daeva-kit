using System.Text.Json;
using DpsMeter.Meter;

namespace DpsMeter.App;

public sealed class Settings
{
    /// <summary>Meter window (screen pixels); X = -1: top right of the main screen.</summary>
    public int MeterX { get; set; } = -1;
    public int MeterY { get; set; } = -1;
    public int MeterW { get; set; } = 330;
    public int MeterH { get; set; } = 250;
    /// <summary>Skill detail window; X = -1: next to the meter.</summary>
    public int DetailX { get; set; } = -1;
    public int DetailY { get; set; } = -1;
    public int DetailW { get; set; } = 860;
    public int DetailH { get; set; } = 520;
    /// <summary>Window opacity 30..100 %.</summary>
    public int Opacity { get; set; } = 90;
    /// <summary>Text size factor 0.8..1.6.</summary>
    public double Scale { get; set; } = 1.0;
    /// <summary>"de" or "en"; empty = Windows display language.</summary>
    public string Language { get; set; } = "";
    /// <summary>Fixed in place: the meter can't be moved or resized; its buttons, tabs and players still work.</summary>
    public bool Locked { get; set; }
    /// <summary>Clicks go through the meter to the game, nothing on it can be clicked (Ctrl+Alt+L or the tray menu
    /// switches it off).</summary>
    public bool ClickThrough { get; set; }
    /// <summary>A fight without bosses ends after this many seconds without a hit.</summary>
    public int QuietSeconds { get; set; } = 8;
    /// <summary>"dps" per second or "total" amount as the main number of a row.</summary>
    public bool ShowTotal { get; set; }
    public bool Hidden { get; set; }
    /// <summary>The meter shows only during fights and 30 s after (Ctrl+Alt+D shows it for 30 s in between).</summary>
    public bool OnlyInFights { get; set; }
    /// <summary>Skill icons in the details (downloaded once from the game data CDN of NCSOFT).</summary>
    public bool SkillIcons { get; set; } = true;
    /// <summary>Boss bar under the meter title: HP left and the estimated time to kill.</summary>
    public bool BossBar { get; set; } = true;
    /// <summary>Best DPS of the DPS tests on a dummy, by "seconds/class id".</summary>
    public Dictionary<string, double> TestBests { get; set; } = new();
    /// <summary>Combat power (CP) after each player's name.</summary>
    public bool ShowPower { get; set; } = true;
    /// <summary>The server after each player's name, as in the game ("[PHE]").</summary>
    public bool ShowServer { get; set; } = true;
    /// <summary>Streamer mode: other players as class and number ("Cleric 2"), the user as "You".</summary>
    public bool Streamer { get; set; }
    /// <summary>Install new versions from GitHub by itself (never during a fight or inside an instance).</summary>
    public bool AutoUpdate { get; set; } = true;
    /// <summary>Boss fights: the percentage of a row is the damage on the boss against its max HP (loot needs 5 %),
    /// otherwise the part of the party's damage.</summary>
    public bool BossHpShare { get; set; } = true;
    /// <summary>Damage tab of a running fight: the DPS of the last 5 s as a column of its own.</summary>
    public bool ShowNow { get; set; } = true;
    /// <summary>Bosses with a known enrage timer: a bar whether the party kills it in time.</summary>
    public bool EnrageBar { get; set; } = true;
    /// <summary>Boss kills: every player's DPS against all players worldwide of the class and CP (NotMeter's data, fetched
    /// from GitHub), in the meter and the raid analysis.</summary>
    public bool Worldwide { get; set; } = true;
    /// <summary>Time to kill from the damage of the last this many seconds (0: since the pull).</summary>
    public int KillWindow { get; set; } = 120;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static Settings Load()
    {
        try
        {
            if (File.Exists(AppPaths.Settings))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(AppPaths.Settings), Json) ?? new Settings();
        }
        catch (Exception ex) when (ex is JsonException or IOException) { }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Root);
            File.WriteAllText(AppPaths.Settings, JsonSerializer.Serialize(this, Json));
        }
        catch (IOException) { }
    }

    public void Apply(MeterEngine engine)
    {
        engine.QuietMs = Math.Clamp(QuietSeconds, 3, 60) * 1000L;
        engine.Streamer = Streamer;
        engine.KillWindowSeconds = Math.Clamp(KillWindow, 0, 600);
        L.Lang = Language;
    }
}
