using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DaevaKit.Kit;

/// <summary>An overlay of a module (meter, announcer, radar, ping, quick bar, character card) as the kit knows it.</summary>
public sealed class KitOverlay
{
    /// <summary>Stable id for the saved layouts, e.g. "meter".</summary>
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required Form Form { get; init; }
    /// <summary>Where it goes when all positions are reset.</summary>
    public required Func<Point> Home { get; init; }
    /// <summary>Stores the current place (and size) in the module's own settings (on the overlay's thread).</summary>
    public required Action Save { get; init; }
    /// <summary>A layout also sets the size (the meter).</summary>
    public bool Resizable { get; init; }
    /// <summary>It draws something others can snap to (null: while its window is visible). The announcer's window is
    /// there all the time but mostly empty.</summary>
    public Func<bool>? Shows { get; init; }
    /// <summary>The overlay decides itself when it hides for a menu (it asks <see cref="KitOverlays.Hidden"/>, or has its
    /// own option like the radar); otherwise the kit hides and shows it.</summary>
    public bool HidesItself { get; init; }
}

/// <summary>One place of an overlay in a saved layout.</summary>
public sealed record OverlayPlace(int X, int Y, int Width, int Height);

/// <summary>
/// What all overlays share, like the overlay options of the Shugo app: they snap to the screen edges and to each other
/// while dragged, they hide while a game menu is open, their places can be saved as layouts (raid, farm, stream) and
/// put back, and "reset all positions" brings lost ones back. Overlays may live on other UI threads (the radar):
/// changes go to their own thread.
/// </summary>
public static class KitOverlays
{
    private static readonly object Gate = new();
    private static KitOverlay[] _all = [];
    private static readonly List<Form> HiddenForms = new();

    /// <summary>Snap to edges while dragging (kit setting).</summary>
    public static bool Snap { get; set; } = true;

    /// <summary>Hide the overlays while a game menu is open (kit setting).</summary>
    public static bool HideInMenus { get; set; }

    /// <summary>A game menu is open (see <see cref="SetMenuOpen"/>).</summary>
    public static bool MenuOpen { get; private set; }

    /// <summary>The overlays are to be hidden now.</summary>
    public static bool Hidden => HideInMenus && MenuOpen;

    public static IReadOnlyList<KitOverlay> All => _all;

    /// <summary>Call on the overlay's own UI thread.</summary>
    public static void Register(KitOverlay o)
    {
        lock (Gate) _all = _all.Where(x => x.Id != o.Id).Append(o).ToArray();
        var hook = new SnapHook(o.Form);
        if (o.Form.IsHandleCreated) hook.AssignHandle(o.Form.Handle);
        o.Form.HandleCreated += (_, _) => hook.AssignHandle(o.Form.Handle);
        o.Form.HandleDestroyed += (_, _) => hook.ReleaseHandle();
        o.Form.Disposed += (_, _) =>
        {
            lock (Gate)
            {
                _all = _all.Where(x => x != o).ToArray();
                HiddenForms.Remove(o.Form);
            }
        };
    }

    /// <summary>The kit's look at the game, every few hundred ms (kit UI thread): is a game menu open? Overlays that do
    /// not hide themselves are hidden by the kit while <see cref="Hidden"/>, and shown again after.</summary>
    public static void SetMenuOpen(bool open)
    {
        MenuOpen = open;
        if (Hidden)
        {
            foreach (var o in _all)
            {
                if (o.HidesItself) continue;
                On(o.Form, () =>
                {
                    if (!o.Form.Visible) return;
                    lock (Gate)
                        if (!HiddenForms.Contains(o.Form))
                            HiddenForms.Add(o.Form);
                    o.Form.Hide();
                });
            }
            return;
        }
        List<Form> back;
        lock (Gate)
        {
            if (HiddenForms.Count == 0) return;
            back = HiddenForms.ToList();
            HiddenForms.Clear();
        }
        foreach (var f in back) On(f, f.Show);
    }

    /// <summary>Hidden by the kit for a menu: its module still counts it as shown.</summary>
    public static bool HiddenByKit(Form f)
    {
        lock (Gate) return HiddenForms.Contains(f);
    }

    /// <summary>The places of all overlays now (also of hidden ones).</summary>
    public static Dictionary<string, OverlayPlace> Places() =>
        _all.Where(o => !o.Form.IsDisposed)
            .ToDictionary(o => o.Id, o =>
            {
                var b = o.Form.Bounds;
                return new OverlayPlace(b.X, b.Y, b.Width, b.Height);
            });

    /// <summary>Puts the overlays of a layout where it has them; overlays it does not know, or places on a screen that is
    /// gone, stay as they are. Returns how many it moved.</summary>
    public static int Apply(IReadOnlyDictionary<string, OverlayPlace> layout)
    {
        var moved = 0;
        foreach (var o in _all)
        {
            if (o.Form.IsDisposed || !layout.TryGetValue(o.Id, out var p)) continue;
            var size = o.Resizable && p.Width > 0 && p.Height > 0 ? new Size(p.Width, p.Height) : o.Form.Size;
            var bounds = new Rectangle(new Point(p.X, p.Y), size);
            if (!OnSomeScreen(bounds)) continue;
            On(o.Form, () =>
            {
                o.Form.Bounds = bounds;
                o.Save();
            });
            moved++;
        }
        return moved;
    }

    /// <summary>Every overlay back to its home place (on the main screen).</summary>
    public static void ResetAll()
    {
        foreach (var o in _all.Where(o => !o.Form.IsDisposed))
            On(o.Form, () =>
            {
                o.Form.Location = o.Home();
                o.Save();
            });
    }

    public static bool OnSomeScreen(Rectangle r) =>
        Screen.AllScreens.Any(s => Rectangle.Intersect(s.WorkingArea, r) is { Width: >= 40, Height: >= 20 });

    private static void On(Form f, Action action)
    {
        if (f.IsDisposed) return;
        if (!f.InvokeRequired)
        {
            action();
            return;
        }
        try
        {
            f.BeginInvoke(action);
        }
        catch (InvalidOperationException)
        {
            // its thread has ended
        }
    }

    /// <summary>Where <paramref name="self"/> goes when dragged to <paramref name="r"/>: its edges snap to the screen's
    /// edges and to the edges of the other visible overlays within a few pixels.</summary>
    public static Point SnapPoint(Form self, Rectangle r)
    {
        var range = Math.Max(6, (int)Math.Round(12 * self.DeviceDpi / 96.0));
        var screen = Screen.FromRectangle(r);
        var others = _all.Where(o => o.Form != self && !o.Form.IsDisposed && o.Form.Visible && (o.Shows is not { } shows || shows()))
            .Select(o => o.Form.Bounds);
        return OverlaySnap.Snap(r, others, screen.WorkingArea, screen.Bounds, range);
    }

    /// <summary>Snaps a window while the user drags it: by its title area (the system moves it, between
    /// WM_ENTERSIZEMOVE and WM_EXITSIZEMOVE) or by its own code following the mouse (it holds the mouse capture). Other
    /// moves (a layout, a reset, the radar arrow following the screen centre while you attack) are left alone, and so are
    /// resizes.</summary>
    private sealed class SnapHook(Form form) : NativeWindow
    {
        private const int WM_WINDOWPOSCHANGING = 0x0046, WM_ENTERSIZEMOVE = 0x0231, WM_EXITSIZEMOVE = 0x0232,
            SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002;
        private bool _sizeMove;

        private bool Dragged()
        {
            if (_sizeMove) return true;
            var capture = GetCapture();
            return capture != IntPtr.Zero && (capture == form.Handle || IsChild(form.Handle, capture));
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_ENTERSIZEMOVE) _sizeMove = true;
            else if (m.Msg == WM_EXITSIZEMOVE) _sizeMove = false;
            else if (m.Msg == WM_WINDOWPOSCHANGING && Snap && m.LParam != IntPtr.Zero && Dragged())
            {
                var wp = Marshal.PtrToStructure<WindowPos>(m.LParam);
                var resized = (wp.Flags & SWP_NOSIZE) == 0 && (wp.Cx != form.Width || wp.Cy != form.Height);
                if ((wp.Flags & SWP_NOMOVE) == 0 && !resized)
                {
                    var at = SnapPoint(form, new Rectangle(new Point(wp.X, wp.Y), form.Size));
                    if (at.X != wp.X || at.Y != wp.Y)
                    {
                        wp.X = at.X;
                        wp.Y = at.Y;
                        Marshal.StructureToPtr(wp, m.LParam, false);
                    }
                }
            }
            base.WndProc(ref m);
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetCapture();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsChild(IntPtr parent, IntPtr child);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos
    {
        public IntPtr Hwnd, HwndInsertAfter;
        public int X, Y, Cx, Cy;
        public uint Flags;
    }
}
