using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using DaevaKit.Kit;
using DpsMeter.App;
using DpsMeter.Meter;

namespace DaevaKit;

/// <summary>
/// "Skills to track": per class, the skills that get a cooldown icon and which of them sound when they are ready again.
/// The list has every active skill of the class; the ones the kit has seen used (<c>cooldowns-seen.json</c>) come first,
/// with the uses and the cooldown the game sent. Every change is saved at once.
/// </summary>
internal sealed class CooldownsForm : Form
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly Lazy<GameData> Data = new(GameData.Load);
    private static readonly int[] Classes = [13, 12, 14, 18, 17, 11, 15, 16, 19];

    private readonly KitSettings _settings;
    private readonly CooldownTracker _tracker;
    private readonly Action _changed;
    private readonly SkillIcons _icons = new(enabled: true);
    private readonly ComboBox _class;
    private readonly Label _summary;
    private readonly DataGridView _grid;
    private bool _filling;

    public CooldownsForm(KitSettings settings, CooldownTracker tracker, int cls, Action changed)
    {
        _settings = settings;
        _tracker = tracker;
        _changed = changed;
        L.Lang = "en"; // as in the kit (the meter module sets it)
        Text = "Skills to track – " + KitText.AppName;
        Icon = KitApp.AppIcon(32);
        BackColor = Theme.Back;
        ForeColor = Theme.Text;
        Font = Theme.Ui(9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(D(820), D(560));
        MinimumSize = new Size(D(560), D(320));

        var top = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
            Padding = new Padding(D(14), D(8), D(10), D(2)), BackColor = Theme.Panel,
        };
        _class = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Header, ForeColor = Theme.Text,
            Width = D(170), Margin = new Padding(0, 3, D(12), 3),
        };
        foreach (var c in Classes) _class.Items.Add(BuffAlertsForm.ClassName(c));
        _class.SelectedIndex = Math.Max(0, Array.IndexOf(Classes, cls));
        _class.SelectedIndexChanged += (_, _) =>
        {
            if (!_filling) Fill();
        };
        top.Controls.Add(_class);
        top.Controls.Add(MakeButton("None", () =>
        {
            _settings.CooldownWatches?.Remove(Class);
            _settings.Save();
            _changed();
            Fill();
        }));
        top.Controls.Add(MakeButton("Test the sound", () => CooldownSound.Play(_settings)));

        _summary = new Label
        {
            Dock = DockStyle.Top, AutoSize = false, Height = D(48), Padding = new Padding(D(14), D(4), D(10), D(4)),
            BackColor = Theme.Panel, ForeColor = Theme.Dim, UseMnemonic = false,
        };

        _grid = new DataGridView
        {
            Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
            RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false,
            BackgroundColor = Theme.Back, BorderStyle = BorderStyle.None, GridColor = Theme.Line,
            CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal, EnableHeadersVisualStyles = false,
            ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize, EditMode = DataGridViewEditMode.EditOnEnter,
            RowTemplate = { Height = D(30) },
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
        _grid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False;
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "watch", HeaderText = "Icon", FillWeight = 8 });
        _grid.Columns.Add(new DataGridViewImageColumn
        {
            Name = "pic", HeaderText = "", FillWeight = 6, ImageLayout = DataGridViewImageCellLayout.Zoom,
            DefaultCellStyle = { NullValue = null, Padding = new Padding(D(2)) },
        });
        TextColumn("skill", "Skill", 30);
        TextColumn("uses", "Uses", 8);
        TextColumn("cooldown", "Cooldown", 11);
        TextColumn("seen", "Used", 24);
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "sound", HeaderText = "Sound", FillWeight = 10 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "id", Visible = false, ValueType = typeof(uint) });
        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.IsCurrentCellDirty) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _grid.CellValueChanged += (_, e) =>
        {
            if (!_filling && e.RowIndex >= 0) Save();
        };
        _grid.DataError += (_, e) => e.ThrowException = false;
        _icons.IconReady += () =>
        {
            if (IsHandleCreated && !IsDisposed) BeginInvoke(RefreshIcons);
        };

        Controls.Add(_grid);
        Controls.Add(_summary);
        Controls.Add(top);
        Fill();
    }

    private int D(float px) => (int)Math.Round(px * DeviceDpi / 96f);

    private int Class => Classes[Math.Max(0, _class.SelectedIndex)];

    private void TextColumn(string name, string header, int weight) =>
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = name, HeaderText = header, FillWeight = weight, ReadOnly = true, SortMode = DataGridViewColumnSortMode.NotSortable,
        });

    private Button MakeButton(string text, Action click)
    {
        var b = new Button
        {
            Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Theme.Header, ForeColor = Theme.Text,
            Margin = new Padding(0, 2, D(8), 2), UseMnemonic = false,
        };
        b.FlatAppearance.BorderColor = Theme.Line;
        b.Click += (_, _) => click();
        return b;
    }

    private static string Seconds(long ms) => ms >= 100_000
        ? $"{ms / 60_000}:{ms / 1000 % 60:D2} min"
        : $"{(ms / 1000.0).ToString(ms >= 10_000 ? "0.0" : "0.00", Inv)} s";

    private List<CooldownWatch> Watches(int cls) =>
        _settings.CooldownWatches is { } all && all.TryGetValue(cls, out var list) ? list : [];

    /// <summary>The rows for the class: the skills with an icon (in their order), the skills used on the class (the most
    /// used first), then every other active skill of the class.</summary>
    private void Fill()
    {
        _filling = true;
        var cls = Class;
        var watches = Watches(cls);
        // per family the code used last (its specializations), with the most recent uses and cooldown
        var seen = _tracker.Seen().Where(s => s.Class == cls).GroupBy(s => s.Family)
            .ToDictionary(g => g.Key, g => (Last: g.MaxBy(s => s.LastMs)!, Casts: g.Sum(s => s.Casts)));
        var names = Data.Value.ClassSkills(cls).ToDictionary(x => x.Family, x => x.Name);
        var order = watches.Select(w => w.Family)
            .Concat(seen.Where(kv => kv.Value.Casts > 0).OrderByDescending(kv => kv.Value.Casts).Select(kv => kv.Key))
            .Concat(names.Keys)
            .Distinct().ToList();
        _grid.Rows.Clear();
        foreach (var family in order)
        {
            var w = watches.FirstOrDefault(x => x.Family == family);
            var has = seen.TryGetValue(family, out var s);
            var code = has ? s.Last.Code : family;
            var name = names.GetValueOrDefault(family) ?? w?.Name ?? Data.Value.SkillName(family) ?? $"Skill {family}";
            var uses = has ? s.Last.Uses : CooldownPresets.UsesOf(family);
            var cooldown = has && s.Last.CooldownMs > 0
                ? s.Last.CooldownMs < SkillTimer.Shortest ? "none" : Seconds(s.Last.CooldownMs)
                : "–";
            var when = has && s.Last.LastMs > 0
                ? $"{s.Casts.ToString("#,0", Inv)}× · last {DateTimeOffset.FromUnixTimeMilliseconds(s.Last.LastMs).LocalDateTime.ToString("dd.MM. HH:mm", Inv)}"
                : "not seen yet";
            var row = _grid.Rows[_grid.Rows.Add(w is not null, _icons.Get(code) ?? (object)DBNull.Value, name, uses > 1 ? uses.ToString(Inv) : "–", cooldown,
                when, w?.Sound ?? false, family)];
            row.Tag = code;
            var specs = string.Join(", ", CooldownPresets.Specs(code));
            row.Cells["skill"].ToolTipText = $"skill {code}" + (specs.Length > 0 ? $" · specializations {specs}" : "");
            if (w is null) row.DefaultCellStyle.ForeColor = has ? Theme.Dim : Theme.Faint;
        }
        _grid.ClearSelection();
        Summary(watches.Count, cls);
        _filling = false;
    }

    private void RefreshIcons()
    {
        foreach (DataGridViewRow row in _grid.Rows)
            if (row.Tag is uint code && row.Cells["pic"].Value is not Image && _icons.Get(code) is { } img)
                row.Cells["pic"].Value = img;
    }

    private void Summary(int picked, int cls) =>
        _summary.Text = (picked == 0
                            ? $"No icons for {BuffAlertsForm.ClassName(cls)}s yet. Tick a skill to get an icon for it; drag the icons where you like while unlocked."
                            : $"{picked} icon{(picked == 1 ? "" : "s")} for {BuffAlertsForm.ClassName(cls)}s. Drag them where you like while " +
                              "unlocked (right click on an icon: lock, size, sound).") +
                        "\nUses and cooldowns come from the game (with your cooldown reduction) · Sound: a short note when the skill is ready again.";

    private void Save()
    {
        var cls = Class;
        var old = Watches(cls).ToDictionary(w => w.Family);
        var list = new List<CooldownWatch>();
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.Cells["watch"].Value is not true || row.Cells["id"].Value is not uint family) continue;
            var w = old.TryGetValue(family, out var had) ? had : new CooldownWatch { Family = family };
            w.Name = row.Cells["skill"].Value as string ?? w.Name;
            w.Sound = row.Cells["sound"].Value is true;
            list.Add(w);
            row.DefaultCellStyle.ForeColor = Theme.Text;
        }
        _settings.CooldownWatches ??= new Dictionary<int, List<CooldownWatch>>();
        _settings.CooldownWatches[cls] = list;
        _settings.Save();
        _changed();
        Summary(list.Count, cls);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _grid.ClearSelection();
        _grid.CurrentCell = null;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ChecklistForm.DarkTitle(Handle);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _icons.Dispose();
        base.Dispose(disposing);
    }

    /// <summary>A picture of the window (off every screen; nothing is changed). Waits for the icons.</summary>
    public static void Shot(KitSettings settings, CooldownTracker tracker, int cls, string png)
    {
        using var f = new CooldownsForm(settings, tracker, cls, () => { }) { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual };
        f.Location = new Point(-4000, 0);
        f._icons.FetchAsync(f._grid.Rows.Cast<DataGridViewRow>().Select(r => r.Tag).OfType<uint>()).Wait(TimeSpan.FromSeconds(20));
        f.RefreshIcons();
        f.Show();
        Application.DoEvents();
        using var bmp = new Bitmap(f.Width, f.Height);
        f.DrawToBitmap(bmp, new Rectangle(Point.Empty, f.Size));
        bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
        f.Close();
    }
}

/// <summary><c>DaevaKit cooldowns-window-preview &lt;png&gt; [--class 13] [--seen file.json | --pcap rec.pcapng [--save-seen f]]
/// [--watch 13060000,13300000]</c> (development): the "Skills to track" window as a picture, with the skills seen from the
/// file (default: the kit's own) or from a recording, without a window on the screen and without saving the settings.</summary>
internal static class CooldownsWindowPreview
{
    public static int Run(string[] args)
    {
        if (args.Length < 1) return 2;
        string? Arg(string name) => Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        var cls = int.TryParse(Arg("--class"), out var c) ? c : 13;
        var tracker = new CooldownTracker();
        if (Arg("--pcap") is { } pcap) CooldownsPreview.Learn(tracker, pcap);
        else tracker.LoadSeen(Arg("--seen") ?? KitPaths.CooldownsSeen);
        if (Arg("--save-seen") is { } save) tracker.SaveSeen(save);
        // a copy of the settings: the picture never saves them
        var settings = new KitSettings();
        var watch = (Arg("--watch") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => uint.TryParse(p, out var f) ? f : 0).Where(f => f != 0)
            .Select((f, i) => new CooldownWatch { Family = f, Sound = i == 0 }).ToList();
        if (watch.Count > 0) settings.CooldownWatches = new() { [cls] = watch };
        CooldownsForm.Shot(settings, tracker, cls, args[0]);
        return 0;
    }
}
