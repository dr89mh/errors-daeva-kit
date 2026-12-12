using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using DaevaKit.Kit;
using DpsMeter.App;

namespace DaevaKit;

/// <summary>
/// The pet collection of a character as the game sent it at the last log-in the kit saw: every pet with its level and
/// the souls gathered towards the next one. Pets at the highest level gather no more souls.
/// </summary>
internal sealed class PetsForm : Form
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly ChecklistBook _book;
    private readonly Func<string?> _current;
    private readonly ComboBox _who;
    private readonly CheckBox _open;
    private readonly Label _summary;
    private readonly DataGridView _grid;
    private bool _filling;

    public PetsForm(ChecklistBook book, Func<string?> current)
    {
        _book = book;
        _current = current;
        Text = "Pets – " + KitText.AppName;
        Icon = KitApp.AppIcon(32);
        BackColor = Theme.Back;
        ForeColor = Theme.Text;
        Font = Theme.Ui(9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(D(780), D(680));
        MinimumSize = new Size(D(480), D(320));

        var top = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
            Padding = new Padding(D(14), D(8), D(10), D(2)), BackColor = Theme.Panel,
        };
        _who = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Header, ForeColor = Theme.Text,
            Width = D(220), Margin = new Padding(0, 3, D(12), 3),
        };
        _who.SelectedIndexChanged += (_, _) =>
        {
            if (!_filling) Fill();
        };
        _open = new CheckBox
        {
            Text = "Only pets that can still level up", AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(0, D(6), 0, 0),
            UseMnemonic = false,
        };
        _open.CheckedChanged += (_, _) => Fill();
        top.Controls.Add(_who);
        top.Controls.Add(_open);

        _summary = new Label
        {
            Dock = DockStyle.Top, AutoSize = false, Height = D(48), Padding = new Padding(D(14), D(4), D(10), D(4)),
            BackColor = Theme.Panel, ForeColor = Theme.Dim, UseMnemonic = false,
        };

        _grid = new DataGridView
        {
            Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false, RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false, BackgroundColor = Theme.Back, BorderStyle = BorderStyle.None, GridColor = Theme.Line,
            CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal, EnableHeadersVisualStyles = false,
            ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
        };
        _grid.DefaultCellStyle.BackColor = Theme.Back;
        _grid.DefaultCellStyle.ForeColor = Theme.Text;
        _grid.DefaultCellStyle.SelectionBackColor = Theme.Hover;
        _grid.DefaultCellStyle.SelectionForeColor = Theme.Text;
        _grid.DefaultCellStyle.Padding = new Padding(D(6), D(2), D(6), D(2));
        _grid.ColumnHeadersDefaultCellStyle.BackColor = Theme.Header;
        _grid.ColumnHeadersDefaultCellStyle.ForeColor = Theme.Dim;
        _grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Theme.Header;
        _grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(D(6), D(4), D(6), D(4));
        Column("pet", "Pet", 34, typeof(string));
        Column("genus", "Genus", 14, typeof(string));
        Column("level", "Level", 10, typeof(int));
        // souls: a pet at the highest level shows a dash (zero format)
        Column("souls", "Souls gathered", 14, typeof(int)).DefaultCellStyle.Format = "0;-0;–";
        Column("from", "Souls from", 28, typeof(string));
        Column("id", "Id", 9, typeof(int));

        Controls.Add(_grid);
        Controls.Add(_summary);
        Controls.Add(top);
        RefreshPets();
    }

    private int D(int px) => (int)Math.Round(px * DeviceDpi / 96f);

    /// <summary>A picture: shown without taking the focus.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Quiet { get; init; }

    protected override bool ShowWithoutActivation => Quiet;

    private DataGridViewColumn Column(string name, string header, int weight, Type type)
    {
        var c = new DataGridViewTextBoxColumn
        {
            Name = name, HeaderText = header, FillWeight = weight, ValueType = type, SortMode = DataGridViewColumnSortMode.Automatic,
        };
        if (type == typeof(int))
        {
            c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            c.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
            // the header keeps room for the sort arrow on its right: the numbers end where the header text ends
            c.DefaultCellStyle.Padding = new Padding(D(6), D(2), D(6 + 21), D(2));
        }
        _grid.Columns.Add(c);
        return c;
    }

    /// <summary>The characters with a pet collection, the one you play first; keeps the one chosen.</summary>
    public void RefreshPets()
    {
        var chosen = _who.SelectedItem as string;
        var names = _book.Characters.Where(c => c.Pets.Count > 0).OrderByDescending(c => c.PetsMs).Select(c => c.Name).ToList();
        var playing = _current();
        if (playing is not null && names.Remove(playing)) names.Insert(0, playing);
        _filling = true;
        _who.Items.Clear();
        foreach (var n in names) _who.Items.Add(n);
        _who.SelectedItem = chosen is not null && names.Contains(chosen) ? chosen : names.FirstOrDefault();
        _who.Visible = names.Count > 0;
        _filling = false;
        Fill();
    }

    private void Fill()
    {
        var ch = _book.Characters.FirstOrDefault(c => c.Name == _who.SelectedItem as string && c.Pets.Count > 0);
        _open.Visible = ch is not null;
        var keep = _grid.SortedColumn;
        var order = _grid.SortOrder;
        _grid.Rows.Clear();
        if (ch is null)
        {
            _summary.Text = "No pet collection yet. The game sends it when a character logs in: log in (or change character) " +
                            "once while the kit runs, also with the character tracker switched off.";
            return;
        }
        var top = ch.Pets.Values.Max(p => p.Level);
        var known = PetData.All;
        _grid.Columns["genus"]!.Visible = known.Values.Any(p => p.Genus.Length > 0);
        _grid.Columns["from"]!.Visible = known.Values.Any(p => p.From.Length > 0);
        foreach (var (id, p) in ch.Pets.OrderBy(p => p.Key))
        {
            if (_open.Checked && p.Level >= top) continue;
            known.TryGetValue(id, out var info);
            var row = _grid.Rows[_grid.Rows.Add(PetData.NameOf(id), info?.Genus ?? "", p.Level, p.Level >= top ? 0 : p.Souls,
                info?.From ?? "", (int)id)];
            if (id == ch.ActivePet) row.DefaultCellStyle.ForeColor = Theme.Accent;
            else if (p.Level >= top) row.DefaultCellStyle.ForeColor = Theme.Dim;
        }
        if (keep is not null && order != SortOrder.None)
            _grid.Sort(keep, order == SortOrder.Ascending ? System.ComponentModel.ListSortDirection.Ascending
                : System.ComponentModel.ListSortDirection.Descending);
        _grid.ClearSelection();

        var levels = ch.Pets.Values.GroupBy(p => p.Level).OrderByDescending(g => g.Key)
            .Select(g => $"{g.Count()} at level {g.Key}{(g.Key == top ? " (the highest)" : "")}");
        var when = DateTimeOffset.FromUnixTimeMilliseconds(ch.PetsMs).LocalDateTime.ToString("dd.MM. HH:mm", Inv);
        var line1 = $"{ch.Pets.Count} pets  ·  {string.Join("  ·  ", levels)}  ·  as of the log-in on {when}";
        var line2 = ch.ActivePet != 0 && ch.Pets.ContainsKey(ch.ActivePet) ? $"Out now: {PetData.NameOf(ch.ActivePet)} (gold)" : "";
        if (known.Count == 0)
            line2 += (line2.Length > 0 ? "  ·  " : "") + "The game sends numbers, not names: the kit has no pet names yet.";
        _summary.Text = line1 + (line2.Length > 0 ? "\n" + line2 : "");
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        // the grid picks its first row when it appears: no row is picked until you click one
        _grid.ClearSelection();
        _grid.CurrentCell = null;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ChecklistForm.DarkTitle(Handle);
    }

    /// <summary>A picture of the window (off every screen, nothing is saved).</summary>
    public static void Shot(ChecklistBook book, string? current, string png)
    {
        using var f = new PetsForm(book, () => current) { Quiet = true, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual };
        f.Location = new Point(-4000, 0);
        f.Show();
        Application.DoEvents();
        using var bmp = new Bitmap(f.Width, f.Height);
        f.DrawToBitmap(bmp, new Rectangle(Point.Empty, f.Size));
        bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
        f.Close();
    }
}
