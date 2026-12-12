using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DaevaKit;

/// <summary>The kit's own hotkeys (Ctrl+Alt+…), on the kit's UI thread. A key another program holds is skipped.</summary>
internal sealed class KitHotkeys : NativeWindow, IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_NOREPEAT = 0x4000;
    private readonly Dictionary<int, Action> _actions = new();

    public KitHotkeys() => CreateHandle(new CreateParams());

    /// <summary>Ctrl+Alt+<paramref name="key"/>; false if another program has it.</summary>
    public bool Register(int id, Keys key, Action action)
    {
        if (!RegisterHotKey(Handle, id, MOD_ALT | MOD_CONTROL | MOD_NOREPEAT, (uint)key)) return false;
        _actions[id] = action;
        return true;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY && _actions.TryGetValue((int)m.WParam, out var action)) action();
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        foreach (var id in _actions.Keys) UnregisterHotKey(Handle, id);
        _actions.Clear();
        DestroyHandle();
    }

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
