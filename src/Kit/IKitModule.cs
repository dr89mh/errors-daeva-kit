using System.Drawing;
using System.Windows.Forms;
using SharpPcap;

namespace DaevaKit.Kit;

/// <summary>
/// One part of the Daeva Kit (DPS meter, raid announcer, cube radar, ping …) that can be switched on and off.
/// <see cref="Start"/>, <see cref="Stop"/> and everything with windows run on the UI thread;
/// <see cref="OnPacket"/> runs on the capture thread, only between Start and Stop.
/// </summary>
public interface IKitModule
{
    /// <summary>Key in the settings ("meter", "ansager", "radar", "ping").</summary>
    string Id { get; }

    string Name { get; }

    string Description { get; }

    /// <summary>The module's symbol (any size, drawn scaled).</summary>
    Image Icon { get; }

    bool Running { get; }

    /// <summary>One line for the module card: what it is doing right now.</summary>
    string Status { get; }

    /// <summary>In a fight or a dungeon: an update must not restart the program now.</summary>
    bool Busy { get; }

    void Start(IKitHost host);

    void Stop();

    void OnPacket(RawCapture raw, string iface, string? desc);

    /// <summary>The main buttons on the module card while it runs.</summary>
    IReadOnlyList<KitAction> Actions { get; }

    /// <summary>The module's own settings and commands (tray menu and the ⋯ button of the card).</summary>
    void FillMenu(ToolStripItemCollection items);

}

/// <summary>
/// A module that reads the game the whole time the kit runs, also while it is switched off, so that its data is complete
/// when it is switched on (the DPS meter switched on in the middle of a boss fight has the whole fight).
/// <see cref="Prepare"/> runs once on the UI thread before any module starts, <see cref="Collect"/> on the capture
/// thread for every packet (switched on or off; <see cref="IKitModule.OnPacket"/> then gets nothing extra to do),
/// <see cref="Shutdown"/> once when the kit closes, after the module was stopped.
/// </summary>
public interface IKitCollector
{
    void Prepare(IKitHost host);

    void Collect(RawCapture raw, string iface, string? desc);

    void Shutdown();
}

public sealed record KitAction(string Label, Action Run);

/// <summary>The character logged in: name, class id (11..19, 0 unknown) and combat power (0 unknown).</summary>
public sealed record KitCharacter(string Name, int Class, long Power);

/// <summary>A game frame as the kit saw it: the opcode (wire bytes "45 36" = 0x4536), the body and the time (unix ms).</summary>
public sealed record KitFrame(ushort Opcode, byte[] Body, long TimeMs);

/// <summary>What the kit offers the modules.</summary>
public interface IKitHost
{
    /// <summary>Packets come from the network card (not from a recording).</summary>
    bool Live { get; }

    /// <summary>File name of the recording being played, null live.</summary>
    string? ReplayName { get; }

    /// <summary>The recording has been played to the end.</summary>
    bool ReplayFinished { get; }

    /// <summary>The clock of the game: wall clock live, the capture time during a replay.</summary>
    long Now();

    /// <summary>A game connection has been recognised.</summary>
    bool Connected { get; }

    /// <summary>Capture state in the current language ("reading on Ethernet", "Aion 2 is not running" …).</summary>
    string CaptureStatus { get; }

    /// <summary>A capture problem the user has to solve (Npcap missing, adapter error).</summary>
    bool CaptureProblem { get; }

    /// <summary>Round trip to the game server in ms, NaN when unknown.</summary>
    double PingMs { get; }

    /// <summary>The character logged in, once the game has sent it (at the login or a zone change), else null.</summary>
    KitCharacter? Character { get; }
    /// <summary>The game's counters of a character (entries left, tickets, Odyle energy …): the whole list at the log-in or
    /// when entering an instance, then every change. Null until the game has sent any.</summary>
    KitCounters? Counters { get; }
    /// <summary>The last counters of every character seen since the kit started (<see cref="Counters"/> is the one logged
    /// in now).</summary>
    IReadOnlyList<KitCounters> AllCounters { get; }
    /// <summary>The zone the game loaded last (0: none yet); see <see cref="KitZones"/>.</summary>
    uint Zone { get; }
    /// <summary>What a module switched on later has missed: the own info and CP and the info (name, CP) of every player
    /// seen, the latest frame of each, oldest first. The game sends these only at the log-in, a zone change or when a
    /// player comes into view.</summary>
    IReadOnlyList<KitFrame> CatchUp();

    /// <summary>The kit's "automatic updates": modules fetch data from the internet (e.g. new opcode tables) only while on.</summary>
    bool AutoUpdate { get; }

    /// <summary>A notification at the tray icon.</summary>
    void Notify(string title, string text, ToolTipIcon icon = ToolTipIcon.Info);

    /// <summary>Opens the kit window.</summary>
    void ShowHub();

    /// <summary>Ends the program.</summary>
    void Exit();

    /// <summary>Switches a module off (from its own menu).</summary>
    void Disable(string moduleId);
}
