using System.Drawing;
using System.Windows.Forms;
using DaevaKit.Kit;
using DpsMeter.App;

namespace DaevaKit;

/// <summary>
/// At the Black Cloud Merchant, like the Shugo app: the pets for sale that can still level up, with your souls ("20/25
/// souls"). Pets you don't have yet come first, then the ones closest to their next level; sold out (or bought just now)
/// at the end. It comes when the game sends a page of the shop and goes when the shop closes (the mouse pointer hides).
/// Drag it anywhere; right-click hides it until the next shop.
/// </summary>
internal sealed class PetShopOverlay : Form
{
    /// <summary>A pet for sale: level 0 = not yours yet.</summary>
    internal sealed record Line(uint Pet, string Name, int Level, int Souls, int Need, bool SoldOut);

    private const int Highest = 3;
    private readonly ChecklistBook _book;
    private readonly Func<KitCounters?> _counters;
    private readonly Func<bool> _live;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly Font _title = Theme.Ui(9.5f, FontStyle.Bold);
    private readonly Font _name = Theme.Ui(9f, FontStyle.Bold);
    private readonly Font _small = Theme.Ui(8f);
    private readonly ContextMenuStrip _menu = Theme.Menu();
    /// <summary>Each pet's level and souls when its page came: bought since = sold out.</summary>
    private readonly Dictionary<uint, (int Level, int Souls)> _atOpen = new();
    private List<Line> _lines = new();
    private long _shopMs = -1;
    private int _version = -1;
    private bool _open, _sawMenu;
    private long _since;
    private Point? _press;
    private Point _grab;
    private bool _dragging;

    public PetShopOverlay(ChecklistBook book, Func<KitCounters?> counters, Func<bool> live)
    {
        _book = book;
        _counters = counters;
        _live = live;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = CardPainter.Back;
        Opacity = 0.94;
        DoubleBuffered = true;
        Text = "Errors Daeva Kit – Black Cloud Merchant";
        Size = new Size(D(250), D(60));
        Location = Place();
        _timer = new System.Windows.Forms.Timer { Interval = 250 };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    private int D(int px) => (int)Math.Round(px * DeviceDpi / 96f);

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Theme.WS_EX_TOOLWINDOW | Theme.WS_EX_NOACTIVATE | Theme.WS_EX_TOPMOST;
            return cp;
        }
    }

    /// <summary>The pets for sale on the pages of the shop (the pages whose products have not changed since), with the
    /// character's level and souls (<paramref name="pet"/>: null = not in the collection).</summary>
    internal static List<Line> Lines(IReadOnlyList<KitShop> pages, Func<uint, (int Level, int Souls)?> pet,
        IReadOnlyDictionary<uint, (int Level, int Souls)> atOpen, long nowMs)
    {
        var lines = new List<Line>();
        foreach (var page in pages.Where(p => p.RefreshMs > nowMs))
        foreach (var slot in page.Slots)
        {
            var id = PetData.PetOfItem(slot.Item);
            if (id == 0 || lines.Any(l => l.Pet == id)) continue;
            var (level, souls) = pet(id) ?? (0, 0);
            if (level >= Highest) continue;
            var bought = atOpen.TryGetValue(id, out var was) && was != (level, souls);
            lines.Add(new Line(id, PetData.NameOf(id), level, souls, PetFrames.SoulsToLevelUp(level), slot.SoldOut || bought));
        }
        return lines.OrderBy(l => l.SoldOut).ThenBy(l => l.Level > 0).ThenBy(l => l.Need - l.Souls).ThenBy(l => l.Name).ToList();
    }

    /// <summary>The character's pets: from this log-in (kept up to date), else as last stored.</summary>
    private Func<uint, (int Level, int Souls)?> Pets(KitCounters k)
    {
        if (k.Pets is { } live)
        {
            var map = live.Pets.ToDictionary(p => p.Id, p => (p.Level, p.Souls));
            return id => map.TryGetValue(id, out var p) ? p : null;
        }
        var ch = _book.Characters.FirstOrDefault(c => c.Name == k.Character);
        return id => ch is not null && ch.Pets.TryGetValue(id, out var p) ? (p.Level, p.Souls) : null;
    }

    private void Tick()
    {
        var k = _counters();
        var tick = Environment.TickCount64;
        // a replay runs on the recording's clock
        var nowMs = _live() ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : k?.SeenMs ?? 0;
        if (k?.Shop is { } pages && k.ShopMs != _shopMs)
        {
            _shopMs = k.ShopMs;
            var pet = Pets(k);
            var any = false;
            foreach (var id in pages.Where(p => p.RefreshMs > nowMs).SelectMany(p => p.Slots).Select(s => PetData.PetOfItem(s.Item)))
            {
                if (id == 0) continue;
                any = true;
                if (!_atOpen.ContainsKey(id)) _atOpen[id] = pet(id) ?? (0, 0);
            }
            if (any)
            {
                if (!_open) _sawMenu = false;
                _open = true;
                _since = tick;
                _version = -1;
            }
        }
        if (_open)
        {
            // the shop is a game menu: it is closed when the pointer hides again (in a replay after a few seconds)
            var menu = KitOverlays.MenuOpen;
            if (menu) _sawMenu = true;
            if (k is null || _sawMenu && !menu || !_sawMenu && tick - _since > 5000) EndShop(false);
        }
        if (_open && k is not null && k.Version != _version)
        {
            _version = k.Version;
            _lines = Lines(k.Shop ?? [], Pets(k), _atOpen, nowMs);
            Fit();
            Invalidate();
        }
        var show = _open && (!_live() || GameFront.GameOrKitInFront());
        if (show == Visible) return;
        if (show) Show();
        else Hide();
    }

    private void EndShop(bool byHand)
    {
        _open = false;
        _atOpen.Clear();
        if (byHand) Hide();
    }

    private const int HeadH = 30, RowH = 36, PadX = 10;

    private void Fit()
    {
        var h = D(HeadH) + D(RowH) * Math.Max(1, _lines.Count) + D(6);
        if (Height != h) Height = h;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Setup(g);
        using (var border = new Pen(Theme.Line)) g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        TextRenderer.DrawText(g, "Black Cloud Merchant", _title, new Point(D(PadX), D(7)), Theme.Text, TextFormatFlags.NoPrefix);
        var tag = "pets for sale";
        var tagSize = TextRenderer.MeasureText(g, tag, _small, Size.Empty, TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, tag, _small, new Point(Width - D(PadX) - tagSize.Width, D(9)), Theme.Dim, TextFormatFlags.NoPrefix);
        var y = D(HeadH);
        if (_lines.Count == 0)
        {
            TextRenderer.DrawText(g, "Every pet here is at the highest level", _small, new Point(D(PadX), y + D(10)), Theme.Dim,
                TextFormatFlags.NoPrefix);
            return;
        }
        foreach (var l in _lines)
        {
            var dim = l.SoldOut;
            TextRenderer.DrawText(g, l.Name, _name, new Rectangle(D(PadX), y + D(2), Width - D(2 * PadX + 60), D(18)),
                dim ? Theme.Faint : Theme.Text, TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            var right = l.SoldOut ? "sold out" : l.Level == 0 ? "new" : "";
            if (right.Length > 0)
            {
                var size = TextRenderer.MeasureText(g, right, _small, Size.Empty, TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, right, _small, new Point(Width - D(PadX) - size.Width, y + D(4)),
                    l.SoldOut ? Theme.Faint : Theme.Accent, TextFormatFlags.NoPrefix);
            }
            // the level as dots, then the souls towards the next one
            var dot = D(6);
            for (var i = 0; i < Highest; i++)
            {
                var r = new Rectangle(D(PadX) + i * (dot + D(3)), y + D(22), dot, dot);
                if (i < l.Level)
                {
                    using var fill = new SolidBrush(dim ? Theme.Faint : Theme.Accent);
                    g.FillEllipse(fill, r);
                }
                else
                {
                    using var ring = new Pen(Theme.Faint);
                    g.DrawEllipse(ring, r);
                }
            }
            var souls = l.Level == 0 ? "not in your collection yet" : $"{l.Souls}/{l.Need} souls";
            TextRenderer.DrawText(g, souls, _small, new Point(D(PadX) + Highest * (dot + D(3)) + D(4), y + D(18)),
                dim ? Theme.Faint : Theme.Dim, TextFormatFlags.NoPrefix);
            y += D(RowH);
        }
    }

    /// <summary>Top right of the main screen, below the game's currencies.</summary>
    public Point Home()
    {
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        return new Point(area.Right - Width - D(330), area.Y + D(70));
    }

    private Point Place()
    {
        var home = Home();
        var p = _book.ShopX is { } x && _book.ShopY is { } y ? new Point(x, y) : home;
        if (p.X <= -4000) return p; // a preview
        return Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(new Rectangle(p, Size))) ? p : home;
    }

    public void ResetPosition()
    {
        _book.ShopX = _book.ShopY = null;
        Location = Place();
        _book.Save();
    }

    public void SavePosition()
    {
        if (_book.ShopX == Left && _book.ShopY == Top) return;
        _book.ShopX = Left;
        _book.ShopY = Top;
        _book.Save();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        _press = e.Location;
        _grab = e.Location;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_press is not { } start) return;
        if (!_dragging && (Math.Abs(e.X - start.X) > D(4) || Math.Abs(e.Y - start.Y) > D(4))) _dragging = true;
        if (_dragging) Location = new Point(Cursor.Position.X - _grab.X, Cursor.Position.Y - _grab.Y);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var dragged = _dragging;
        _press = null;
        _dragging = false;
        if (dragged)
        {
            SavePosition();
            return;
        }
        if (e.Button != MouseButtons.Right) return;
        _menu.Items.Clear();
        _menu.Items.Add(new ToolStripMenuItem("Hide it until the next shop", null, (_, _) => EndShop(true)));
        _menu.Items.Add(new ToolStripMenuItem("Put it back at the top right", null, (_, _) => ResetPosition()));
        _menu.Show(Cursor.Position);
    }

    /// <summary>A picture with a made-up shop (off every screen, nothing is saved).</summary>
    public static void Shot(ChecklistBook book, KitCounters counters, string png)
    {
        book.ShopX = -4000;
        book.ShopY = 0;
        using var f = new PetShopOverlay(book, () => counters, () => false) { ShowInTaskbar = false };
        f.Tick();
        f.Show();
        Application.DoEvents();
        using var bmp = new Bitmap(f.Width, f.Height);
        f.DrawToBitmap(bmp, new Rectangle(Point.Empty, f.Size));
        bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
        f.Close();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _menu.Dispose();
            _title.Dispose();
            _name.Dispose();
            _small.Dispose();
        }
        base.Dispose(disposing);
    }
}
