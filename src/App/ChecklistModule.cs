using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using DaevaKit.Kit;
using DpsMeter.App;
using DpsMeter.Meter;
using SharpPcap;

namespace DaevaKit;

/// <summary>
/// Character tracker, like the Shugo app: one card per character with Odyle energy, tickets and entries from the game,
/// what is about to go to waste and what is left to do today and this week. Your own checkmarks and counters clear
/// themselves at the daily or weekly reset. The character that logs in is added by itself, with its class and combat
/// power, and its card sits on top of the game (the overlay). Like the meter it keeps track the whole time the kit runs,
/// also while it is switched off, so the cards are complete when it is switched on.
/// </summary>
internal sealed class ChecklistModule : IKitModule, IKitCollector
{
    private IKitHost? _host;
    private ChecklistBook? _book;
    private bool _on;
    private ChecklistActions? _actions;
    private ChecklistForm? _form;
    private PetsForm? _pets;
    private CharacterOverlay? _overlay;
    private PetShopOverlay? _shop;
    private System.Windows.Forms.Timer? _timer;
    /// <summary>Version of the counters last taken over, per character.</summary>
    private readonly Dictionary<string, int> _countersVersion = new(StringComparer.Ordinal);

    public string Id => "chars";

    public string Name => "Character tracker";

    public string Description =>
        "Your characters like in the Shugo app: Odyle energy, tickets and entries straight from the game, what is about to " +
        "go to waste, and what is left to do today and this week. Your own checkmarks and counters clear themselves at the " +
        "resets. The card of the character you play sits on top of the game, and at the Black Cloud Merchant a list " +
        "shows your souls of the pets for sale.";

    public Image Icon { get; } = DrawIcon();

    public bool Running => _on;

    public bool Busy => false;

    public string Status
    {
        get
        {
            if (!_on || _book is not { } b) return _book?.ShopOverlay == true
                ? "off · still keeps track of your characters and shows the merchant's pets"
                : "off · still keeps track of your characters in the background";
            var now = DateTime.UtcNow;
            var cards = b.Characters.Select(c => CharacterSummary.Build(b, c, now)).ToList();
            var waste = CharacterSummary.AllWaste(cards).Count;
            return $"{b.Characters.Count} character{(b.Characters.Count == 1 ? "" : "s")}" +
                   (waste > 0 ? $" · {waste} about to go to waste" : "") +
                   $" · weekly reset in {CharacterSummary.Short(ChecklistBook.NextWeekly(now) - now)}";
        }
    }

    public IReadOnlyList<KitAction> Actions => !_on || _book is null
        ? []
        : [new("Open the checklist", Open), new(_book.Overlay ? "Hide the overlay" : "Show the overlay", ToggleOverlay)];

    /// <summary>Loads the checklist and keeps it up to date from now on, switched on or off (UI thread). In a replay the
    /// file is read but never written: a recording must not change your characters.</summary>
    public void Prepare(IKitHost host)
    {
        if (_book is not null) return;
        _host = host;
        _book = ChecklistBook.Load(Path.Combine(KitPaths.Root, "characters.json"));
        if (!host.Live) _book.FilePath = null;
        if (_book.ApplyResets(DateTime.UtcNow)) _book.Save();
        _timer = new System.Windows.Forms.Timer { Interval = 2000 };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        // the Black Cloud Merchant's list comes also while the tracker is switched off
        if (_book.ShopOverlay) ShowShop();
    }

    public void Collect(RawCapture raw, string iface, string? desc)
    {
        // the kit tells who is logged in (IKitHost.Character) and the game's counters (IKitHost.AllCounters)
    }

    public void Shutdown()
    {
        CloseShop();
        _timer?.Stop();
        _timer?.Dispose();
        _timer = null;
        _book?.Save();
    }

    public void Start(IKitHost host)
    {
        if (_on) return;
        Prepare(host);
        if (_book is null) return;
        _on = true;
        if (_book.ApplyResets(DateTime.UtcNow)) _book.Save();
        _actions = new ChecklistActions(_book, Current, Changed);
        if (_book.Overlay) ShowOverlay();
    }

    public void Stop()
    {
        if (!_on) return;
        _on = false;
        CloseOverlay();
        if (_form is { } f)
        {
            _form = null;
            f.SaveBounds();
            f.Close();
            f.Dispose();
        }
        _pets?.Close();
        _pets = null;
        _book?.Save();
        _actions = null;
    }

    public void OnPacket(RawCapture raw, string iface, string? desc)
    {
        // everything comes from the kit (see Collect)
    }

    public void FillMenu(ToolStripItemCollection items)
    {
        items.Clear();
        if (_book is null) return;
        var merchant = new ToolStripMenuItem("Black Cloud Merchant: your souls of the pets for sale", null, (_, _) => ToggleShop())
            { Checked = _book.ShopOverlay };
        if (!_on)
        {
            // switched off: the settings (the tracker keeps counting in the background), saved for the next switch-on
            items.Add(new ToolStripMenuItem("Overlay in the game", null, (_, _) =>
            {
                _book.Overlay = !_book.Overlay;
                Changed();
            }) { Checked = _book.Overlay });
            items.Add(new ToolStripMenuItem("Overlay only outside dungeons and raids", null, (_, _) =>
            {
                _book.OverlayOutsideInstances = !_book.OverlayOutsideInstances;
                Changed();
            }) { Checked = _book.OverlayOutsideInstances });
            items.Add(merchant); // comes also while the tracker is off
            items.Add(new ToolStripMenuItem("Open the data folder", null, (_, _) => KitText.Open(KitPaths.Root)));
            return;
        }
        items.Add(new ToolStripMenuItem("Open the character tracker", null, (_, _) => Open()));
        items.Add(new ToolStripMenuItem("Pets of your characters …", null, (_, _) => OpenPets()));
        items.Add(new ToolStripMenuItem("Overlay in the game", null, (_, _) => ToggleOverlay()) { Checked = _book.Overlay });
        items.Add(new ToolStripMenuItem("Overlay only outside dungeons and raids", null, (_, _) =>
        {
            _book.OverlayOutsideInstances = !_book.OverlayOutsideInstances;
            Changed();
        }) { Checked = _book.OverlayOutsideInstances });
        items.Add(new ToolStripMenuItem("Put the overlay back at the left edge", null, (_, _) => _overlay?.ResetPosition()) { Enabled = _overlay is not null });
        items.Add(merchant);
        items.Add(new ToolStripMenuItem("Open the data folder", null, (_, _) => KitText.Open(KitPaths.Root)));
    }

    private string? Current() => _host?.Character?.Name;

    private void Open()
    {
        if (_book is null || _actions is null) return;
        if (_form is null || _form.IsDisposed)
        {
            _form = new ChecklistForm(_book, _actions, Current, ToggleOverlay, OpenPets);
            _form.FormClosed += (_, _) => _form = null;
        }
        _form.Show();
        if (_form.WindowState == FormWindowState.Minimized) _form.WindowState = FormWindowState.Normal;
        _form.Activate();
    }

    private void OpenPets()
    {
        if (!_on || _book is null) return;
        if (_pets is null || _pets.IsDisposed)
        {
            PetData.Reload(); // a pets.json of your own may be new
            _pets = new PetsForm(_book, Current);
            _pets.FormClosed += (_, _) => _pets = null;
        }
        _pets.Show();
        if (_pets.WindowState == FormWindowState.Minimized) _pets.WindowState = FormWindowState.Normal;
        _pets.Activate();
    }

    private void ToggleOverlay()
    {
        if (!_on || _book is null) return;
        _book.Overlay = !_book.Overlay;
        if (_book.Overlay) ShowOverlay();
        else CloseOverlay();
        Changed();
    }

    private void ShowOverlay()
    {
        if (_book is null || _actions is null || _overlay is not null) return;
        _overlay = new CharacterOverlay(_book, _actions, Current, () => _host?.Live ?? true,
            () => KitZones.IsInstance(_host?.Zone ?? 0), Open, ToggleOverlay);
        var o = _overlay;
        KitOverlays.Register(new KitOverlay
        {
            Id = "character", Name = "Character card", Form = o, Home = o.Home, Save = o.SavePosition, HidesItself = true,
        });
    }

    private void ToggleShop()
    {
        if (_book is null) return;
        _book.ShopOverlay = !_book.ShopOverlay;
        if (_book.ShopOverlay) ShowShop();
        else CloseShop();
        _book.Save();
    }

    /// <summary>The list at the Black Cloud Merchant: waits hidden for the shop.</summary>
    private void ShowShop()
    {
        if (_book is null || _shop is not null) return;
        _shop = new PetShopOverlay(_book, () => _host?.Counters, () => _host?.Live ?? true);
        var o = _shop;
        KitOverlays.Register(new KitOverlay
        {
            Id = "merchant", Name = "Black Cloud Merchant", Form = o, Home = o.Home, Save = o.SavePosition, HidesItself = true,
        });
    }

    private void CloseShop()
    {
        var o = _shop;
        _shop = null;
        if (o is null) return;
        o.SavePosition();
        o.Close();
        o.Dispose();
    }

    private void CloseOverlay()
    {
        var o = _overlay;
        _overlay = null;
        if (o is null) return;
        o.SavePosition();
        o.Close();
        o.Dispose();
    }

    /// <summary>A value, a line or a character changed: save and show it.</summary>
    private void Changed()
    {
        _book?.Save();
        _form?.RefreshCards();
        _overlay?.RefreshCard();
    }

    /// <summary>Every 2 s, switched on or off: the resets, the logged-in character and the game's counters of every
    /// character seen; while on also the countdowns on the cards.</summary>
    private void Tick()
    {
        if (_book is null) return;
        var changed = _book.ApplyResets(DateTime.UtcNow);
        var pets = false;
        if (_host?.Character is { } c && _book.Seen(c.Name, c.Class, c.Power)) changed = true;
        foreach (var k in _host?.AllCounters ?? [])
        {
            if (_countersVersion.TryGetValue(k.Character, out var v) && v == k.Version) continue;
            _countersVersion[k.Character] = k.Version;
            if (_book.TakeCounters(k.Character, k.Values, k.SeenMs, k.Complete)) changed = true;
            if (k.Pets is { } collection && _book.TakePets(k.Character, collection, k.PetsMs)) changed = pets = true;
            if (k.Daily is { } daily && _book.TakeDaily(k.Character, daily)) changed = true;
        }
        if (changed) _book.Save();
        if (pets) _pets?.RefreshPets();
        if (!_on) return;
        _form?.RefreshCards();
        _overlay?.RefreshCard();
    }

    public static string Ago(long ms) =>
        ms >= 86_400_000 ? $"{ms / 86_400_000} d" : ms >= 3_600_000 ? $"{ms / 3_600_000} h" : $"{Math.Max(1, ms / 60_000)} min";

    private static Bitmap DrawIcon()
    {
        var b = new Bitmap(48, 48);
        using var g = Graphics.FromImage(b);
        Theme.Setup(g);
        using var back = new SolidBrush(Theme.Header);
        using (var path = Theme.Rounded(new RectangleF(1, 1, 46, 46), 10)) g.FillPath(back, path);
        using var line = new SolidBrush(Theme.Dim);
        using var tick = new Pen(KitStyle.Red, 3f) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
        for (var i = 0; i < 3; i++)
        {
            var y = 12 + i * 11;
            using (var box = new Pen(Theme.Dim, 2f)) g.DrawRectangle(box, 9, y, 8, 8);
            g.FillRectangle(line, 22, y + 3, 17, 3);
            if (i < 2) g.DrawLines(tick, [new PointF(10, y + 4), new PointF(13, y + 7), new PointF(19, y - 1)]);
        }
        return b;
    }
}

/// <summary>What a click on a card does, and the menus of characters and lines (for the window and the overlay).</summary>
internal sealed class ChecklistActions(ChecklistBook book, Func<string?> current, Action changed)
{
    public ChecklistBook Book => book;

    public string? Current => current();

    /// <summary>Left: tick a checkmark, count one up, write a note. Right: the menu of the character or the line.</summary>
    public void Click(CardTarget t, MouseButtons button, IWin32Window owner)
    {
        var ch = t.Character;
        if (button == MouseButtons.Right)
        {
            if (t.Part == CardPart.Header) CharacterMenu(ch, owner);
            else if (t.Column is { } col) RowMenu(ch, col, owner);
            return;
        }
        if (button != MouseButtons.Left || t.Part != CardPart.Row || t.Column is not { } c) return;
        switch (t.Kind)
        {
            case RowKind.Check:
                ch.Set(c.Id, ch.Get(c.Id) == "1" ? "" : "1");
                break;
            case RowKind.Count:
                ch.Set(c.Id, Math.Min(c.Max > 0 ? c.Max : 999, ch.Count(c.Id) + 1).ToString());
                break;
            case RowKind.Note:
                if (Ask(owner, $"{c.Name} – {ch.Name}", ch.Get(c.Id)) is not { } text) return;
                if (c.Kind == ColumnKind.Number)
                {
                    // digits only (spaces, dots and commas as thousands separators are dropped)
                    var digits = new string(text.Where(x => char.IsDigit(x) || x == '-').ToArray());
                    text = long.TryParse(digits, out var n) ? n.ToString() : "";
                }
                ch.Set(c.Id, text);
                break;
            default:
                return;
        }
        changed();
    }

    public void CharacterMenu(ChecklistCharacter ch, IWin32Window owner)
    {
        var menu = Theme.Menu();
        var index = book.Characters.IndexOf(ch);
        menu.Items.Add(new ToolStripMenuItem(ch.Name) { Enabled = false });
        menu.Items.Add(new ToolStripMenuItem("Move left", null, (_, _) => Swap(book.Characters, index, -1)) { Enabled = index > 0 });
        menu.Items.Add(new ToolStripMenuItem("Move right", null, (_, _) => Swap(book.Characters, index, 1))
            { Enabled = index >= 0 && index < book.Characters.Count - 1 });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("New line for all characters …", null, (_, _) => AddRow(owner)));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem($"Delete \"{ch.Name}\" …", null, (_, _) =>
        {
            if (MessageBox.Show(owner, $"Delete {ch.Name} and everything ticked for this character?", "Character tracker",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            book.Characters.Remove(ch);
            changed();
        }));
        menu.Show(Cursor.Position);
    }

    public void RowMenu(ChecklistCharacter ch, ChecklistColumn col, IWin32Window owner)
    {
        var menu = Theme.Menu();
        menu.Items.Add(new ToolStripMenuItem(col.Name) { Enabled = false });
        if (col.IsCount)
        {
            menu.Items.Add(new ToolStripMenuItem("One more", null, (_, _) => SetCount(ch, col, ch.Count(col.Id) + 1)));
            menu.Items.Add(new ToolStripMenuItem("One less", null, (_, _) => SetCount(ch, col, ch.Count(col.Id) - 1)));
            menu.Items.Add(new ToolStripSeparator());
        }
        menu.Items.Add(new ToolStripMenuItem("Rename …", null, (_, _) =>
        {
            if (Ask(owner, "Name of the line", col.Name) is { Length: > 0 } name)
            {
                col.Name = name;
                changed();
            }
        }));
        var kind = new ToolStripMenuItem("Kind");
        foreach (var k in Enum.GetValues<ColumnKind>().Where(k => k != ColumnKind.Game))
            kind.DropDownItems.Add(new ToolStripMenuItem(ChecklistColumn.KindName(k), null, (_, _) => SetKind(col, k)) { Checked = col.Kind == k });
        Styled(kind, menu);
        menu.Items.Add(kind);
        menu.Items.Add(GameMenu(ch, col, menu));
        if (col.IsCount || col.Kind == ColumnKind.Game)
        {
            var shown = col.Kind == ColumnKind.Game && col.Max == 0 ? GameCounters.MaxOf(col.Counter) : col.Max;
            menu.Items.Add(new ToolStripMenuItem($"Limit ({shown}) …", null, (_, _) =>
            {
                if (int.TryParse(Ask(owner, col.Kind == ColumnKind.Game ? "The most there can be (0: as known)" : "Count up to", shown.ToString()), out var max) &&
                    max is >= 0 and <= 99_999 && (max > 0 || col.Kind == ColumnKind.Game))
                {
                    col.Max = max;
                    changed();
                }
            }));
        }
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Move up", null, (_, _) => Move(col, -1)) { Enabled = Neighbour(col, -1) >= 0 });
        menu.Items.Add(new ToolStripMenuItem("Move down", null, (_, _) => Move(col, 1)) { Enabled = Neighbour(col, 1) >= 0 });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem($"Delete \"{col.Name}\" for all characters …", null, (_, _) =>
        {
            if (MessageBox.Show(owner, $"Delete the line {col.Name} with its values for all characters?", "Character tracker",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            book.Columns.Remove(col);
            foreach (var c in book.Characters) c.Values.Remove(col.Id);
            changed();
        }));
        menu.Show(Cursor.Position);
    }

    private void SetCount(ChecklistCharacter ch, ChecklistColumn col, int n)
    {
        n = Math.Clamp(n, 0, col.Max > 0 ? col.Max : 999);
        ch.Set(col.Id, n > 0 ? n.ToString() : "");
        changed();
    }

    /// <summary>Where a line is on the card: energy, tickets, today, this week or notes. Lines move only within it.</summary>
    private static int Group(ChecklistColumn c) =>
        c.Kind == ColumnKind.Game && c.Counter == GameCounters.OdyleEnergy ? 0
        : c.Kind == ColumnKind.Game && GameCounters.IsTicket(c.Counter) ? 1
        : c.Kind is ColumnKind.Number or ColumnKind.Text ? 4
        : c.Daily || c.Kind == ColumnKind.Game && GameCounters.IsDaily(c.Counter) ? 2 : 3;

    private int Neighbour(ChecklistColumn col, int by)
    {
        var at = book.Columns.IndexOf(col);
        for (var i = at + by; i >= 0 && i < book.Columns.Count; i += by)
            if (Group(book.Columns[i]) == Group(col)) return i;
        return -1;
    }

    private void Move(ChecklistColumn col, int by)
    {
        var at = book.Columns.IndexOf(col);
        var to = Neighbour(col, by);
        if (at < 0 || to < 0) return;
        (book.Columns[at], book.Columns[to]) = (book.Columns[to], book.Columns[at]);
        changed();
    }

    private static void Styled(ToolStripMenuItem item, ContextMenuStrip menu)
    {
        if (item.DropDown is not ToolStripDropDownMenu dd) return;
        dd.ShowImageMargin = false;
        dd.ShowCheckMargin = true;
        dd.Renderer = menu.Renderer;
    }

    /// <summary>"From the game ▸": the counters the kit has seen for the character, the known ones by name, then those
    /// that changed lately (the one you just used is at the top), then all others.</summary>
    private ToolStripMenuItem GameMenu(ChecklistCharacter ch, ChecklistColumn col, ContextMenuStrip menu)
    {
        var item = new ToolStripMenuItem("From the game");
        var now = ChecklistBook.Ms(DateTime.UtcNow);
        ToolStripMenuItem Entry(uint id)
        {
            var c = book.Counter(ch, id);
            var value = c is null ? "not seen yet" : GameCounters.Text(c.Count, c);
            var was = c is { ChangedMs: > 0 } ? $"   ({c.Before} → {c.Count}, {ChecklistModule.Ago(now - c.ChangedMs)} ago)" : "";
            return new ToolStripMenuItem($"{GameCounters.NameOf(id)}:  {value}{was}", null, (_, _) =>
            {
                col.Kind = ColumnKind.Game;
                col.Counter = id;
                changed();
            }) { Checked = col.Kind == ColumnKind.Game && col.Counter == id };
        }
        foreach (var id in GameCounters.Known.Keys) item.DropDownItems.Add(Entry(id));
        var seen = ch.Game.Keys.Concat(book.Shared.Keys).Where(id => !GameCounters.Known.ContainsKey(id)).Distinct()
            .Select(id => (Id: id, C: book.Counter(ch, id)!)).ToList();
        var lately = seen.Where(x => x.C.ChangedMs > 0).OrderByDescending(x => x.C.ChangedMs).Take(12).ToList();
        if (lately.Count > 0)
        {
            item.DropDownItems.Add(new ToolStripSeparator());
            foreach (var x in lately) item.DropDownItems.Add(Entry(x.Id));
        }
        var others = seen.Except(lately).OrderBy(x => x.Id).ToList();
        if (others.Count > 0)
        {
            var all = new ToolStripMenuItem($"All other counters ({others.Count})");
            foreach (var x in others) all.DropDownItems.Add(Entry(x.Id));
            Styled(all, menu);
            item.DropDownItems.Add(new ToolStripSeparator());
            item.DropDownItems.Add(all);
        }
        Styled(item, menu);
        return item;
    }

    private void SetKind(ChecklistColumn col, ColumnKind kind)
    {
        if (col.Kind == kind) return;
        // values that do not fit the new kind go
        foreach (var ch in book.Characters)
        {
            var v = ch.Get(col.Id);
            var keep = kind switch
            {
                ColumnKind.WeeklyCheck or ColumnKind.DailyCheck => v == "1",
                ColumnKind.WeeklyCount or ColumnKind.DailyCount or ColumnKind.Number => long.TryParse(v, out _),
                _ => true,
            };
            if (!keep) ch.Values.Remove(col.Id);
        }
        col.Kind = kind;
        if (col.IsCount && col.Max <= 0) col.Max = 10;
        changed();
    }

    public void AddCharacter(IWin32Window owner)
    {
        if (Ask(owner, "Name of the character", "") is not { Length: > 0 } name) return;
        if (book.Characters.Any(c => c.Name == name)) return;
        book.Characters.Add(new ChecklistCharacter { Name = name });
        changed();
    }

    public void AddRow(IWin32Window owner)
    {
        if (Ask(owner, "Name of the new line (a weekly checkmark; right-click it to change the kind)", "") is not { Length: > 0 } name) return;
        book.Columns.Add(new ChecklistColumn { Name = name, Kind = ColumnKind.WeeklyCheck });
        changed();
    }

    private void Swap<T>(List<T> list, int index, int by)
    {
        var to = index + by;
        if (index < 0 || to < 0 || to >= list.Count) return;
        (list[index], list[to]) = (list[to], list[index]);
        changed();
    }

    /// <summary>A small dark input box; null when cancelled.</summary>
    public static string? Ask(IWin32Window owner, string question, string value)
    {
        using var font = Theme.Ui(9.5f);
        using var f = new Form
        {
            Text = "Character tracker", FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
            StartPosition = FormStartPosition.CenterScreen, BackColor = Theme.Back, ForeColor = Theme.Text, Font = font,
            AutoScaleMode = AutoScaleMode.Dpi, ClientSize = new Size(380, 118), ShowInTaskbar = false, TopMost = true,
        };
        var label = new Label { Text = question, AutoSize = false, Location = new Point(12, 10), Size = new Size(356, 36), UseMnemonic = false };
        var box = new TextBox { Text = value, Location = new Point(12, 48), Width = 356, BackColor = Theme.Panel, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
        var ok = ChecklistForm.Btn("OK", (_, _) => f.DialogResult = DialogResult.OK);
        var cancel = ChecklistForm.Btn("Cancel", (_, _) => f.DialogResult = DialogResult.Cancel);
        ok.Location = new Point(200, 80);
        cancel.Location = new Point(280, 80);
        f.Controls.AddRange([label, box, ok, cancel]);
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        f.HandleCreated += (_, _) => ChecklistForm.DarkTitle(f.Handle);
        return f.ShowDialog(owner) == DialogResult.OK ? box.Text.Trim() : null;
    }
}

/// <summary>The cards of all characters, with what goes to waste on top; scrolls when there are many.</summary>
internal sealed class CardsView : Panel
{
    private const TextFormatFlags Flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                                          TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;

    private readonly ChecklistBook _book;
    private readonly Func<string?> _current;
    private readonly CardPainter _paint;
    private readonly List<CardTarget> _targets = new();
    private readonly Font _title = Theme.Ui(15f, FontStyle.Bold);
    private readonly Font _sub = Theme.Ui(9.5f);
    private readonly Font _label = Theme.Ui(7.5f, FontStyle.Bold);
    private readonly Font _bold = Theme.Ui(9f, FontStyle.Bold);
    private readonly Font _small = Theme.Ui(8f);
    private readonly Font _smallBold = Theme.Ui(8f, FontStyle.Bold);
    private List<CharacterSummary> _cards = new();
    private Point _mouse = new(-1, -1);
    private int _hot = -1;

    public event Action<CardTarget, MouseButtons>? TargetClicked;

    public CardsView(ChecklistBook book, Func<string?> current)
    {
        _book = book;
        _current = current;
        DoubleBuffered = true;
        ResizeRedraw = true;
        AutoScroll = true;
        BackColor = Theme.Back;
        _paint = new CardPainter(DeviceDpi / 96f);
        Scroll += (_, _) => Invalidate();
    }

    private int D(int px) => _paint.D(px);

    public void RefreshCards()
    {
        var now = DateTime.UtcNow;
        _cards = _book.Characters.Select(c => CharacterSummary.Build(_book, c, now)).ToList();
        AutoScrollMinSize = new Size(0, Arrange(null));
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        AutoScrollMinSize = new Size(0, Arrange(null));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Theme.Setup(e.Graphics);
        Arrange(e.Graphics);
    }

    /// <summary>Draws everything (g null: only measures); returns the height of the whole content.</summary>
    private int Arrange(Graphics? g)
    {
        var now = DateTime.UtcNow;
        var oy = g is null ? 0 : AutoScrollPosition.Y;
        var pad = D(18);
        var width = ClientSize.Width;
        var y = pad;
        var waste = CharacterSummary.AllWaste(_cards);
        if (g is not null)
        {
            _targets.Clear();
            var left = _cards.Sum(c => c.LeftToDo);
            TextRenderer.DrawText(g, "Your characters", _title, new Rectangle(pad, y + oy, width / 2, D(30)), Theme.Text, Flags);
            var sub = $"{_cards.Count} character{(_cards.Count == 1 ? "" : "s")}  ·  {waste.Count} about to go to waste  ·  {left} left to do";
            TextRenderer.DrawText(g, sub, _sub, new Rectangle(pad, y + D(32) + oy, width - 2 * pad, D(20)), Theme.Dim, Flags);
            // the resets, top right
            var daily = ChecklistBook.NextDaily(now);
            var weekly = ChecklistBook.NextWeekly(now);
            var r1 = new Rectangle(width / 2, y + D(4) + oy, width / 2 - pad, D(20));
            var r2 = new Rectangle(width / 2, y + D(26) + oy, width / 2 - pad, D(20));
            DrawRight(g, r1, ("Daily reset in ", _small, Theme.Dim), (CharacterSummary.Short(daily - now), _smallBold, Theme.Text));
            DrawRight(g, r2, ("Weekly reset ", _small, Theme.Dim),
                (weekly.ToLocalTime().ToString("ddd HH:mm", System.Globalization.CultureInfo.InvariantCulture), _smallBold, Theme.Text),
                ("  ·  in ", _small, Theme.Dim), (CharacterSummary.Short(weekly - now), _smallBold, Theme.Text));
        }
        y += D(66);

        if (waste.Count > 0)
        {
            if (g is not null)
            {
                var head = new Rectangle(pad, y + oy, width - 2 * pad, D(18));
                var w = DrawRun(g, pad, head, "DON'T MISS", _label, Theme.Dim);
                DrawRun(g, w + D(10), head, $"{waste.Count} going to waste  ·  use them before their next refill", _small, CardPainter.WasteText);
            }
            y += D(24);
            int cw = D(262), chh = D(50), x = pad;
            foreach (var (item, who) in waste)
            {
                if (x + cw > width - pad && x > pad)
                {
                    x = pad;
                    y += chh + D(8);
                }
                if (g is not null) WasteCard(g, new Rectangle(x, y + oy, cw, chh), item, who, now);
                x += cw + D(8);
            }
            y += chh + D(20);
        }

        if (_cards.Count == 0)
        {
            if (g is not null)
                TextRenderer.DrawText(g, "No character yet. Log in with one: the kit adds it by itself, with its class, CP and the game's values.",
                    _sub, new Rectangle(pad, y + oy, width - 2 * pad, D(24)), Theme.Dim, Flags);
            return y + D(40);
        }

        // the cards, each in the shortest column
        var cardW = _paint.CardWidth;
        var gap = D(14);
        var cols = Math.Max(1, (width - 2 * pad + gap) / (cardW + gap));
        var heights = Enumerable.Repeat(y, cols).ToArray();
        var current = _current();
        foreach (var s in _cards)
        {
            var c = Array.IndexOf(heights, heights.Min());
            var at = new Point(pad + c * (cardW + gap), heights[c] + oy);
            var h = g is not null
                ? _paint.Paint(g, s, at, cardW, s.Character.Name == current, _targets, _mouse)
                : _paint.Measure(s, cardW);
            heights[c] += h + gap;
        }
        return heights.Max() + pad;
    }

    private void WasteCard(Graphics g, Rectangle r, WasteInfo w, ChecklistCharacter? who, DateTime now)
    {
        var mode = g.SmoothingMode;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var path = Theme.Rounded(r, D(8)))
        {
            using (var fill = new SolidBrush(CardPainter.Back)) g.FillPath(fill, path);
            using var pen = new Pen(Theme.Line);
            g.DrawPath(pen, path);
        }
        using (var bar = new SolidBrush(CardPainter.Waste)) g.FillRectangle(bar, r.X + 1, r.Y + D(6), D(3), r.Height - D(12));
        g.SmoothingMode = mode;
        var top = new Rectangle(r.X + D(12), r.Y + D(5), r.Width - D(22), D(20));
        var bottom = new Rectangle(r.X + D(12), r.Y + D(25), r.Width - D(22), D(20));
        var value = DrawRight(g, top, (w.Value, _bold, Theme.Text));
        TextRenderer.DrawText(g, w.Label, _bold, Rectangle.FromLTRB(top.X, top.Y, value - D(8), top.Bottom), Theme.Text, Flags);
        var lost = DrawRight(g, bottom, ("lost in ", _small, CardPainter.WasteText), (CharacterSummary.Short(w.LostUtc - now), _smallBold, CardPainter.WasteText));
        TextRenderer.DrawText(g, who?.Name ?? "Account", _small, Rectangle.FromLTRB(bottom.X, bottom.Y, lost - D(8), bottom.Bottom),
            who is { Class: > 0 } ? ClassInfo.Color(who.Class) : Theme.Dim, Flags);
    }

    private static int DrawRun(Graphics g, int x, Rectangle line, string text, Font font, Color color)
    {
        var w = TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
        TextRenderer.DrawText(g, text, font, new Rectangle(x, line.Y, Math.Max(0, Math.Min(w + 2, line.Right - x)), line.Height), color, Flags);
        return x + w;
    }

    /// <summary>Text pieces ending at the right edge of <paramref name="line"/>; returns where they start.</summary>
    private static int DrawRight(Graphics g, Rectangle line, params (string Text, Font Font, Color Color)[] runs)
    {
        var x = line.Right - runs.Sum(r => TextRenderer.MeasureText(r.Text, r.Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width);
        var start = x;
        foreach (var (text, font, color) in runs) x = DrawRun(g, x, new Rectangle(line.X, line.Y, line.Width + D0, line.Height), text, font, color);
        return start;
    }

    private const int D0 = 4;

    private int HitIndex(Point p)
    {
        for (var i = 0; i < _targets.Count; i++)
            if (_targets[i].Bounds.Contains(p))
                return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        _mouse = e.Location;
        var hit = HitIndex(e.Location);
        var hot = hit >= 0 && _targets[hit].Clickable ? hit : -1;
        Cursor = hot >= 0 ? Cursors.Hand : Cursors.Default;
        if (hot == _hot) return;
        _hot = hot;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _mouse = new Point(-1, -1);
        _hot = -1;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var hit = HitIndex(e.Location);
        if (hit >= 0) TargetClicked?.Invoke(_targets[hit], e.Button);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        if (FindForm() is { } f && f.ContainsFocus) Focus(); // the mouse wheel scrolls the cards
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _paint.Dispose();
            foreach (var f in new[] { _title, _sub, _label, _bold, _small, _smallBold }) f.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>The checklist window: every character as a card, what is about to go to waste on top.</summary>
internal sealed class ChecklistForm : Form
{
    private readonly ChecklistBook _book;
    private readonly CardsView _view;
    private readonly Button _overlay;

    public ChecklistForm(ChecklistBook book, ChecklistActions actions, Func<string?> current, Action toggleOverlay, Action openPets)
    {
        _book = book;
        Text = "Character tracker – " + KitText.AppName;
        Icon = KitApp.AppIcon(32);
        BackColor = Theme.Back;
        ForeColor = Theme.Text;
        Font = Theme.Ui(9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.Manual;
        MinimumSize = new Size(D(380), D(300));
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1600, 900);
        // the size of the old table window does not fit the cards
        var bounds = book.WindowW > 0 && book.WindowVersion >= 2
            ? new Rectangle(book.WindowX, book.WindowY, book.WindowW, book.WindowH)
            : new Rectangle(area.X + area.Width / 8, area.Y + area.Height / 10, Math.Min(D(1010), area.Width * 7 / 8), Math.Min(D(820), area.Height * 8 / 10));
        Bounds = Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(bounds)) ? bounds : new Rectangle(area.Location + new Size(40, 40), bounds.Size);

        var top = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
            Padding = new Padding(D(14), D(8), D(10), D(6)), BackColor = Theme.Panel,
        };
        top.Controls.Add(Btn("+ Character", (_, _) => actions.AddCharacter(this)));
        top.Controls.Add(Btn("+ Line", (_, _) => actions.AddRow(this)));
        _overlay = Btn("", (_, _) => toggleOverlay());
        top.Controls.Add(_overlay);
        top.Controls.Add(Btn("Pets", (_, _) => openPets()));
        top.Controls.Add(new Label
        {
            AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(D(10), D(7), 0, 0), UseMnemonic = false,
            Text = "Click a checkmark or a counter to change it · right-click a name or a line for more",
        });

        _view = new CardsView(book, current) { Dock = DockStyle.Fill };
        _view.TargetClicked += (t, b) => actions.Click(t, b, this);
        Controls.Add(_view);
        Controls.Add(top);
        RefreshCards();
    }

    private int D(int px) => (int)Math.Round(px * DeviceDpi / 96f);

    /// <summary>A preview: shown without taking the focus.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Quiet { get; init; }

    protected override bool ShowWithoutActivation => Quiet;

    public void RefreshCards()
    {
        _overlay.Text = _book.Overlay ? "Hide the overlay" : "Show the overlay in the game";
        _view.RefreshCards();
    }

    public static Button Btn(string text, EventHandler click)
    {
        var b = new Button
        {
            Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Theme.Header, ForeColor = Theme.Text,
            Margin = new Padding(0, 3, 8, 3), Padding = new Padding(6, 1, 6, 1), Cursor = Cursors.Hand, UseMnemonic = false,
        };
        b.FlatAppearance.BorderColor = Theme.Line;
        b.FlatAppearance.MouseOverBackColor = Theme.Hover;
        b.Click += click;
        return b;
    }

    /// <summary>The window and the overlay with made-up characters (or the real ones: nothing is saved) as PNGs.</summary>
    public static int Preview(string png, bool real)
    {
        L.Lang = "en"; // as in the kit (the meter module sets it)
        ChecklistBook book;
        string? current;
        if (real)
        {
            book = ChecklistBook.Load(Path.Combine(KitPaths.Root, "characters.json"));
            book.FilePath = null;
            current = book.Characters.Where(c => c.Game.Count > 0).MaxBy(c => c.Game.Values.Max(v => v.SeenMs))?.Name;
        }
        else
        {
            book = MadeUp();
            current = "Jolan";
        }
        (book.WindowX, book.WindowY, book.WindowW, book.WindowH, book.WindowVersion) = (-4000, 0, 1010, 860, 2);
        var actions = new ChecklistActions(book, () => current, () => { });
        using (var f = new ChecklistForm(book, actions, () => current, () => { }, () => { }) { Quiet = true, ShowInTaskbar = false })
        {
            f.Location = new Point(-4000, 0); // off every screen, without taking the focus
            f.Show();
            Application.DoEvents();
            using var bmp = new Bitmap(f.Width, f.Height);
            f.DrawToBitmap(bmp, new Rectangle(Point.Empty, f.Size));
            bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
            f.Close();
        }
        book.OverlayX = -4000;
        book.OverlayY = 0;
        using (var o = new CharacterOverlay(book, actions, () => current, () => false, () => false, () => { }, () => { }))
        {
            o.RefreshCard();
            using var bmp = new Bitmap(o.Width, o.Height);
            o.DrawToBitmap(bmp, new Rectangle(Point.Empty, o.Size));
            bmp.Save(Path.ChangeExtension(png, null) + "-overlay.png", System.Drawing.Imaging.ImageFormat.Png);
            o.Close();
        }
        PetsForm.Shot(book, current, Path.ChangeExtension(png, null) + "-pets.png");
        if (current is not null) PetShopOverlay.Shot(book, MadeUpShop(book, current), Path.ChangeExtension(png, null) + "-merchant.png");
        return 0;
    }

    /// <summary>A Black Cloud Merchant page with some of the character's pets below the highest level, a new one and a
    /// sold-out one (for the preview).</summary>
    private static KitCounters MadeUpShop(ChecklistBook book, string current)
    {
        var ch = book.Characters.First(c => c.Name == current);
        var forSale = PetData.All.Where(p => p.Value.Item != 0).OrderBy(p => p.Key).ToList();
        var mine = forSale.Where(p => ch.Pets.TryGetValue(p.Key, out var s) && s.Level < 3).Take(5).ToList();
        var other = forSale.Where(p => !ch.Pets.ContainsKey(p.Key)).Take(1).ToList();
        var top = forSale.Where(p => ch.Pets.TryGetValue(p.Key, out var s) && s.Level >= 3).Take(2).ToList();
        var slots = mine.Concat(other).Concat(top)
            .Select((p, i) => new KitShopSlot((uint)(120000 + i), p.Value.Item, 1, i % 4, 100_000, 90_000, i == 1)).ToList();
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return new KitCounters(current, new Dictionary<uint, KitCounter>(), now, 1,
            Shop: [new KitShop(0x68, slots, now + 3_600_000)], ShopMs: now);
    }

    private static ChecklistBook MadeUp()
    {
        var book = ChecklistBook.New(DateTime.UtcNow);
        var cols = book.Columns;
        string Id(string name) => cols.First(c => c.Name == name).Id;
        var now = ChecklistBook.Ms(DateTime.UtcNow);
        var rows = new (string Name, int Cls, long Cp, long[] Game, long SeenAgo, int Trans, string[] Done, string Note)[]
        {
            // game: Odyle energy, its bonus, Nightmare tickets, Ascension trial entries
            ("Aerin", 12, 258_200, [840, 1200, 14, 0], 2 * 86_400_000L, 10, ["Corridors", "FT/Uru", "Den/Vak", "Krao"], "Guard HM"),
            ("Borka", 17, 237_300, [520, 0, 9, 1], 5 * 3_600_000L, 6, ["FT/Uru", "Den/Vak"], ""),
            ("Jolan", 13, 232_900, [535, 2000, 8, 3], 60_000L, 3, ["Corridors"], "weapon + guard HM"),
            ("Faron", 14, 0, [], 0, 0, [], "FT DEN 10x trans"),
        };
        foreach (var r in rows)
        {
            book.Seen(r.Name, r.Cls, r.Cp);
            var ch = book.Characters[^1];
            if (r.Game.Length > 0)
                book.TakeCounters(r.Name, new Dictionary<uint, KitCounter>
                {
                    [GameCounters.OdyleEnergy] = new(GameCounters.OdyleEnergy, r.Game[0], r.Game[1], 0, 0),
                    [GameCounters.Nightmare] = new(GameCounters.Nightmare, r.Game[2], 11, 0, 0),
                    [GameCounters.AscensionTrial] = new(GameCounters.AscensionTrial, r.Game[3], 10, 0, 0),
                    [GameCounters.ShugoFestival] = new(GameCounters.ShugoFestival, 21, 0, 0, 0),
                    [GameCounters.DimensionalInvasion] = new(GameCounters.DimensionalInvasion, 6, 0, 0, 0),
                    [GameCounters.AbyssTime] = new(GameCounters.AbyssTime, 0, 0, 25_077_000 - r.Trans * 1_800_000L, 22_838_000),
                    [GameCounters.AbyssTimeExtra] = new(GameCounters.AbyssTimeExtra, 0, 0, 10_800_000, 0),
                }, now - r.SeenAgo);
            if (r.Game.Length > 0)
                book.TakeDaily(r.Name, new KitDaily(KinahToday: r.Trans * 95_000, KinahMs: now - r.SeenAgo,
                    AbyssGained: 590_157 + r.Trans * 40_000, AbyssLimit: 5_500_000, AbyssMs: now - r.SeenAgo,
                    DutyDone: Math.Min(5, r.Trans / 2), DutyMs: now - r.SeenAgo,
                    Supply: [new KitSupply(5402214, 1, 0, now + 3_600_000, 10, r.Trans / 3), new KitSupply(5402221, 2, 0, now + 86_400_000, 10, r.Trans)],
                    SupplyMs: now - r.SeenAgo));
            ch.Set(Id("Transcendence runs"), r.Trans > 0 ? r.Trans.ToString() : "");
            foreach (var d in r.Done) ch.Set(Id(d), "1");
            ch.Set(Id("Notes"), r.Note);
        }
        // a pet collection for the one you play: levels 1 to 3, souls on the way up
        var pets = Enumerable.Range(0, 60).Select(i => new KitPet((uint)(1002 + i), 1 + i % 7 % 3,
            i % 7 % 3 == 2 ? 0 : (3 + i * 7) % PetFrames.SoulsToLevelUp(1 + i % 7 % 3))).ToList();
        book.TakePets("Jolan", new KitPets(1004, pets), now - 60_000L);
        return book;
    }

    public void SaveBounds()
    {
        var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        (_book.WindowX, _book.WindowY, _book.WindowW, _book.WindowH, _book.WindowVersion) = (b.X, b.Y, b.Width, b.Height, 2);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        SaveBounds();
        _book.Save();
        base.OnFormClosing(e);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DarkTitle(Handle);
    }

    public static void DarkTitle(IntPtr handle)
    {
        var on = 1;
        _ = DwmSetWindowAttribute(handle, 20, ref on, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}

/// <summary>
/// The card of the character you play, on top of the game like the Shugo app's overlay: borderless, never takes the
/// focus, shows only while Aion 2 (or the kit) is in front. Drag it anywhere; right-click for its menu.
/// </summary>
internal sealed class CharacterOverlay : Form
{
    private readonly ChecklistBook _book;
    private readonly ChecklistActions _actions;
    private readonly Func<string?> _current;
    private readonly Func<bool> _live;
    private readonly Func<bool> _inInstance;
    private readonly Action _open;
    private readonly Action _hide;
    private readonly CardPainter _paint;
    private readonly List<CardTarget> _targets = new();
    private readonly System.Windows.Forms.Timer _timer;
    private readonly ContextMenuStrip _menu = Theme.Menu();
    private CharacterSummary? _card;
    private Point _mouse = new(-1, -1);
    private int _hot = -1;
    private Point? _press;
    private Point _grab;
    private bool _dragging;

    public CharacterOverlay(ChecklistBook book, ChecklistActions actions, Func<string?> current, Func<bool> live,
        Func<bool> inInstance, Action open, Action hide)
    {
        _book = book;
        _actions = actions;
        _current = current;
        _live = live;
        _inInstance = inInstance;
        _open = open;
        _hide = hide;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = CardPainter.Back;
        Opacity = 0.94;
        DoubleBuffered = true;
        Text = "Errors Daeva Kit – character";
        _paint = new CardPainter(DeviceDpi / 96f);
        RefreshCard();
        Location = Place();
        _timer = new System.Windows.Forms.Timer { Interval = 400 };
        _timer.Tick += (_, _) => UpdateVisibility();
        _timer.Start();
        UpdateVisibility();
    }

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

    /// <summary>The character logged in, else the one seen last.</summary>
    private ChecklistCharacter? Character()
    {
        var name = _current();
        return _book.Characters.FirstOrDefault(c => c.Name == name)
               ?? _book.Characters.Where(c => c.Game.Count > 0).MaxBy(c => c.Game.Values.Max(v => v.SeenMs))
               ?? _book.Characters.FirstOrDefault();
    }

    public void RefreshCard()
    {
        var ch = Character();
        _card = ch is null ? null : CharacterSummary.Build(_book, ch, DateTime.UtcNow);
        if (_card is not null)
        {
            var size = new Size(_paint.CardWidth, _paint.Measure(_card, _paint.CardWidth));
            if (Size != size)
            {
                Size = size;
                using var path = Theme.Rounded(new RectangleF(0, 0, size.Width, size.Height), _paint.D(10));
                Region = new Region(path);
            }
        }
        Invalidate();
    }

    private void UpdateVisibility()
    {
        // in the game: only while it is in front, not while one of its menus is open, and if wished not in instances
        var overGame = !_live() || GameFront.GameOrKitInFront() && !KitOverlays.Hidden &&
            !(_book.OverlayOutsideInstances && _inInstance());
        var show = _book.Overlay && _card is not null && (overGame || _menu.Visible || _dragging);
        if (show && !Visible) Show();
        else if (!show && Visible) Hide();
    }

    /// <summary>The left edge of the main screen, a quarter down.</summary>
    public Point Home()
    {
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        return new Point(area.X + _paint.D(8), area.Y + area.Height / 4);
    }

    private Point Place()
    {
        var home = Home();
        var p = _book.OverlayX is { } x && _book.OverlayY is { } y ? new Point(x, y) : home;
        if (p.X <= -4000) return p; // a preview
        // back on a screen if that one is gone
        return Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(new Rectangle(p, Size))) ? p : home;
    }

    public void ResetPosition()
    {
        _book.OverlayX = _book.OverlayY = null;
        Location = Place();
        _book.Save();
    }

    public void SavePosition()
    {
        if (_book.OverlayX == Left && _book.OverlayY == Top) return;
        _book.OverlayX = Left;
        _book.OverlayY = Top;
        _book.Save();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Setup(g);
        _targets.Clear();
        if (_card is null) return;
        _paint.Paint(g, _card, Point.Empty, Width, _card.Character.Name == _current(), _targets, _mouse);
    }

    private int HitIndex(Point p)
    {
        for (var i = 0; i < _targets.Count; i++)
            if (_targets[i].Bounds.Contains(p))
                return i;
        return -1;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        _press = e.Location;
        _grab = e.Location;
        _dragging = false;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_press is { } start && e.Button == MouseButtons.Left)
        {
            if (!_dragging && (Math.Abs(e.X - start.X) > _paint.D(4) || Math.Abs(e.Y - start.Y) > _paint.D(4))) _dragging = true;
            if (_dragging) Location = new Point(Cursor.Position.X - _grab.X, Cursor.Position.Y - _grab.Y);
            return;
        }
        _mouse = e.Location;
        var hit = HitIndex(e.Location);
        var hot = hit >= 0 && _targets[hit].Clickable ? hit : -1;
        Cursor = hot >= 0 ? Cursors.Hand : Cursors.Default;
        if (hot == _hot) return;
        _hot = hot;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _mouse = new Point(-1, -1);
        _hot = -1;
        Invalidate();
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
        var hit = HitIndex(e.Location);
        if (e.Button == MouseButtons.Right && (hit < 0 || _targets[hit].Part == CardPart.Header))
        {
            _menu.Items.Clear();
            _menu.Items.Add(new ToolStripMenuItem("Open the checklist", null, (_, _) => _open()));
            if (hit >= 0) _menu.Items.Add(new ToolStripMenuItem($"{_targets[hit].Character.Name} …", null,
                (_, _) => _actions.CharacterMenu(_targets[hit].Character, this)));
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(new ToolStripMenuItem("Put it back at the left edge", null, (_, _) => ResetPosition()));
            _menu.Items.Add(new ToolStripMenuItem("Hide the overlay", null, (_, _) => _hide()));
            _menu.Show(Cursor.Position);
            return;
        }
        if (hit >= 0) _actions.Click(_targets[hit], e.Button, this);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _menu.Dispose();
            _paint.Dispose();
        }
        base.Dispose(disposing);
    }
}
