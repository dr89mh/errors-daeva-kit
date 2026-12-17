using System.Drawing;
using System.Windows.Forms;
using CubeRadar.Core.Audio;

namespace CubeRadar.Cli;

/// <summary>What the overlay and its settings window can ask the radar to do.</summary>
internal sealed record OverlayActions(
    Action Quit,
    Action TestSound,
    Func<string> GetNorth,
    Action<string> SetNorth,
    Action OpenCaptures,
    Func<string>? GetFaction = null,
    Action<string>? SetFaction = null,
    CubeActions? Cubes = null,
    Action<int>? SetCaptureKeepDays = null);

/// <summary>Hiding cubes the user cannot collect, and the automatic expiry (see RadarEngine.Hide / ExpireMinutes).</summary>
internal sealed record CubeActions(
    Func<uint, bool> Hide,
    Action HideTarget,
    Func<int> UnhideAll,
    Func<int> HiddenCount,
    Action<int> SetExpireMinutes);

/// <summary>
/// Settings opened from the overlay's gear button (or the tray). Every change applies at once and is saved; there is
/// no OK / Cancel. Runs on the overlay's UI thread.
/// </summary>
internal sealed class SettingsForm : Form
{
    private static readonly Color Bg = Color.FromArgb(22, 27, 33), Field = Color.FromArgb(32, 39, 47), Fg = Color.FromArgb(230, 235, 240),
        Muted = Color.FromArgb(139, 150, 163), Accent = Color.FromArgb(77, 163, 255), Danger = Color.FromArgb(255, 107, 91);

    private static readonly (string Value, string Text)[] Norths =
        [("-y", "−Y (default)"), ("+y", "+Y"), ("+x", "+X"), ("-x", "−X")];

    private bool _preview;

    /// <summary>The PNG preview must not steal the focus from the game.</summary>
    protected override bool ShowWithoutActivation => _preview;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var dark = 1;
        DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE: dark title bar
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public SettingsForm(RadarSettings settings, OverlayActions actions, Action applied, Action resetPosition,
        MinimapHeading? heading = null, Action? resetArrowPosition = null)
    {
        Text = "Cube radar – settings";
        Icon = OverlayWindow.AppIcon();
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        ShowInTaskbar = true;
        BackColor = Bg;
        ForeColor = Fg;
        Font = new Font("Segoe UI", 9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16, 12, 16, 12);

        void Save()
        {
            settings.Save();
            applied();
        }

        var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill, BackColor = Bg };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        void Section(string title)
        {
            var l = new Label { Text = title, AutoSize = true, ForeColor = Accent, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 10, 0, 4) };
            grid.Controls.Add(l);
            grid.SetColumnSpan(l, 2);
        }

        void Row(string label, Control control)
        {
            grid.Controls.Add(new Label { Text = label, AutoSize = true, ForeColor = Fg, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 12, 6) });
            control.Margin = new Padding(0, 3, 0, 3);
            grid.Controls.Add(control);
        }

        void Full(Control control)
        {
            grid.Controls.Add(control);
            grid.SetColumnSpan(control, 2);
        }

        // ---- sound
        Section("Sound for a new cube");
        var sound = Check("Play a sound", settings.SoundEnabled);
        sound.CheckedChanged += (_, _) => { settings.SoundEnabled = sound.Checked; Save(); };
        var test = Btn("Test");
        test.Click += (_, _) => actions.TestSound();
        Full(Flow(sound, test));

        var styles = KitSounds.Styles;
        var styleId = KitSounds.Known(settings.SoundStyle, RadarSettings.DefaultSoundStyle);
        var style = Combo(styles.Select(st => st.Name), styles.ToList().FindIndex(st => st.Id == styleId));
        style.SelectedIndexChanged += (_, _) =>
        {
            settings.SoundStyle = styles[style.SelectedIndex].Id;
            Save();
            actions.TestSound();
        };
        Row("Sound", style);

        var volume = new TrackBar { Minimum = 5, Maximum = 100, TickFrequency = 10, SmallChange = 5, LargeChange = 10, Width = 200,
            Value = Math.Clamp(settings.SoundVolumePct, 5, 100), BackColor = Bg };
        var volumeText = new Label { AutoSize = true, ForeColor = Muted, Text = $"{volume.Value} %", Margin = new Padding(6, 8, 0, 0) };
        // Play the sound at the new volume once the slider rests (not on every step while dragging).
        var preview = new System.Windows.Forms.Timer { Interval = 200 };
        preview.Tick += (_, _) => { preview.Stop(); actions.TestSound(); };
        Disposed += (_, _) => preview.Dispose();
        volume.ValueChanged += (_, _) =>
        {
            settings.SoundVolumePct = volume.Value;
            volumeText.Text = $"{volume.Value} %";
            Save();
            preview.Stop();
            preview.Start();
        };
        Row("Volume", Flow(volume, volumeText));

        var file = new TextBox { Width = 230, ReadOnly = true, BackColor = Field, ForeColor = Fg, BorderStyle = BorderStyle.FixedSingle, Text = settings.SoundFile ?? "" };
        var browse = Btn("Browse …");
        browse.Click += (_, _) =>
        {
            using var dlg = new OpenFileDialog { Filter = "WAV files (*.wav)|*.wav", Title = "Sound for new cubes" };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            settings.SoundFile = file.Text = dlg.FileName;
            Save();
        };
        var clear = Btn("Use the built-in sound");
        clear.Click += (_, _) => { settings.SoundFile = null; file.Text = ""; Save(); };
        Row("Own .wav (optional)", Flow(file, browse, clear));

        // ---- cubes nobody collects
        if (actions.Cubes is { } cubes)
        {
            Section("Hiding cubes");
            var minutes = new List<int> { 0, 5, 10, 20, 30 };
            if (!minutes.Contains(settings.CubeExpireMinutes)) minutes.Add(settings.CubeExpireMinutes); // set by hand in settings.json
            minutes.Sort();
            var expire = Combo(minutes.Select(m => m switch { 0 => "never", 10 => "after 10 min (default)", _ => $"after {m} min" }),
                minutes.IndexOf(settings.CubeExpireMinutes));
            expire.Width = 200;
            expire.SelectedIndexChanged += (_, _) => cubes.SetExpireMinutes(minutes[expire.SelectedIndex]);
            Row("Hide automatically", expire);
            Full(new Label { Text = "A cube disappears when it was neither opened nor reported again for this long. When it comes back " +
                                    "into view, it appears again.",
                AutoSize = true, ForeColor = Muted, MaximumSize = new Size(420, 0), Margin = new Padding(0, 0, 0, 4) });

            var unhide = Btn("Show hidden cubes again");
            unhide.Click += (_, _) => cubes.UnhideAll();
            void RefreshHidden()
            {
                var n = cubes.HiddenCount();
                unhide.Text = n > 0 ? $"Show hidden cubes again ({n})" : "No cubes hidden";
                unhide.Enabled = n > 0;
            }
            RefreshHidden();
            var hiddenPoll = new System.Windows.Forms.Timer { Interval = 500 };
            hiddenPoll.Tick += (_, _) => RefreshHidden();
            hiddenPoll.Start();
            Disposed += (_, _) => hiddenPoll.Dispose();
            Full(unhide);
            Full(new Label { Text = "By hand: Ctrl+Shift+Del hides the cube the arrow points to (the nearest one). Or click the cube in the " +
                                    "mini radar (hold Alt in the game). " +
                                    "It stays hidden as long as it exists.",
                AutoSize = true, ForeColor = Muted, MaximumSize = new Size(420, 0), Margin = new Padding(0, 0, 0, 4) });
        }

        Section("Enemies");
        var enemies = Check("Show enemies with faction and PvP rank", settings.ShowEnemies);
        enemies.CheckedChanged += (_, _) => { settings.ShowEnemies = enemies.Checked; Save(); };
        Full(enemies);
        if (actions.SetFaction is { } setFaction)
        {
            string[] values = ["Auto", "Elyos", "Asmodian"];
            var faction = Combo(["Automatic (own character)", "Elyos", "Asmodian"],
                Math.Max(0, Array.IndexOf(values, actions.GetFaction?.Invoke() ?? settings.OwnFaction)));
            faction.SelectedIndexChanged += (_, _) => setFaction(values[faction.SelectedIndex]);
            Row("Own faction", faction);
        }
        Full(new Label { Text = "Only enemies assigned with certainty. Ranks 19/17/16/15/14 confirmed by screenshots; * = assumed order. " +
                                "When started in the middle of a session, choose your own faction.",
            AutoSize = true, ForeColor = Muted, MaximumSize = new Size(420, 0), Margin = new Padding(0, 0, 0, 4) });

        // ---- overlay look
        Section("Overlay");
        var mode = Combo(OverlayWindow.Modes.Select(m => m.Text), Array.FindIndex(OverlayWindow.Modes, m => m.Value == settings.OverlayMode));
        mode.Width = 200;
        mode.SelectedIndexChanged += (_, _) => { settings.OverlayMode = OverlayWindow.Modes[mode.SelectedIndex].Value; Save(); };
        Row("Display", mode);
        var range = Combo(OverlayWindow.Ranges.Select(r => $"{r} m"), Array.IndexOf(OverlayWindow.Ranges, settings.OverlayRangeM));
        range.SelectedIndexChanged += (_, _) => { settings.OverlayRangeM = OverlayWindow.Ranges[range.SelectedIndex]; Save(); };
        Row("Zoom (also mouse wheel)", range);

        int[] scales = [75, 100, 125, 150];
        var scale = Combo(scales.Select(s => $"{s} %"), Array.IndexOf(scales, settings.OverlayScalePct));
        scale.SelectedIndexChanged += (_, _) => { settings.OverlayScalePct = scales[scale.SelectedIndex]; Save(); };
        Row("Size", scale);

        TrackBar Opacity(string label, int value, Action<int> set)
        {
            var bar = new TrackBar { Minimum = 40, Maximum = 100, TickFrequency = 10, SmallChange = 5, LargeChange = 10, Width = 200,
                Value = Math.Clamp(value, 40, 100), BackColor = Bg };
            var text = new Label { AutoSize = true, ForeColor = Muted, Text = $"{bar.Value} %", Margin = new Padding(6, 8, 0, 0) };
            bar.ValueChanged += (_, _) => { set(bar.Value); text.Text = $"{bar.Value} %"; Save(); };
            Row(label, Flow(bar, text));
            return bar;
        }
        Opacity("Radar opacity", settings.OverlayOpacityPct, v => settings.OverlayOpacityPct = v);
        var listOpacity = Opacity("Name list opacity", settings.OverlayListOpacityPct ?? settings.OverlayOpacityPct,
            v => settings.OverlayListOpacityPct = v);
        listOpacity.Enabled = enemies.Checked; // without enemies there is no list below the radar
        enemies.CheckedChanged += (_, _) => listOpacity.Enabled = enemies.Checked;

        var north = Combo(Norths.Select(n => n.Text), Math.Max(0, Array.FindIndex(Norths, n => n.Value == actions.GetNorth())));
        north.SelectedIndexChanged += (_, _) => actions.SetNorth(Norths[north.SelectedIndex].Value);
        Row("North", north);
        Full(new Label { Text = "If the direction does not match the minimap, change it here (also applies to the arrow).",
            AutoSize = true, ForeColor = Muted, MaximumSize = new Size(420, 0), Margin = new Padding(0, 0, 0, 4) });

        // ---- arrow over the character
        Section("Arrow above the character");
        int[] arrowScales = [75, 100, 125, 150, 200];
        var arrowScale = Combo(arrowScales.Select(s => $"{s} %"), Array.IndexOf(arrowScales, settings.ArrowScalePct));
        arrowScale.SelectedIndexChanged += (_, _) => { settings.ArrowScalePct = arrowScales[arrowScale.SelectedIndex]; Save(); };
        Row("Size", arrowScale);
        Opacity("Arrow opacity", settings.ArrowOpacityPct, v => settings.ArrowOpacityPct = v);
        if (heading is not null)
        {
            var status = new Label { AutoSize = true, ForeColor = Muted, MaximumSize = new Size(420, 0), Margin = new Padding(0, 4, 0, 2),
                Text = heading.Status };
            var poll = new System.Windows.Forms.Timer { Interval = 300 };
            var calibrating = false;
            poll.Tick += (_, _) => { if (!calibrating) status.Text = heading.Status; };
            poll.Start();
            Disposed += (_, _) => poll.Dispose();
            var find = Btn("Find minimap");
            find.Click += async (_, _) =>
            {
                calibrating = true;
                find.Enabled = false;
                status.Text = "Looking for the minimap at the top right …";
                try
                {
                    status.Text = await heading.CalibrateAsync();
                }
                finally
                {
                    find.Enabled = true;
                    await Task.Delay(4_000); // leave the result readable before the live status takes over again
                    calibrating = false;
                }
            };
            var standard = Btn("Default position");
            standard.Click += (_, _) => { heading.ResetCalibration(); status.Text = "Minimap: default position of Aion 2"; };
            var resetArrow = Btn("Reset arrow position");
            resetArrow.Click += (_, _) => resetArrowPosition?.Invoke();
            Full(status);
            Full(Flow(find, standard, resetArrow));
        }
        Full(new Label { Text = "The arrow points to the nearest cube. Where the camera looks is read from the view cone of the minimap " +
                                "at the top right (pixels only, like a screenshot). While this window is open, the arrow can be dragged " +
                                "to the right place with the mouse; otherwise clicks go through it.",
            AutoSize = true, ForeColor = Muted, MaximumSize = new Size(420, 0), Margin = new Padding(0, 4, 0, 4) });

        // ---- visibility
        Section("When is the overlay visible?");
        var focus = Check("Only while Aion 2 is in the foreground", settings.OverlayOnlyWhenGameFocused);
        focus.CheckedChanged += (_, _) => { settings.OverlayOnlyWhenGameFocused = focus.Checked; Save(); };
        Full(focus);
        var menus = Check("Hide in menus (while the mouse pointer is visible)", settings.OverlayHideInMenus);
        menus.CheckedChanged += (_, _) => { settings.OverlayHideInMenus = menus.Checked; Save(); };
        Full(menus);
        var admin = Check("Start with admin rights so Alt is recognised", settings.OverlayAdminRights);
        admin.CheckedChanged += (_, _) => { settings.OverlayAdminRights = admin.Checked; Save(); };
        admin.Enabled = menus.Checked;
        menus.CheckedChanged += (_, _) => admin.Enabled = menus.Checked;
        admin.Margin = new Padding(20, 3, 0, 0);
        Full(admin);
        Full(new Label { Text = "Holding Alt in Aion 2 shows the mouse pointer. The radar can only see that Alt is held with admin rights " +
                                "(Aion 2 runs with them itself); otherwise Alt hides the overlay like a menu. " +
                                "Takes effect at the next start of the Daeva Kit, Windows asks then." +
                                (Elevation.IsElevated ? "" : "\nThe Daeva Kit is running without admin rights right now."),
            AutoSize = true, ForeColor = Muted, MaximumSize = new Size(400, 0), Margin = new Padding(20, 0, 0, 4) });

        // ---- actions
        Section("Other");
        var reset = Btn("Reset position");
        reset.Click += (_, _) => resetPosition();
        var captures = Btn("Open recordings folder");
        captures.Click += (_, _) => actions.OpenCaptures();
        Full(Flow(reset, captures));
        if (actions.SetCaptureKeepDays is { } setKeepDays)
        {
            var days = new List<int> { 0, 3, 7, 14, 30 };
            if (!days.Contains(settings.CaptureKeepDays)) days.Add(settings.CaptureKeepDays); // set by hand in settings.json
            days.Sort((a, b) => (a == 0 ? int.MaxValue : a).CompareTo(b == 0 ? int.MaxValue : b)); // "never" last
            var keep = Combo(days.Select(d => d switch { 0 => "never", 7 => "after 7 days (default)", _ => $"after {d} days" }),
                days.IndexOf(settings.CaptureKeepDays));
            keep.Width = 200;
            keep.SelectedIndexChanged += (_, _) => setKeepDays(days[keep.SelectedIndex]);
            Row("Delete recordings", keep);
            Full(new Label { Text = "Older sessions in the recordings folder (capture and log, 100–700 MB per evening) are deleted when the radar " +
                                    "starts and every 6 hours. The cube database stays.",
                AutoSize = true, ForeColor = Muted, MaximumSize = new Size(420, 0), Margin = new Padding(0, 0, 0, 4) });
        }
        Full(new Label { Text = "While this window is open, the overlay stays visible: drag it with the mouse to move it, " +
                                "mouse wheel over it = zoom.\nHotkeys (Ctrl+Shift): F10 = overlay on/off · F11 = settings open/close · " +
                                "F12 = zoom · Del = hide cube",
            AutoSize = true, ForeColor = Muted, MaximumSize = new Size(420, 0), Margin = new Padding(0, 8, 0, 0) });

        var quit = Btn("Switch the radar off");
        quit.ForeColor = Danger;
        quit.FlatAppearance.BorderColor = Danger;
        quit.Click += (_, _) => { Close(); actions.Quit(); };
        var close = Btn("Close");
        close.Click += (_, _) => Close();
        var bottom = Flow(quit, close);
        bottom.Margin = new Padding(0, 14, 0, 0);
        Full(bottom);

        Controls.Add(grid);
        _content = grid;
    }

    private TableLayoutPanel? _content;

    /// <summary>Taller than the screen (1080p, large DPI): fixed height with a scroll bar instead of buttons off-screen.</summary>
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var area = Screen.FromControl(this).WorkingArea;
        if (_preview || _content is null || Height <= area.Height) return;
        var width = Width + SystemInformation.VerticalScrollBarWidth;
        AutoSize = false;
        _content.Dock = DockStyle.Top;
        AutoScroll = true;
        Size = new Size(width, area.Height);
        Location = new Point(area.Left + (area.Width - Width) / 2, area.Top);
    }

    /// <summary>Renders the window to a PNG without showing it (for checking the layout).</summary>
    public static void SavePng(string path, RadarSettings settings, OverlayActions actions)
    {
        var t = new Thread(() =>
        {
            // Controls are only created when the window is shown: show it far off-screen, without taking the focus.
            using var heading = new MinimapHeading(settings);
            using var form = new SettingsForm(settings, actions, () => { }, () => { }, heading, () => { })
            {
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-30_000, -30_000),
                ShowInTaskbar = false,
                _preview = true,
            };
            form.Show();
            Application.DoEvents();
            using var bmp = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(bmp, new Rectangle(0, 0, form.Width, form.Height));
            bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
    }

    private static CheckBox Check(string text, bool value) =>
        new() { Text = text, Checked = value, AutoSize = true, ForeColor = Fg, Margin = new Padding(0, 3, 0, 3) };

    private static Button Btn(string text)
    {
        var b = new Button { Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Field, ForeColor = Fg, Padding = new Padding(6, 1, 6, 1) };
        b.FlatAppearance.BorderColor = Color.FromArgb(60, 70, 82);
        return b;
    }

    private static ComboBox Combo(IEnumerable<string> items, int selected)
    {
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140, BackColor = Field, ForeColor = Fg, FlatStyle = FlatStyle.Flat };
        c.Items.AddRange(items.Cast<object>().ToArray());
        c.SelectedIndex = Math.Max(0, selected);
        return c;
    }

    private static FlowLayoutPanel Flow(params Control[] controls)
    {
        var f = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Bg, Margin = new Padding(0) };
        foreach (var c in controls)
        {
            c.Margin = new Padding(0, 3, 8, 3);
            f.Controls.Add(c);
        }
        return f;
    }
}
