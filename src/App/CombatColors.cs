using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using DpsMeter.App;
using DpsMeter.Meter;
using DpsMeter.Protocol;

namespace DaevaKit;

/// <summary>The colours of the damage numbers: the kit's by default, each one the user's own when set (as hex,
/// "#FF9624", in the kit's settings).</summary>
internal sealed record CombatPalette(Color Hit, Color Crit, Color Big, Color Tick, Color Small, Color Perfect, Color Double,
    Color Heal, Color Taken)
{
    /// <summary>Every colour: its key in the settings, what it is for, and the kit's choice.</summary>
    public static readonly (string Key, string Label, Color Default)[] Entries =
    [
        ("hit", "Normal hit", Color.FromArgb(250, 250, 252)),
        ("crit", "Critical hit", Color.FromArgb(255, 150, 36)),
        ("big", "Your biggest hits: flash and rays", Color.FromArgb(255, 205, 90)),
        ("perfect", "Perfect hit (diamond)", Color.FromArgb(96, 226, 255)),
        ("double", "Double damage (bolt)", Color.FromArgb(255, 96, 206)),
        ("tick", "Damage over time", Color.FromArgb(200, 176, 255)),
        ("small", "Small hits and misses", Color.FromArgb(172, 178, 190)),
        ("heal", "Heals", Color.FromArgb(118, 238, 146)),
        ("taken", "Damage you take", Color.FromArgb(255, 96, 96)),
    ];

    public static CombatPalette Default { get; } = From(null);

    public static CombatPalette From(IReadOnlyDictionary<string, string>? own)
    {
        Color C(string key) => own is not null && own.TryGetValue(key, out var hex) && TryParse(hex, out var c)
            ? c
            : Entries.First(e => e.Key == key).Default;
        return new CombatPalette(C("hit"), C("crit"), C("big"), C("tick"), C("small"), C("perfect"), C("double"), C("heal"), C("taken"));
    }

    /// <summary>"#FF9624", "FF9624" or "#F92" (no transparency: the numbers fade on their own).</summary>
    public static bool TryParse(string? text, out Color color)
    {
        color = Color.Empty;
        var t = (text ?? "").Trim().TrimStart('#');
        if (t.Length == 3) t = string.Concat(t.Select(c => new string(c, 2)));
        if (t.Length != 6 || !int.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)) return false;
        color = Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
        return true;
    }

    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}

/// <summary>
/// The colours of the damage numbers to set: a row per kind with a swatch (click: the Windows colour picker), the hex
/// value to type and a button back to the kit's colour, a preview with sample numbers on top. Every change applies at
/// once and is saved.
/// </summary>
internal sealed class CombatColorsForm : Form
{
    private readonly KitSettings _settings;
    private readonly Action _changed;
    private readonly PictureBox _preview = new() { Dock = DockStyle.Top, BackColor = Theme.Back };
    private readonly Dictionary<string, (Button Swatch, TextBox Hex)> _rows = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 33 };
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private CombatTextPainter? _paint;
    private Bitmap? _frame;

    public CombatColorsForm(KitSettings settings, Action changed, Action demo)
    {
        _settings = settings;
        _changed = changed;
        Text = "Damage numbers: colours – Errors Daeva Kit";
        Icon = TrayApp.AppIcon();
        BackColor = Theme.Back;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9.5f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;

        var scale = DeviceDpi / 96f;
        _paint = new CombatTextPainter(0.8f * scale);
        _preview.Height = _paint.Size.Height;
        _preview.Paint += (_, e) =>
        {
            if (_frame is not null) e.Graphics.DrawImage(_frame, (_preview.Width - _frame.Width) / 2, 0);
        };

        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, ColumnCount = 4, Padding = new Padding(14, 10, 14, 4), BackColor = Theme.Back,
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        foreach (var (key, label, _) in CombatPalette.Entries)
        {
            var name = new Label { Text = label, AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(0, 9, 16, 0) };
            var swatch = new Button { Width = 46, Height = 26, FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 4, 8, 4), Cursor = Cursors.Hand };
            swatch.FlatAppearance.BorderColor = Theme.Line;
            var hex = new TextBox
            {
                Width = 86, BackColor = Theme.Panel, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 10f), Margin = new Padding(0, 5, 8, 4), CharacterCasing = CharacterCasing.Upper, MaxLength = 7,
            };
            var reset = new Button
            {
                Text = "Default", AutoSize = true, FlatStyle = FlatStyle.Flat, ForeColor = Theme.Dim, BackColor = Theme.Panel,
                Margin = new Padding(0, 4, 0, 4), Cursor = Cursors.Hand,
            };
            reset.FlatAppearance.BorderColor = Theme.Line;
            var k = key;
            swatch.Click += (_, _) =>
            {
                using var dialog = new ColorDialog { Color = Current(k), FullOpen = true, AnyColor = true };
                if (dialog.ShowDialog(this) == DialogResult.OK) Set(k, dialog.Color);
            };
            hex.KeyDown += (_, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                TakeHex(k);
            };
            hex.TextChanged += (_, _) =>
            {
                // a complete value applies while typing; a broken one turns red
                var ok = CombatPalette.TryParse(hex.Text, out var c);
                hex.ForeColor = ok ? Theme.Text : Theme.Danger;
                if (ok && hex.Text.TrimStart('#').Length == 6 && c.ToArgb() != Current(k).ToArgb()) Set(k, c, keepText: true);
            };
            hex.Leave += (_, _) => TakeHex(k);
            reset.Click += (_, _) => Set(k, null);
            table.Controls.AddRange([name, swatch, hex, reset]);
            _rows[key] = (swatch, hex);
        }

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(14, 6, 14, 12),
            BackColor = Theme.Back,
        };
        Button Btn(string text, Action click)
        {
            var b = new Button
            {
                Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, ForeColor = Theme.Text, BackColor = Theme.Panel,
                Margin = new Padding(0, 0, 8, 0), Cursor = Cursors.Hand, Padding = new Padding(6, 2, 6, 2),
            };
            b.FlatAppearance.BorderColor = Theme.Line;
            b.Click += (_, _) => click();
            return b;
        }
        buttons.Controls.Add(Btn("Show a test in the game", demo));
        buttons.Controls.Add(Btn("All back to the kit's colours", () =>
        {
            _settings.CombatColors.Clear();
            Saved();
        }));
        buttons.Controls.Add(Btn("Close", Close));

        var hint = new Label
        {
            Dock = DockStyle.Top, AutoSize = false, Height = (int)(52 * DeviceDpi / 96f), ForeColor = Theme.Dim,
            Padding = new Padding(14, 8, 14, 0),
            Text = "Click a colour to pick it, or type its hex value (#FF9624). Critical hits get a lighter shade on top, " +
                   "the dark edge follows each colour.",
        };
        Controls.Add(buttons);
        Controls.Add(table);
        Controls.Add(hint);
        Controls.Add(_preview);
        Fill();
        ClientSize = new Size(Math.Max(_paint.Size.Width, table.PreferredSize.Width) + (int)(8 * scale),
            _preview.Height + hint.Height + table.PreferredSize.Height + buttons.PreferredSize.Height);
        _timer.Tick += (_, _) => Animate();
        _timer.Start();
    }

    private Color Current(string key) => CombatPalette.From(_settings.CombatColors) is var p
        ? key switch
        {
            "hit" => p.Hit, "crit" => p.Crit, "big" => p.Big, "perfect" => p.Perfect, "double" => p.Double, "tick" => p.Tick,
            "small" => p.Small, "heal" => p.Heal, _ => p.Taken,
        }
        : Color.Empty;

    private void TakeHex(string key)
    {
        var hex = _rows[key].Hex;
        if (CombatPalette.TryParse(hex.Text, out var c)) Set(key, c);
        else hex.Text = CombatPalette.Hex(Current(key)); // back to what is set
    }

    /// <summary>A colour of the user's (null: the kit's again).</summary>
    private void Set(string key, Color? color, bool keepText = false)
    {
        var standard = CombatPalette.Entries.First(e => e.Key == key).Default;
        if (color is not { } c || c.ToArgb() == standard.ToArgb()) _settings.CombatColors.Remove(key);
        else _settings.CombatColors[key] = CombatPalette.Hex(c);
        Saved(keepText ? key : null);
    }

    private void Saved(string? typing = null)
    {
        _settings.Save();
        Fill(typing);
        _changed();
    }

    private void Fill(string? typing = null)
    {
        foreach (var (key, (swatch, hex)) in _rows)
        {
            var c = Current(key);
            swatch.BackColor = c;
            swatch.FlatAppearance.MouseOverBackColor = c;
            if (key != typing) hex.Text = CombatPalette.Hex(c);
            hex.ForeColor = Theme.Text;
        }
        if (_paint is not null) _paint.Palette = CombatPalette.From(_settings.CombatColors);
    }

    /// <summary>The window as a picture (development: <c>DaevaKit combat-colors-preview &lt;png&gt; [key=#hex …]</c>), with the
    /// preview <paramref name="t"/> seconds into its round. Nothing is saved.</summary>
    public static int Picture(string png, IEnumerable<string> colors, double t = 0.62)
    {
        var settings = new KitSettings();
        foreach (var c in colors.Select(c => c.Split('=')).Where(c => c.Length == 2)) settings.CombatColors[c[0]] = c[1];
        using var form = new CombatColorsForm(settings, () => { }, () => { });
        form._timer.Stop();
        // shown far off the screen for a moment: only a shown window draws its controls
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-5000, -5000);
        form.ShowInTaskbar = false;
        form.Show();
        Application.DoEvents();
        form.Animate(t);
        Application.DoEvents();
        using var bmp = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bmp, new Rectangle(Point.Empty, form.Size));
        bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
        Console.WriteLine("picture: " + png);
        return 0;
    }

    /// <summary>The preview: the same sample numbers again and again, every kind once.</summary>
    private void Animate(double? at = null)
    {
        if (_paint is null || !_preview.IsHandleCreated) return;
        var cycle = 2.6;
        var t = at ?? _clock.Elapsed.TotalSeconds % cycle;
        var state = CombatColorsPreview.State(t, _paint);
        var size = _paint.Size;
        _frame ??= new Bitmap(size.Width, size.Height);
        using (var g = Graphics.FromImage(_frame))
        {
            g.Clear(Theme.Back);
            _paint.Draw(g, state, t, CombatColorsPreview.Options, _ => null, frame: false);
        }
        _preview.Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _paint?.Dispose();
            _frame?.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>Sample numbers for the colour preview: every kind of number once, a few new ones each time round.</summary>
internal static class CombatColorsPreview
{
    public static readonly CombatTextOptions Options = new(Heals: true, Taken: true, Ticks: true, Short: true, Icons: false,
        Motion: CombatMotion.Arc);

    private static readonly (double At, CombatPop Pop)[] Script =
    [
        (0.00, new(0, PopKind.Damage, 1, 8_420, HitFlags.None)),
        (0.10, new(0, PopKind.Damage, 2, 15_310, HitFlags.Crit)),
        (0.25, new(0, PopKind.Damage, 2, 14_880, HitFlags.Perfect | HitFlags.Crit)),
        (0.40, new(0, PopKind.Damage, 2, 18_400, HitFlags.Double | HitFlags.Crit)),
        (0.20, new(0, PopKind.Damage, 3, 2_640, HitFlags.Tick)),
        (0.30, new(0, PopKind.Damage, 4, 900, HitFlags.None)),
        (0.35, new(0, PopKind.Damage, 5, 1_100, HitFlags.None)),
        (0.30, new(0, PopKind.Heal, 6, 3_210, HitFlags.None)),
        (0.30, new(0, PopKind.Taken, 7, 7_960, HitFlags.None)),
        (0.55, new(0, PopKind.Damage, 8, 112_480, HitFlags.Crit)),
    ];

    /// <summary>The numbers <paramref name="t"/> seconds into the round.</summary>
    public static CombatTextState State(double t, CombatTextPainter paint)
    {
        var s = new CombatTextState();
        // some ordinary hits before: what counts as big and small
        for (var i = 0; i < 40; i++) s.Warm(new CombatPop(0, PopKind.Damage, 9, 9_000 + i * 50, HitFlags.None));
        var last = 0.0;
        foreach (var (at, pop) in Script.OrderBy(x => x.At).Where(x => x.At <= t))
        {
            s.Update(at, at - last, paint.Height, paint.Drift, paint.Limit);
            s.Add(pop, at, Options);
            last = at;
        }
        s.Update(t, 1, paint.Height, paint.Drift, paint.Limit);
        return s;
    }
}
