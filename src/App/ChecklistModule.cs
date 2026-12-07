using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using DaevaKit.Kit;
using DpsMeter.App;
using DpsMeter.Meter;
using SharpPcap;

namespace DaevaKit;

/// <summary>
/// Character checklist: one row per character with checkmarks, counters, numbers and notes, like a spreadsheet. Checkmarks
/// and counters clear themselves at the daily or weekly reset. The character that logs in is added by itself, with its
/// class and combat power.
/// </summary>
internal sealed class ChecklistModule : IKitModule
{
    private IKitHost? _host;
    private ChecklistBook? _book;
    private ChecklistForm? _form;
    private System.Windows.Forms.Timer? _timer;
    private int _countersVersion;

    public string Id => "chars";

    public string Name => "Character checklist";

    public string Description =>
        "Your characters with checkmarks, counters, numbers and notes, like a spreadsheet. Checkmarks and counters clear " +
        "themselves at the daily and the weekly reset. The character you log in with is added by itself, with its class and CP, " +
        "and the game fills in Odyle energy, tickets and entries.";

    public Image Icon { get; } = DrawIcon();

    public bool Running => _book is not null;

    public bool Busy => false;

    public string Status => _book is { } b
        ? $"{b.Characters.Count} character{(b.Characters.Count == 1 ? "" : "s")} · weekly reset in {Until(ChecklistBook.NextWeekly(DateTime.UtcNow))}"
        : "off";

    public IReadOnlyList<KitAction> Actions => _book is null ? [] : [new("Open the checklist", Open)];

    public void Start(IKitHost host)
    {
        if (_book is not null) return;
        _host = host;
        _book = ChecklistBook.Load(Path.Combine(KitPaths.Root, "characters.json"));
        if (_book.ApplyResets(DateTime.UtcNow)) _book.Save();
        _timer = new System.Windows.Forms.Timer { Interval = 2000 };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    public void Stop()
    {
        _timer?.Stop();
        _timer?.Dispose();
        _timer = null;
        if (_form is { } f)
        {
            _form = null;
            f.SaveBounds();
            f.Close();
            f.Dispose();
        }
        _book?.Save();
        _book = null;
    }

    public void OnPacket(RawCapture raw, string iface, string? desc)
    {
        // the kit tells who is logged in (IKitHost.Character)
    }

    public void FillMenu(ToolStripItemCollection items)
    {
        items.Clear();
        if (_book is null) return;
        items.Add(new ToolStripMenuItem("Open the checklist", null, (_, _) => Open()));
        items.Add(new ToolStripMenuItem("Open the data folder", null, (_, _) => KitText.Open(KitPaths.Root)));
    }

    private void Open()
    {
        if (_book is null) return;
        if (_form is null || _form.IsDisposed)
        {
            _form = new ChecklistForm(_book, () => _host?.Character?.Name);
            _form.FormClosed += (_, _) => _form = null;
        }
        _form.Show();
        if (_form.WindowState == FormWindowState.Minimized) _form.WindowState = FormWindowState.Normal;
        _form.Activate();
    }

    /// <summary>Every 2 s: the resets, the logged-in character and the game's counters.</summary>
    private void Tick()
    {
        if (_book is null) return;
        var changed = _book.ApplyResets(DateTime.UtcNow);
        if (_host?.Character is { } c && _book.Seen(c.Name, c.Class, c.Power)) changed = true;
        if (_host?.Counters is { } k && k.Version != _countersVersion)
        {
            _countersVersion = k.Version;
            if (_book.TakeCounters(k.Character, k.Values, k.SeenMs)) changed = true;
        }
        if (changed)
        {
            _book.Save();
            _form?.Rebuild();
        }
        _form?.Tick();
    }

    public static string Until(DateTime utc)
    {
        var left = utc - DateTime.UtcNow;
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        return left.TotalHours >= 24 ? $"{(int)left.TotalDays} d {left.Hours} h"
            : left.TotalMinutes >= 60 ? $"{(int)left.TotalHours} h {left.Minutes} min"
            : $"{Math.Max(1, (int)Math.Ceiling(left.TotalMinutes))} min";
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

/// <summary>The checklist window: a table with the characters as rows. Click a checkmark or a counter to change it
/// (right-click: one less), type into numbers and notes. Right-click a column title or a character for more.</summary>
internal sealed class ChecklistForm : Form
{
    private readonly ChecklistBook _book;
    private readonly Func<string?> _current;
    private readonly DataGridView _grid;
    private readonly Label _resets;
    private readonly Font _bold;
    private const string NameCol = "_name", ClassCol = "_class", PowerCol = "_cp";

    public ChecklistForm(ChecklistBook book, Func<string?> current)
    {
        _book = book;
        _current = current;
        Text = "Character checklist – " + KitText.AppName;
        Icon = KitApp.AppIcon(32);
        BackColor = Theme.Back;
        ForeColor = Theme.Text;
        Font = Theme.Ui(9.5f);
        _bold = Theme.Ui(9.5f, FontStyle.Bold);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.Manual;
        MinimumSize = new Size(D(520), D(260));
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1600, 900);
        var bounds = book.WindowW > 0
            ? new Rectangle(book.WindowX, book.WindowY, book.WindowW, book.WindowH)
            : new Rectangle(area.X + area.Width / 8, area.Y + area.Height / 6, Math.Min(D(1280), area.Width * 3 / 4), D(420));
        Bounds = Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(bounds)) ? bounds : new Rectangle(area.Location + new Size(40, 40), bounds.Size);

        var top = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
            Padding = new Padding(D(10), D(8), D(10), D(6)), BackColor = Theme.Panel,
        };
        top.Controls.Add(Btn("+ Character", (_, _) => AddCharacter()));
        top.Controls.Add(Btn("+ Column", (_, _) => AddColumn()));
        _resets = new Label { AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(D(10), D(7), 0, 0), UseMnemonic = false };
        top.Controls.Add(_resets);

        _grid = new DataGridView
        {
            Dock = DockStyle.Fill, BackgroundColor = Theme.Back, GridColor = Theme.Line, BorderStyle = BorderStyle.None,
            EnableHeadersVisualStyles = false, RowHeadersVisible = false, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false, AllowUserToOrderColumns = false, SelectionMode = DataGridViewSelectionMode.CellSelect,
            MultiSelect = false, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
            ColumnHeadersHeight = D(40), EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2,
            CellBorderStyle = DataGridViewCellBorderStyle.Single, ShowCellToolTips = true,
        };
        _grid.RowTemplate.Height = D(28);
        _grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.Header, ForeColor = Theme.Dim, SelectionBackColor = Theme.Header, SelectionForeColor = Theme.Dim,
            Font = Theme.Ui(8.5f, FontStyle.Bold), Alignment = DataGridViewContentAlignment.MiddleCenter,
            WrapMode = DataGridViewTriState.True,
        };
        _grid.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.Panel, ForeColor = Theme.Text, SelectionBackColor = Theme.Hover, SelectionForeColor = Theme.Text,
            Alignment = DataGridViewContentAlignment.MiddleCenter,
        };
        _grid.CellPainting += PaintCell;
        _grid.CellMouseClick += CellClick;
        _grid.CellEndEdit += EndEdit;
        _grid.CellBeginEdit += (_, e) =>
        {
            if (ColumnOf(e.ColumnIndex) is { IsCheck: true } or { IsCount: true } or { Kind: ColumnKind.Game } || Header(e.ColumnIndex) is ClassCol or PowerCol)
                e.Cancel = true;
        };
        _grid.EditingControlShowing += (_, e) =>
        {
            e.Control.BackColor = Theme.Back;
            e.Control.ForeColor = Theme.Text;
        };
        _grid.ColumnHeaderMouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Right) ColumnMenu(e.ColumnIndex);
        };
        _grid.ColumnWidthChanged += (_, _) => _grid.Invalidate();
        _grid.DataError += (_, e) => e.ThrowException = false;

        Controls.Add(_grid);
        Controls.Add(top);
        Rebuild();
        Tick();
    }

    private int D(int px) => (int)Math.Round(px * DeviceDpi / 96f);

    private static Button Btn(string text, EventHandler click)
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

    // ----- table -----------------------------------------------------------------------------------------------------

    private string Header(int index) => index >= 0 && index < _grid.Columns.Count ? _grid.Columns[index].Name : "";

    private ChecklistColumn? ColumnOf(int index) => index >= 0 && index < _grid.Columns.Count ? _grid.Columns[index].Tag as ChecklistColumn : null;

    private ChecklistCharacter? CharacterOf(int row) => row >= 0 && row < _grid.Rows.Count ? _grid.Rows[row].Tag as ChecklistCharacter : null;

    /// <summary>Builds columns and rows again (after a change of the columns, a new character or a reset).</summary>
    public void Rebuild()
    {
        if (_grid.IsCurrentCellInEditMode) return; // later, not while typing
        var first = _grid.FirstDisplayedScrollingColumnIndex;
        _grid.Columns.Clear();
        _grid.Rows.Clear();
        Fixed(NameCol, "Character", 150, frozen: true);
        Fixed(ClassCol, "Class", 92);
        Fixed(PowerCol, "CP", 70);
        foreach (var c in _book.Columns)
        {
            var col = new DataGridViewTextBoxColumn
            {
                Name = c.Id, HeaderText = c.Name, Tag = c, SortMode = DataGridViewColumnSortMode.NotSortable,
                Width = D(c.Kind switch { ColumnKind.Text => 220, ColumnKind.Number or ColumnKind.Game => 84, _ when c.IsCount => 84, _ => 70 }),
                ToolTipText = (c.Kind == ColumnKind.Game ? $"From the game: {GameCounters.NameOf(c.Counter)}" : ChecklistColumn.KindName(c.Kind)) +
                              (c.IsCount ? $", up to {c.Max}" : "") + ". Right-click for more.",
            };
            if (c.Kind == ColumnKind.Text) col.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
            _grid.Columns.Add(col);
        }
        foreach (var ch in _book.Characters)
        {
            var i = _grid.Rows.Add();
            var row = _grid.Rows[i];
            row.Tag = ch;
            row.Cells[NameCol].Value = ch.Name;
            row.Cells[ClassCol].Value = ch.Class > 0 ? ClassInfo.Name(ch.Class) : "";
            row.Cells[PowerCol].Value = ch.Power > 0 ? Fmt.Power(ch.Power) : "";
            foreach (var c in _book.Columns)
            {
                row.Cells[c.Id].Value = ch.Get(c.Id);
                if (c.Kind == ColumnKind.Game) row.Cells[c.Id].ToolTipText = GameTip(ch, c);
            }
        }
        if (first > 0 && first < _grid.Columns.Count) _grid.FirstDisplayedScrollingColumnIndex = first;
    }

    private void Fixed(string name, string title, int width, bool frozen = false)
    {
        var col = new DataGridViewTextBoxColumn
        {
            Name = name, HeaderText = title, Width = D(width), Frozen = frozen, SortMode = DataGridViewColumnSortMode.NotSortable,
            ReadOnly = name != NameCol,
            ToolTipText = name == NameCol ? "Right-click a character to move or delete it." : "From the game, when you log in with the character.",
        };
        if (name == NameCol) col.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
        _grid.Columns.Add(col);
    }

    /// <summary>Once in 2 s: the time to the resets, the logged-in character.</summary>
    public void Tick()
    {
        var now = DateTime.UtcNow;
        var weekly = ChecklistBook.NextWeekly(now).ToLocalTime();
        _resets.Text = $"Daily reset in {ChecklistModule.Until(ChecklistBook.NextDaily(now))}   ·   " +
                       $"weekly reset in {ChecklistModule.Until(ChecklistBook.NextWeekly(now))} " +
                       $"({weekly.ToString("ddd HH:mm", System.Globalization.CultureInfo.InvariantCulture)})";
        _grid.Invalidate(); // the current character, estimated game values
    }

    private void PaintCell(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.Graphics is not { } g) return;
        var ch = CharacterOf(e.RowIndex);
        var col = ColumnOf(e.ColumnIndex);
        var name = Header(e.ColumnIndex);
        if (ch is null) return;
        if (name == NameCol)
        {
            e.PaintBackground(e.ClipBounds, true);
            var r = e.CellBounds;
            var current = _current() == ch.Name;
            using (var edge = new SolidBrush(ch.Class > 0 ? ClassInfo.Color(ch.Class) : Theme.Faint))
                g.FillRectangle(edge, r.X, r.Y, Math.Max(3, D(4)), r.Height - 1);
            if (current)
                using (var mark = new SolidBrush(Theme.Accent)) g.FillRectangle(mark, r.Right - D(4), r.Y, D(3), r.Height - 1);
            var text = Rectangle.FromLTRB(r.X + D(10), r.Y, r.Right - D(8), r.Bottom);
            TextRenderer.DrawText(g, ch.Name, current ? _bold : _grid.Font, text, current ? Theme.Accent : Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            e.Handled = true;
            return;
        }
        if (name == ClassCol && ch.Class > 0)
        {
            e.PaintBackground(e.ClipBounds, true);
            TextRenderer.DrawText(g, ClassInfo.Name(ch.Class), _grid.Font, e.CellBounds, ClassInfo.Color(ch.Class),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            e.Handled = true;
            return;
        }
        if (col is { Kind: ColumnKind.Game })
        {
            PaintGame(e, g, ch, col);
            return;
        }
        if (col is null || !(col.IsCheck || col.IsCount)) return;
        e.PaintBackground(e.ClipBounds, (e.State & DataGridViewElementStates.Selected) != 0);
        var cell = e.CellBounds;
        var smooth = g.SmoothingMode;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        if (col.IsCheck)
        {
            var on = ch.Get(col.Id) == "1";
            var s = D(18);
            var box = new Rectangle(cell.X + (cell.Width - s) / 2, cell.Y + (cell.Height - s) / 2, s, s);
            using (var path = Theme.Rounded(box, D(4)))
            {
                using (var fill = new SolidBrush(on ? Theme.Mix(Theme.Panel, Theme.Live, 0.75) : Theme.Back)) g.FillPath(fill, path);
                using (var pen = new Pen(on ? Theme.Live : Theme.Line, Math.Max(1f, D(1)))) g.DrawPath(pen, path);
            }
            if (on)
                using (var tick = new Pen(Color.White, Math.Max(2f, D(2))))
                    g.DrawLines(tick, [new PointF(box.X + s * 0.25f, box.Y + s * 0.52f), new PointF(box.X + s * 0.43f, box.Y + s * 0.7f),
                        new PointF(box.X + s * 0.76f, box.Y + s * 0.3f)]);
        }
        else
        {
            var n = ch.Count(col.Id);
            var full = col.Max > 0 && n >= col.Max;
            var text = col.Max > 0 ? $"{n} / {col.Max}" : n.ToString();
            var pill = Rectangle.Inflate(cell, -D(8), -D(5));
            if (n > 0 && col.Max > 0)
            {
                // the part done fills the pill
                using var path = Theme.Rounded(pill, D(4));
                using (var back = new SolidBrush(Theme.Back)) g.FillPath(back, path);
                var done = new Rectangle(pill.X, pill.Y, (int)(pill.Width * Math.Min(1.0, n / (double)col.Max)), pill.Height);
                var clip = g.Clip;
                g.SetClip(path, System.Drawing.Drawing2D.CombineMode.Intersect);
                using (var fill = new SolidBrush(Theme.Mix(Theme.Panel, full ? Theme.Live : Theme.Accent, full ? 0.7 : 0.45))) g.FillRectangle(fill, done);
                g.Clip = clip;
            }
            TextRenderer.DrawText(g, text, full ? _bold : _grid.Font, cell, full ? Color.White : n > 0 ? Theme.Text : Theme.Faint,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
        g.SmoothingMode = smooth;
        e.Handled = true;
    }

    /// <summary>A game counter: the value (≈ estimated since it was seen), a bar up to the most there can be, red when
    /// full (energy and tickets that do not grow any more, entries not used yet).</summary>
    private void PaintGame(DataGridViewCellPaintingEventArgs e, Graphics g, ChecklistCharacter ch, ChecklistColumn col)
    {
        e.PaintBackground(e.ClipBounds, (e.State & DataGridViewElementStates.Selected) != 0);
        e.Handled = true;
        var cell = e.CellBounds;
        const TextFormatFlags center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
        if (_book.Counter(ch, col.Counter) is not { } c)
        {
            TextRenderer.DrawText(g, "–", _grid.Font, cell, Theme.Faint, center);
            return;
        }
        var now = ChecklistBook.Ms(DateTime.UtcNow);
        var count = GameCounters.Estimate(col.Counter, c.Count, c.SeenMs, now);
        var max = col.Max > 0 ? col.Max : GameCounters.MaxOf(col.Counter);
        var full = max > 0 && count >= max;
        var old = count == c.Count && c.SeenMs < ChecklistBook.Ms(ChecklistBook.LastDaily(DateTime.UtcNow));
        if (max > 0 && count > 0)
        {
            var smooth = g.SmoothingMode;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var pill = Rectangle.Inflate(cell, -D(8), -D(5));
            using var path = Theme.Rounded(pill, D(4));
            using (var back = new SolidBrush(Theme.Back)) g.FillPath(back, path);
            var part = new Rectangle(pill.X, pill.Y, (int)(pill.Width * Math.Min(1.0, count / (double)max)), pill.Height);
            var clip = g.Clip;
            g.SetClip(path, System.Drawing.Drawing2D.CombineMode.Intersect);
            using (var fill = new SolidBrush(Theme.Mix(Theme.Panel, full ? KitStyle.Red : Theme.Accent, full ? 0.6 : 0.35))) g.FillRectangle(fill, part);
            g.Clip = clip;
            g.SmoothingMode = smooth;
        }
        var text = (count != c.Count ? "≈" : "") + GameCounters.Text(count, c);
        TextRenderer.DrawText(g, text, full ? _bold : _grid.Font, cell, full ? Color.White : old ? Theme.Dim : Theme.Text, center);
    }

    private string GameTip(ChecklistCharacter ch, ChecklistColumn col)
    {
        var name = GameCounters.NameOf(col.Counter);
        if (_book.Counter(ch, col.Counter) is not { } c) return $"{name}: not seen yet. The game sends it when you log in with {ch.Name} or enter an instance.";
        var max = col.Max > 0 ? col.Max : GameCounters.MaxOf(col.Counter);
        var seen = DateTimeOffset.FromUnixTimeMilliseconds(c.SeenMs).LocalDateTime;
        var shared = GameCounters.IsShared(col.Counter) ? " (shared by all characters)" : "";
        return $"{name}{shared}: {GameCounters.Text(c.Count, c)}{(max > 0 ? $" of {max}" : "")}, as of {seen:dd.MM. HH:mm}." +
               (col.Counter is GameCounters.OdyleEnergy or GameCounters.Nightmare ? " ≈: grown since then (estimated)." : "");
    }

    private void CellClick(object? sender, DataGridViewCellMouseEventArgs e)
    {
        if (e.RowIndex < 0) return;
        var ch = CharacterOf(e.RowIndex);
        if (ch is null) return;
        if (Header(e.ColumnIndex) == NameCol && e.Button == MouseButtons.Right)
        {
            CharacterMenu(e.RowIndex);
            return;
        }
        if (ColumnOf(e.ColumnIndex) is not { } col) return;
        if (col.IsCheck && e.Button is MouseButtons.Left or MouseButtons.Right)
            ch.Set(col.Id, ch.Get(col.Id) == "1" ? "" : "1");
        else if (col.IsCount && e.Button == MouseButtons.Left)
            ch.Set(col.Id, Math.Min(col.Max > 0 ? col.Max : 999, ch.Count(col.Id) + 1) is var up and > 0 ? up.ToString() : "");
        else if (col.IsCount && e.Button == MouseButtons.Right)
            ch.Set(col.Id, Math.Max(0, ch.Count(col.Id) - 1) is var down and > 0 ? down.ToString() : "");
        else return;
        _grid.Rows[e.RowIndex].Cells[e.ColumnIndex].Value = ch.Get(col.Id);
        _grid.InvalidateCell(e.ColumnIndex, e.RowIndex);
        _book.Save();
    }

    private void EndEdit(object? sender, DataGridViewCellEventArgs e)
    {
        var ch = CharacterOf(e.RowIndex);
        if (ch is null) return;
        var text = (_grid.Rows[e.RowIndex].Cells[e.ColumnIndex].Value as string ?? "").Trim();
        if (Header(e.ColumnIndex) == NameCol)
        {
            if (text.Length > 0 && _book.Characters.All(c => c == ch || c.Name != text)) ch.Name = text;
            _grid.Rows[e.RowIndex].Cells[e.ColumnIndex].Value = ch.Name;
        }
        else if (ColumnOf(e.ColumnIndex) is { } col)
        {
            if (col.Kind == ColumnKind.Number)
            {
                // digits only (spaces, dots and commas as thousands separators are dropped)
                var digits = new string(text.Where(c => char.IsDigit(c) || c == '-').ToArray());
                text = long.TryParse(digits, out var n) ? n.ToString() : "";
            }
            ch.Set(col.Id, text);
            _grid.Rows[e.RowIndex].Cells[e.ColumnIndex].Value = text;
        }
        _book.Save();
    }

    // ----- menus -----------------------------------------------------------------------------------------------------

    private void CharacterMenu(int row)
    {
        if (CharacterOf(row) is not { } ch) return;
        var menu = Theme.Menu();
        var index = _book.Characters.IndexOf(ch);
        menu.Items.Add(new ToolStripMenuItem("Move up", null, (_, _) => Swap(_book.Characters, index, -1)) { Enabled = index > 0 });
        menu.Items.Add(new ToolStripMenuItem("Move down", null, (_, _) => Swap(_book.Characters, index, 1))
            { Enabled = index < _book.Characters.Count - 1 });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem($"Delete \"{ch.Name}\" …", null, (_, _) =>
        {
            if (MessageBox.Show(this, $"Delete {ch.Name} and everything ticked for this character?", "Character checklist",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            _book.Characters.Remove(ch);
            Changed();
        }));
        menu.Show(Cursor.Position);
    }

    private void ColumnMenu(int index)
    {
        if (ColumnOf(index) is not { } col) return;
        var menu = Theme.Menu();
        var at = _book.Columns.IndexOf(col);
        menu.Items.Add(new ToolStripMenuItem("Rename …", null, (_, _) =>
        {
            if (Ask("Name of the column", col.Name) is { Length: > 0 } name)
            {
                col.Name = name;
                Changed();
            }
        }));
        var kind = new ToolStripMenuItem("Kind");
        foreach (var k in Enum.GetValues<ColumnKind>().Where(k => k != ColumnKind.Game))
            kind.DropDownItems.Add(new ToolStripMenuItem(ChecklistColumn.KindName(k), null, (_, _) => SetKind(col, k)) { Checked = col.Kind == k });
        Styled(kind, menu);
        menu.Items.Add(kind);
        menu.Items.Add(GameMenu(col, menu));
        if (col.IsCount || col.Kind == ColumnKind.Game)
        {
            var shown = col.Kind == ColumnKind.Game && col.Max == 0 ? GameCounters.MaxOf(col.Counter) : col.Max;
            menu.Items.Add(new ToolStripMenuItem($"Limit ({shown}) …", null, (_, _) =>
            {
                if (int.TryParse(Ask(col.Kind == ColumnKind.Game ? "The most there can be (0: as known)" : "Count up to", shown.ToString()), out var max) &&
                    max is >= 0 and <= 99_999 && (max > 0 || col.Kind == ColumnKind.Game))
                {
                    col.Max = max;
                    Changed();
                }
            }));
        }
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Move left", null, (_, _) => Swap(_book.Columns, at, -1)) { Enabled = at > 0 });
        menu.Items.Add(new ToolStripMenuItem("Move right", null, (_, _) => Swap(_book.Columns, at, 1)) { Enabled = at < _book.Columns.Count - 1 });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem($"Delete \"{col.Name}\" …", null, (_, _) =>
        {
            if (MessageBox.Show(this, $"Delete the column {col.Name} with its values for all characters?", "Character checklist",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            _book.Columns.Remove(col);
            foreach (var ch in _book.Characters) ch.Values.Remove(col.Id);
            Changed();
        }));
        menu.Show(Cursor.Position);
    }

    private static void Styled(ToolStripMenuItem item, ContextMenuStrip menu)
    {
        if (item.DropDown is not ToolStripDropDownMenu dd) return;
        dd.ShowImageMargin = false;
        dd.ShowCheckMargin = true;
        dd.Renderer = menu.Renderer;
    }

    /// <summary>"From the game ▸": the counters the kit has seen for the character logged in (or the last one seen), the
    /// known ones by name, then those that changed lately (the one you just used is at the top), then all others.</summary>
    private ToolStripMenuItem GameMenu(ChecklistColumn col, ContextMenuStrip menu)
    {
        var item = new ToolStripMenuItem("From the game");
        var current = _current();
        var ch = _book.Characters.FirstOrDefault(c => c.Name == current) ??
                 _book.Characters.Where(c => c.Game.Count > 0).MaxBy(c => c.Game.Values.Max(v => v.SeenMs));
        var now = ChecklistBook.Ms(DateTime.UtcNow);
        ToolStripMenuItem Entry(uint id)
        {
            var c = ch is null ? null : _book.Counter(ch, id);
            var value = c is null ? "not seen yet" : GameCounters.Text(c.Count, c);
            var changed = c is { ChangedMs: > 0 } ? $"   ({c.Before} → {c.Count}, {ChecklistModule.Ago(now - c.ChangedMs)} ago)" : "";
            return new ToolStripMenuItem($"{GameCounters.NameOf(id)}:  {value}{changed}", null, (_, _) =>
            {
                col.Kind = ColumnKind.Game;
                col.Counter = id;
                Changed();
            }) { Checked = col.Kind == ColumnKind.Game && col.Counter == id };
        }
        foreach (var id in GameCounters.Known.Keys) item.DropDownItems.Add(Entry(id));
        var seen = ch is null ? [] : ch.Game.Keys.Concat(_book.Shared.Keys).Where(id => !GameCounters.Known.ContainsKey(id)).Distinct()
            .Select(id => (Id: id, C: _book.Counter(ch, id)!)).ToList();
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
        foreach (var ch in _book.Characters)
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
        Changed();
    }

    private void AddCharacter()
    {
        if (Ask("Name of the character", "") is not { Length: > 0 } name) return;
        if (_book.Characters.Any(c => c.Name == name)) return;
        _book.Characters.Add(new ChecklistCharacter { Name = name });
        Changed();
    }

    private void AddColumn()
    {
        if (Ask("Name of the new column (a weekly checkmark; right-click its title to change the kind)", "") is not { Length: > 0 } name) return;
        _book.Columns.Add(new ChecklistColumn { Name = name, Kind = ColumnKind.WeeklyCheck });
        Changed();
    }

    private void Swap<T>(List<T> list, int index, int by)
    {
        var to = index + by;
        if (index < 0 || to < 0 || to >= list.Count) return;
        (list[index], list[to]) = (list[to], list[index]);
        Changed();
    }

    private void Changed()
    {
        _book.Save();
        Rebuild();
    }

    /// <summary>A small dark input box; null when cancelled.</summary>
    private string? Ask(string question, string value)
    {
        using var f = new Form
        {
            Text = "Character checklist", FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
            StartPosition = FormStartPosition.CenterParent, BackColor = Theme.Back, ForeColor = Theme.Text, Font = Font,
            AutoScaleMode = AutoScaleMode.Dpi, ClientSize = new Size(D(380), D(118)), ShowInTaskbar = false,
        };
        var label = new Label { Text = question, AutoSize = false, Location = new Point(D(12), D(10)), Size = new Size(D(356), D(36)), UseMnemonic = false };
        var box = new TextBox { Text = value, Location = new Point(D(12), D(48)), Width = D(356), BackColor = Theme.Panel, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
        var ok = Btn("OK", (_, _) => f.DialogResult = DialogResult.OK);
        var cancel = Btn("Cancel", (_, _) => f.DialogResult = DialogResult.Cancel);
        ok.Location = new Point(D(200), D(80));
        cancel.Location = new Point(D(280), D(80));
        f.Controls.AddRange([label, box, ok, cancel]);
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        f.HandleCreated += (_, _) => DarkTitle(f.Handle);
        return f.ShowDialog(this) == DialogResult.OK ? box.Text.Trim() : null;
    }

    /// <summary>The window with made-up characters as a PNG (development; nothing is saved).</summary>
    public static int Preview(string png)
    {
        L.Lang = "en"; // as in the kit (the meter module sets it)
        var book = ChecklistBook.New(DateTime.UtcNow);
        var cols = book.Columns;
        string Id(string name) => cols.First(c => c.Name == name).Id;
        var now = ChecklistBook.Ms(DateTime.UtcNow);
        var rows = new (string Name, int Cls, long Cp, long[] Game, long SeenAgo, int Trans, string[] Done, string Note)[]
        {
            // game: Odyle energy, its bonus, Nightmare tickets, Ascension trial entries
            ("Aerin", 12, 258_200, [840, 1200, 14, 0], 2 * 86_400_000L, 10, ["Corridors", "FT/Uru", "Den/Vak", "Krao"], "Guard HM"),
            ("Borka", 17, 237_300, [520, 0, 9, 1], 5 * 3_600_000L, 6, ["FT/Uru", "Den/Vak"], ""),
            ("Jolan", 13, 232_900, [15, 2000, 2, 3], 60_000L, 3, ["Corridors"], "weapon + guard HM"),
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
                    [GameCounters.Nightmare] = new(GameCounters.Nightmare, r.Game[2], 0, 0, 0),
                    [GameCounters.AscensionTrial] = new(GameCounters.AscensionTrial, r.Game[3], 0, 0, 0),
                    [GameCounters.ShugoFestival] = new(GameCounters.ShugoFestival, 21, 0, 0, 0),
                    [GameCounters.DimensionalInvasion] = new(GameCounters.DimensionalInvasion, 6, 0, 0, 0),
                }, now - r.SeenAgo);
            ch.Set(Id("Transcendence runs"), r.Trans > 0 ? r.Trans.ToString() : "");
            foreach (var d in r.Done) ch.Set(Id(d), "1");
            ch.Set(Id("Notes"), r.Note);
        }
        book.WindowW = 1280;
        book.WindowH = 300;
        book.WindowX = -4000;
        book.WindowY = 0;
        using var f = new ChecklistForm(book, () => "Jolan");
        f.Show();
        Application.DoEvents();
        using var bmp = new Bitmap(f.Width, f.Height);
        f.DrawToBitmap(bmp, new Rectangle(Point.Empty, f.Size));
        bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
        f.Close();
        return 0;
    }

    // ----- window ----------------------------------------------------------------------------------------------------

    public void SaveBounds()
    {
        var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        (_book.WindowX, _book.WindowY, _book.WindowW, _book.WindowH) = (b.X, b.Y, b.Width, b.Height);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_grid.IsCurrentCellInEditMode) _grid.EndEdit();
        SaveBounds();
        _book.Save();
        base.OnFormClosing(e);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DarkTitle(Handle);
    }

    private static void DarkTitle(IntPtr handle)
    {
        var on = 1;
        _ = DwmSetWindowAttribute(handle, 20, ref on, sizeof(int));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _bold.Dispose();
        base.Dispose(disposing);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
