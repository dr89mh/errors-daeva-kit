using System.Drawing;
using System.Runtime.InteropServices;

namespace DaevaKit.Kit;

/// <summary>
/// Is a game menu open? AION 2 hides the mouse pointer while you play and shows it for a menu (inventory, map …) and
/// while Alt is held. A pointer that came out with Alt held is no menu until Alt is let go; brief flashes (under 300 ms)
/// do not count. The same rule the cube radar has used since its first versions. Without admin rights Windows reports
/// no keys while the elevated game is in front: then Alt counts as a menu.
/// </summary>
public sealed class GameMenuWatch
{
    private long _shownSince = -1;
    private bool _byAlt;

    /// <param name="gameInFront">The game's window is in front (not the kit's).</param>
    /// <param name="nowMs">A clock in ms (Environment.TickCount64).</param>
    public bool Poll(bool gameInFront, long nowMs)
    {
        if (!gameInFront)
        {
            _shownSince = -1;
            return false;
        }
        var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        var shown = GetCursorInfo(ref info) && (info.Flags & CursorShowing) != 0;
        return Step(shown, (GetAsyncKeyState(VkMenu) & 0x8000) != 0, nowMs);
    }

    /// <summary>The rule itself (testable): pointer shown, Alt held, time.</summary>
    public bool Step(bool pointerShown, bool altDown, long nowMs)
    {
        if (!pointerShown)
        {
            _shownSince = -1;
            return false;
        }
        if (_shownSince < 0)
        {
            _shownSince = nowMs;
            _byAlt = altDown; // came out while Alt is held: not for a menu
        }
        if (_byAlt)
        {
            if (altDown) return false;
            _byAlt = false; // Alt let go but the pointer stays: a menu after all
            _shownSince = nowMs;
        }
        return nowMs - _shownSince >= 300;
    }

    private const int CursorShowing = 0x1, VkMenu = 0x12;

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo
    {
        public int Size;
        public int Flags;
        public IntPtr Cursor;
        public Point Position;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorInfo(ref CursorInfo info);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
}
