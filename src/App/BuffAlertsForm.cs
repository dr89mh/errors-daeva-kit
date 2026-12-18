using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using DaevaKit.Kit;
using DpsMeter.App;
using DpsMeter.Meter;

namespace DaevaKit;

/// <summary>
/// "Buffs to watch": per class, the own buffs the box shows and which of them sound before they run out. The list has
/// the suggestions for the class and every own buff the kit has seen on a character of it (<c>buffs-seen.json</c>), so
/// it fills itself while playing. Every change is saved at once.
/// </summary>
internal sealed class BuffAlertsForm : Form
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly Lazy<GameData> Data = new(GameData.Load);
    private static readonly int[] Classes = [13, 12, 14, 18, 17, 11, 15, 16, 19];
    private static readonly int[] Leads = [500, 1_000, 1_500, 2_000, 2_500, 3_000, 4_000, 5_000];

    private readonly KitSettings _settings;
    private readonly BuffTracker _tracker;
    private readonly Action _changed;
    private readonly ComboBox _class;
    private readonly Label _summary;
    private readonly DataGridView _grid;
    private bool _filling;

    public BuffAlertsForm(KitSettings settings, BuffTracker tracker, int cls, Action changed)
    {
        _settings = settings;
        _tracker = tracker;
        _changed = changed;
        L.Lang = "en"; // as in the kit (the meter module sets it)
        Text = "Buffs to watch – " + KitText.AppName;
        Icon = KitApp.AppIcon(32);
        BackColor = Theme.Back;
        ForeColor = Theme.Text;
        Font = Theme.Ui(9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(D(860), D(520));
        MinimumSize = new Size(D(560), D(300));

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
        foreach (var c in Classes) _class.Items.Add(ClassName(c));
        _class.SelectedIndex = Math.Max(0, Array.IndexOf(Classes, cls));
        _class.SelectedIndexChanged += (_, _) =>
        {
            if (!_filling) Fill();
        };
        top.Controls.Add(_class);
        top.Controls.Add(MakeButton("Back to the suggestions", () =>
        {
            _settings.BuffWatches?.Remove(Class);
            _settings.Save();
            _changed();
            Fill();
        }));
        top.Controls.Add(MakeButton("Test the sound", () => AmbushSound.Play(_settings)));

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
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "watch", HeaderText = "In the box", FillWeight = 11 });
        TextColumn("buff", "Buff", 26);
        TextColumn("stacks", "Stacks", 9);
        TextColumn("lasts", "Lasts", 9);
        TextColumn("seen", "Seen", 26);
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "sound", HeaderText = "Sound", FillWeight = 9 });
        var lead = new DataGridViewComboBoxColumn
        {
            Name = "lead", HeaderText = "Warn before", FillWeight = 13, FlatStyle = FlatStyle.Flat,
            DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox,
        };
        foreach (var ms in Leads) lead.Items.Add(LeadText(ms));
        _grid.Columns.Add(lead);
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

        Controls.Add(_grid);
        Controls.Add(_summary);
        Controls.Add(top);
        Fill();
    }

    private int D(float px) => (int)Math.Round(px * DeviceDpi / 96f);

    private int Class => Classes[Math.Max(0, _class.SelectedIndex)];

    /// <summary>English class names (the kit is English whatever the meter's language).</summary>
    public static string ClassName(int cls) => cls switch
    {
        11 => "Gladiator",
        12 => "Templar",
        13 => "Assassin",
        14 => "Ranger",
        15 => "Sorcerer",
        16 => "Elementalist",
        17 => "Cleric",
        18 => "Chanter",
        19 => "Brawler",
        _ => "your class",
    };

    private static string LeadText(int ms) => $"{(ms / 1000.0).ToString("0.0", Inv)} s";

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

    /// <summary>The rows for the class: the buffs in the box (in their order), the suggestions, then every own buff seen
    /// on the class, the most frequent first.</summary>
    private void Fill()
    {
        _filling = true;
        var cls = Class;
        var watches = BuffPresets.WatchesFor(cls, _settings.BuffWatches, _settings.AmbushLeadMs);
        var seen = _tracker.Seen().Where(s => s.Class == cls).ToDictionary(s => s.Buff);
        var order = watches.Select(w => w.Buff)
            .Concat(BuffPresets.Of(cls).Select(p => p.Buff))
            // a buff of a second or less is over before a sound could help
            .Concat(seen.Values.Where(s => s.DurationMs >= 2_000).OrderByDescending(s => s.Count).Select(s => s.Buff))
            .Distinct().ToList();
        _grid.Rows.Clear();
        foreach (var buff in order)
        {
            var w = watches.FirstOrDefault(x => x.Buff == buff);
            var preset = BuffPresets.Find(cls, buff);
            seen.TryGetValue(buff, out var s);
            var name = BuffPresets.NameOf(buff, Data.Value.SkillName);
            var stacks = preset?.MaxStacks ?? s?.MaxStacks ?? 0;
            var lasts = s?.DurationMs ?? preset?.DurationMs ?? 0;
            var when = s is { LastMs: > 0 }
                ? $"{s.Count.ToString("#,0", Inv)}× · last {DateTimeOffset.FromUnixTimeMilliseconds(s.LastMs).LocalDateTime.ToString("dd.MM. HH:mm", Inv)}"
                : "not seen yet";
            if (preset is not null) when = "★ " + when;
            var leadMs = w?.LeadMs ?? preset?.LeadMs ?? DefaultLead(lasts);
            var row = _grid.Rows[_grid.Rows.Add(w is not null, name, stacks > 1 ? stacks.ToString(Inv) : "–",
                lasts > 0 ? LeadText((int)Math.Min(lasts, int.MaxValue)) : "–", when, w?.Sound ?? true, LeadText(Nearest(leadMs)), buff)];
            row.Cells["buff"].ToolTipText = (preset is not null ? preset.Note + " · " : "") + $"effect {buff}";
            if (w is null) row.DefaultCellStyle.ForeColor = s is null || s.Count < 3 ? Theme.Faint : Theme.Dim;
        }
        _grid.ClearSelection();
        var picked = watches.Count;
        var nothing = order.Count == 0
            ? $"Nothing seen on a {ClassName(cls)} yet. Play a fight with the kit running: your own buffs show up here by themselves."
            : $"{picked} buff{(picked == 1 ? "" : "s")} in the box for {ClassName(cls)}s. Tick a buff to see it in the box; the sound comes " +
              "the time you pick before a stack runs out.";
        _summary.Text = nothing + "\n★ suggested for the class · the list grows with every buff of your own the kit sees in a fight.";
        _filling = false;
    }

    /// <summary>A sound a third of the buff's time before it ends, at most 1.5 s.</summary>
    private static int DefaultLead(long lasts) => lasts > 0 ? (int)Math.Clamp(lasts / 3, 500, 1_500) : 1_500;

    private static int Nearest(int ms) => Leads.MinBy(l => Math.Abs(l - ms));

    private void Save()
    {
        var cls = Class;
        var seen = _tracker.Seen().Where(s => s.Class == cls).ToDictionary(s => s.Buff);
        var list = new List<WatchedBuff>();
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.Cells["watch"].Value is not true || row.Cells["id"].Value is not uint buff) continue;
            var preset = BuffPresets.Find(cls, buff);
            seen.TryGetValue(buff, out var s);
            var lead = Leads.FirstOrDefault(l => LeadText(l) == row.Cells["lead"].Value as string, 1_500);
            list.Add(new WatchedBuff
            {
                Buff = buff, Name = row.Cells["buff"].Value as string ?? BuffPresets.NameOf(buff, _ => null),
                Sound = row.Cells["sound"].Value is true, LeadMs = lead,
                MaxStacks = preset?.MaxStacks ?? (s?.MaxStacks is > 1 and <= 10 ? s.MaxStacks : 0),
            });
            row.DefaultCellStyle.ForeColor = Theme.Text;
        }
        _settings.BuffWatches ??= new Dictionary<int, List<WatchedBuff>>();
        _settings.BuffWatches[cls] = list;
        _settings.Save();
        _changed();
        _summary.Text = $"{list.Count} buff{(list.Count == 1 ? "" : "s")} in the box for {ClassName(cls)}s. Tick a buff to see it in the " +
                        "box; the sound comes the time you pick before a stack runs out.\n★ suggested for the class · the list grows " +
                        "with every buff of your own the kit sees in a fight.";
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

    /// <summary>A picture of the window (off every screen; nothing is changed).</summary>
    public static void Shot(KitSettings settings, BuffTracker tracker, int cls, string png)
    {
        using var f = new BuffAlertsForm(settings, tracker, cls, () => { }) { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual };
        f.Location = new Point(-4000, 0);
        f.Show();
        Application.DoEvents();
        using var bmp = new Bitmap(f.Width, f.Height);
        f.DrawToBitmap(bmp, new Rectangle(Point.Empty, f.Size));
        bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
        f.Close();
    }
}

/// <summary><c>DaevaKit buffs-window-preview &lt;png&gt; [--class 12] [--seen file.json | --pcap rec.pcapng [--save-seen f]]</c>
/// (development): the "Buffs to watch" window as a picture, with the buffs seen from the file (default: the kit's own) or
/// learned from a recording, without a window on the screen and without saving the settings.</summary>
internal static class BuffAlertsPreview
{
    public static int Window(string[] args)
    {
        string? Arg(string name) => Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        var cls = int.TryParse(Arg("--class"), out var c) ? c : 13;
        var tracker = new BuffTracker();
        if (Arg("--pcap") is { } pcap) Learn(tracker, pcap);
        else tracker.LoadSeen(Arg("--seen") ?? KitPaths.BuffsSeen);
        if (Arg("--save-seen") is { } save) tracker.SaveSeen(save);
        BuffAlertsForm.Shot(KitSettings.Load(), tracker, cls, args[0]);
        return 0;
    }

    /// <summary>The own buffs of a recording, as the kit would learn them live (up to <paramref name="untilS"/> seconds in;
    /// returns the time there, capture clock).</summary>
    public static long Learn(BuffTracker tracker, string pcap, double untilS = double.MaxValue)
    {
        long t0 = -1, last = 0;
        var events = new List<DpsMeter.Protocol.GameEvent>();
        using var session = new CubeRadar.Core.Dump.DumpSession(CubeRadar.Core.Protocol.OpcodeBook.Empty,
            new CubeRadar.Core.Dump.DumpOptions { WriteHeartbeats = false }, jsonlPath: null);
        session.Tap = (CubeRadar.Core.Capture.GameFlow flow, in CubeRadar.Core.Protocol.FrameMeta meta, ReadOnlySpan<byte> body) =>
        {
            if (t0 < 0) t0 = flow.TimeMs;
            if ((flow.TimeMs - t0) / 1000.0 > untilS) return;
            last = flow.TimeMs;
            var kind = CubeRadar.Core.Protocol.Op.KindOf(meta.Opcode);
            if (kind == CubeRadar.Core.Protocol.Frame.Heartbeat && body.Length == 8)
                tracker.OnServerTime(System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(body), flow.TimeMs);
            if (!BuffTracker.Wants(kind)) return;
            events.Clear();
            DpsMeter.Protocol.CombatDecoder.Decode(meta.Opcode, body, flow.TimeMs, events);
            foreach (var e in events) tracker.OnEvent(e);
        };
        CubeRadar.Core.Capture.CaptureFileSource.ReadAll(pcap, raw => session.OnPacket(raw, "replay"));
        return last;
    }
}