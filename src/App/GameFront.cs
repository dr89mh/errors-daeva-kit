using System.Diagnostics;
using System.Runtime.InteropServices;
using CubeRadar.Core.Capture;

namespace DaevaKit;

/// <summary>Whether Aion 2 or a window of the kit is in front (overlays show only then).</summary>
internal static class GameFront
{
    private static int _lastPid = -1;
    private static bool _lastPidIsGame;

    public static bool GameOrKitInFront() => InFront(kitCounts: true);

    /// <summary>The game's own window is in front (not the kit's).</summary>
    public static bool GameInFront() => InFront(kitCounts: false);

    private static bool InFront(bool kitCounts)
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
        if (pid == 0) return false;
        if (pid == Environment.ProcessId) return kitCounts;
        if (pid != _lastPid)
        {
            _lastPid = (int)pid;
            try
            {
                using var p = Process.GetProcessById((int)pid);
                _lastPidIsGame = GameProcessLocator.ProcessNames.Contains(p.ProcessName, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                _lastPidIsGame = false;
            }
        }
        return _lastPidIsGame;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
}
