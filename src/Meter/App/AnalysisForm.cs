using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using CubeRadar.Core.Capture;
using DpsMeter.Meter;

namespace DpsMeter.App;

/// <summary>
/// Raid analysis: strengths and weaknesses of every member over the boss pulls of this session or of recordings (the
/// Raid Announcer's by default), why people died, the progress pull by pull, and the history with the personal bests.
/// Copy as Discord text or save as an HTML page for the group.
/// </summary>
internal sealed class AnalysisForm : Form
{
    private readonly MeterEngine _live;
    private readonly Settings _settings;
    private readonly History _history;
    private MeterEngine _source;
    private string _sourceName = "";
    private RaidReport? _report;
    private readonly AnalysisCanvas _canvas;
    private readonly ComboBox _sourceBox = Combo(220);
    private readonly ComboBox _bossBox = Combo(240);
    private readonly Button _refresh, _copy, _copyDeaths, _html;
    private readonly Label _status = new() { AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(10, 13, 0, 0) };
    private bool _filling;
    private System.Windows.Forms.Timer? _worldwideTimer;

    public AnalysisForm(MeterEngine live, Settings settings, History history)
    {
        _live = live;
        _settings = settings;
        _history = history;
        _source = live;
        Text = L.T("Raid analysis", "Raid-Auswertung") + " – " + L.AppName;
        Icon = TrayApp.AppIcon();
        BackColor = Theme.Back;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9.5f);
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1180, 820);
        MinimumSize = new Size(640, 420);

        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, Height = 46, BackColor = Theme.Header, Padding = new Padding(8, 6, 8, 0), WrapContents = false,
        };
        _refresh = Btn(L.T("Refresh", "Aktualisieren"), (_, _) => Reload());
        _copy = Btn(L.T("Copy for Discord", "Für Discord kopieren"), (_, _) => CopyDiscord(deaths: false));
        _copyDeaths = Btn(L.T("Copy deaths", "Tode kopieren"), (_, _) => CopyDiscord(deaths: true));
        _html = Btn(L.T("Save as HTML", "Als HTML speichern"), (_, _) => SaveHtml());
        _sourceBox.Items.AddRange([L.T("This session", "Diese Sitzung"), L.T("Open recording …", "Mitschnitt öffnen …")]);
        _sourceBox.SelectedIndex = 0;
        _sourceBox.SelectedIndexChanged += (_, _) =>
        {
            if (_filling) return;
            if (_sourceBox.SelectedIndex == 0) UseSource(_live, "");
            else if (_sourceBox.SelectedIndex == _sourceBox.Items.Count - 1) OpenRecording();
        };
        _bossBox.SelectedIndexChanged += (_, _) =>
        {
            if (!_filling) Analyze();
        };
        bar.Controls.AddRange([_sourceBox, _bossBox, _refresh, _copy, _copyDeaths, _html, _status]);
        _canvas = new AnalysisCanvas(this) { Dock = DockStyle.Fill };
        Controls.Add(_canvas);
        Controls.Add(bar);
        Reload();
    }

    public RaidReport? Report => _report;

    public History History => _history;

    public double TextScale => Math.Clamp(_settings.Scale, 0.8, 1.6);

    /// <summary>Opens a tab: 0 members, 1 deaths, 2 group, 3 history, 4 pull by pull (<see cref="AnalysisCanvas.PullsTab"/>).</summary>
    public void ShowTab(int tab)
    {
        _canvas.Tab = tab;
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    /// <summary>A dark drop-down list (drawn by hand: the system one stays white).</summary>
    private static ComboBox Combo(int width)
    {
        var box = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Panel, ForeColor = Theme.Text,
            Width = width, Margin = new Padding(0, 4, 8, 0), DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 22,
        };
        box.DrawItem += (_, e) =>
        {
            var selected = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
            using (var b = new SolidBrush(selected ? Theme.Hover : Theme.Panel)) e.Graphics.FillRectangle(b, e.Bounds);
            if (e.Index >= 0)
                TextRenderer.DrawText(e.Graphics, box.Items[e.Index]?.ToString(), box.Font, Rectangle.Inflate(e.Bounds, -4, 0), Theme.Text,
                    Theme.Left);
        };
        return box;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // dark title bar (Windows 10 2004 and later)
        var on = 1;
        _ = DwmSetWindowAttribute(Handle, 20, ref on, sizeof(int));
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private static Button Btn(string text, EventHandler click)
    {
        var b = new Button
        {
            Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Theme.Panel, ForeColor = Theme.Text,
            Margin = new Padding(0, 2, 8, 0), Padding = new Padding(6, 2, 6, 2), Cursor = Cursors.Hand,
        };
        b.FlatAppearance.BorderColor = Theme.Line;
        b.FlatAppearance.MouseOverBackColor = Theme.Hover;
        b.Click += click;
        return b;
    }

    // ----- source and boss -------------------------------------------------------------------------------------------

    private void UseSource(MeterEngine engine, string name)
    {
        _source = engine;
        _sourceName = name;
        Reload();
    }

    /// <summary>Fills the boss list (all bosses first, then by pulls) and analyses again.</summary>
    private void Reload()
    {
        var bosses = _source.AnalysisBosses();
        var keep = _bossBox.SelectedItem as string;
        _filling = true;
        _bossBox.Items.Clear();
        _bossBox.Items.Add(L.T("All bosses", "Alle Bosse"));
        foreach (var (boss, pulls) in bosses) _bossBox.Items.Add($"{boss} ({pulls})");
        var at = keep is null ? 0 : _bossBox.Items.IndexOf(keep);
        _bossBox.SelectedIndex = at < 0 ? 0 : at;
        _filling = false;
        Analyze();
    }

    private string? SelectedBoss
    {
        get
        {
            if (_bossBox.SelectedIndex <= 0 || _bossBox.SelectedItem is not string text) return null;
            var cut = text.LastIndexOf(" (", StringComparison.Ordinal);
            return cut > 0 ? text[..cut] : text;
        }
    }

    /// <summary>NotMeter boards arrived (or the option changed): the analysis again, a moment later (several come at once).</summary>
    public void WorldwideArrived()
    {
        if (IsDisposed) return;
        _worldwideTimer ??= new System.Windows.Forms.Timer { Interval = 700 };
        _worldwideTimer.Stop();
        _worldwideTimer.Tick -= WorldwideTick;
        _worldwideTimer.Tick += WorldwideTick;
        _worldwideTimer.Start();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _worldwideTimer?.Dispose();
        _worldwideTimer = null;
        base.OnFormClosed(e);
    }

    private void WorldwideTick(object? sender, EventArgs e)
    {
        _worldwideTimer?.Stop();
        if (IsDisposed || _filling) return;
        Analyze(keepScroll: true);
    }

    private void Analyze(bool keepScroll = false)
    {
        _report = _source.AnalysisBosses().Count == 0 ? null
            : _source.Analyze(SelectedBoss, _settings.Worldwide ? NotMeterData.Shared : null);
        _status.Text = _report is null
            ? (_sourceName.Length > 0 ? _sourceName + ": " : "") + L.T("no boss pull of at least 20 s yet", "noch kein Boss-Pull von mindestens 20 s")
            : (_sourceName.Length > 0 ? _sourceName + "  ·  " : "") + L.T($"{Fmt.Pulls(_report.Pulls)}, {_report.Kills} kills",
                $"{Fmt.Pulls(_report.Pulls)}, {_report.Kills} Kills");
        _copy.Enabled = _copyDeaths.Enabled = _html.Enabled = _report is not null;
        if (!keepScroll) _canvas.ResetScroll();
        _canvas.Invalidate();
    }

    private void OpenRecording()
    {
        using var dialog = new OpenFileDialog
        {
            Title = L.T("Recordings to analyse", "Mitschnitte auswerten"), Multiselect = true,
            Filter = L.T("Recordings", "Mitschnitte") + " (*.pcapng;*.pcap)|*.pcapng;*.pcap",
            InitialDirectory = Directory.Exists(AppPaths.AnnouncerRecordings) ? AppPaths.AnnouncerRecordings : "",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            _filling = true;
            _sourceBox.SelectedIndex = _source == _live ? 0 : 1;
            _filling = false;
            return;
        }
        var files = dialog.FileNames;
        var name = files.Length == 1 ? Path.GetFileNameWithoutExtension(files[0]) : L.T($"{files.Length} recordings", $"{files.Length} Mitschnitte");
        _status.Text = L.T("Reading ", "Lese ") + name + " …";
        UseWaitCursor = true;
        var engine = new MeterEngine(_live.Data) { MaxFights = 10_000, MaxBossFights = 10_000, Streamer = _settings.Streamer };
        Task.Run(() =>
        {
            using var pipe = new Pipeline(engine, tickWithPackets: true);
            var any = false;
            foreach (var f in files.Where(f => CaptureFiles.Readable(f, TextWriter.Null)))
            {
                if (any) engine.NewRecording(); // the entities of the last recording would mislead
                any = true;
                CaptureFileSource.ReadAll(f, raw => pipe.OnPacket(raw, "replay"));
            }
            engine.AllFights(end: true);
        }).ContinueWith(t => BeginInvoke(() =>
        {
            UseWaitCursor = false;
            if (t.Exception is { } ex)
            {
                ErrorLog.Write("analysis", ex);
                _status.Text = L.T("Could not read the recording.", "Der Mitschnitt ließ sich nicht lesen.");
                return;
            }
            _filling = true;
            while (_sourceBox.Items.Count > 2) _sourceBox.Items.RemoveAt(1);
            _sourceBox.Items.Insert(1, name);
            _sourceBox.SelectedIndex = 1;
            _filling = false;
            UseSource(engine, name);
        }));
    }

    // ----- export ----------------------------------------------------------------------------------------------------

    /// <summary>The short analysis, or every member's deaths by cause and pull.</summary>
    private void CopyDiscord(bool deaths)
    {
        if (_report is null) return;
        Copy(deaths ? RaidText.Deaths(_report, markdown: true) : RaidText.Format(_report, markdown: true, compact: true), null);
    }

    /// <summary>Puts a text for Discord on the clipboard (<paramref name="what"/>: shown in the status, e.g. a member).</summary>
    public void Copy(string text, string? what)
    {
        try
        {
            Clipboard.SetText(text);
            var messages = (text.Length + 1999) / 2000;
            _status.Text = (what is null ? L.T("Copied for Discord", "Für Discord kopiert") : L.T($"Copied: {what}", $"Kopiert: {what}")) +
                           (messages > 1 ? L.T($" ({text.Length} characters: Discord needs {messages} messages).",
                               $" ({text.Length} Zeichen: Discord braucht {messages} Nachrichten).") : ".");
        }
        catch (System.Runtime.InteropServices.ExternalException) { }
    }

    private void SaveHtml()
    {
        if (_report is null) return;
        using var dialog = new SaveFileDialog
        {
            Title = L.T("Save the raid analysis", "Raid-Auswertung speichern"), Filter = "HTML (*.html)|*.html",
            FileName = $"{L.T("Raid-analysis", "Raid-Auswertung")}_{DateTime.Now:yyyy-MM-dd}.html",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            File.WriteAllText(dialog.FileName, RaidHtml.Page([_report]));
            _status.Text = L.T("Saved: ", "Gespeichert: ") + Path.GetFileName(dialog.FileName);
            TrayApp.Open(dialog.FileName);
        }
        catch (IOException ex)
        {
            _status.Text = ex.Message;
        }
    }
}

/// <summary>The painted part of the analysis window: tabs and their content, scrolled with the mouse wheel.</summary>
internal sealed partial class AnalysisCanvas : Control
{
    private readonly AnalysisForm? _form;
    private RaidReport? _fixedReport;
    private History? _fixedHistory;
    private int _tab;
    private int _scroll;
    private int _contentH;
    private int? _hoverTab;
    private bool _hoverCard;
    /// <summary>The member cards of the deaths tab as last painted (unscrolled), for a click to copy one.</summary>
    private readonly List<(Rectangle R, MemberReport M)> _deathCards = new();
    private float _k = 1;
    private Font _fH = null!, _fBold = null!, _fText = null!, _fSmall = null!;

    public AnalysisCanvas(AnalysisForm? form)
    {
        _form = form;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Back;
        MakeFonts(form?.TextScale ?? 1.0);
    }

    /// <summary>Without a window (preview images): a fixed report and history.</summary>
    public AnalysisCanvas(RaidReport report, History history) : this(null)
    {
        _fixedReport = report;
        _fixedHistory = history;
    }

    private RaidReport? Report => _fixedReport ?? _form?.Report;
    private History? History => _fixedHistory ?? _form?.History;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int Tab
    {
        get => _tab;
        set
        {
            _tab = Math.Clamp(value, 0, PullsTab);
            _scroll = 0;
            Invalidate();
        }
    }

    public void ResetScroll() => _scroll = 0;

    /// <summary>The form copies a text for Discord (null without a window).</summary>
    private void CopyText(string text, string what) => _form?.Copy(text, what);

    private void MakeFonts(double scale)
    {
        _k = (float)(scale * (IsHandleCreated ? DeviceDpi : 96) / 96.0);
        foreach (var f in new[] { _fH, _fBold, _fText, _fSmall }) f?.Dispose();
        _fH = new Font("Segoe UI", 15f * _k, FontStyle.Bold, GraphicsUnit.Pixel);
        _fBold = new Font("Segoe UI", 13f * _k, FontStyle.Bold, GraphicsUnit.Pixel);
        _fText = new Font("Segoe UI", 13f * _k, FontStyle.Regular, GraphicsUnit.Pixel);
        _fSmall = new Font("Segoe UI", 11.5f * _k, FontStyle.Regular, GraphicsUnit.Pixel);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        MakeFonts(_form?.TextScale ?? 1.0);
    }

    private int K(float v) => (int)Math.Round(v * _k);

    /// <summary>The tabs as shown: every pull first, then the summary of all pulls, then the history.</summary>
    private static readonly int[] TabOrder = [PullsTab, 0, 1, 2, 3];

    private static string TabName(int i) => i switch
    {
        PullsTab => L.T("Pull by pull", "Pull für Pull"),
        0 => L.T("Members", "Mitglieder"),
        1 => L.T("Deaths", "Tode"),
        2 => L.T("Group", "Gruppe"),
        _ => L.T("History & bests", "Verlauf & Bestzeiten"),
    };

    private int TabsH => K(36);

    private IEnumerable<(int Tab, Rectangle R)> Tabs()
    {
        var x = K(12);
        foreach (var i in TabOrder)
        {
            var w = TextRenderer.MeasureText(TabName(i), _fBold).Width + K(20);
            yield return (i, new Rectangle(x, 0, w, TabsH));
            x += w + K(4);
            // the summary of all pulls after the pulls
            if (i == PullsTab) x += K(14);
        }
    }

    // ----- painting --------------------------------------------------------------------------------------------------

    protected override void OnPaint(PaintEventArgs e) => Draw(e.Graphics, ClientSize);

    public void Draw(Graphics g, Size size)
    {
        Theme.Setup(g);
        g.Clear(Theme.Back);
        using (var b = new SolidBrush(Theme.Panel)) g.FillRectangle(b, 0, 0, size.Width, TabsH);
        foreach (var (t, r) in Tabs())
        {
            if (t == 0)
            {
                // a thin line between the pulls and the summary of all of them
                using var sep = new Pen(Theme.Line);
                g.DrawLine(sep, r.X - K(9), K(10), r.X - K(9), TabsH - K(10));
            }
            var on = t == _tab;
            Theme.Str(g, TabName(t), on ? _fBold : _fText, r, on || _hoverTab == t ? Theme.Text : Theme.Dim, Theme.Center);
            if (on)
                using (var b = new SolidBrush(Theme.Accent))
                    g.FillRectangle(b, r.Left + K(6), r.Bottom - K(3), r.Width - K(12), K(3));
        }
        var area = new Rectangle(K(14), TabsH + K(12), size.Width - K(28), size.Height - TabsH - K(12));
        var state = g.Save();
        g.SetClip(new Rectangle(0, TabsH, size.Width, size.Height - TabsH));
        g.TranslateTransform(0, -_scroll);
        var bottom = _tab switch
        {
            0 => Members(g, area),
            1 => Deaths(g, area),
            2 => Group(g, area),
            PullsTab => Pulls(g, area),
            _ => HistoryTab(g, area),
        };
        g.Restore(state);
        _contentH = bottom - area.Top + K(20);
        if (_contentH > area.Height)
        {
            var h = Math.Max(K(20), area.Height * area.Height / _contentH);
            var y = area.Top + (area.Height - h) * _scroll / Math.Max(1, _contentH - area.Height);
            using var b = new SolidBrush(Theme.Line);
            g.FillRectangle(b, size.Width - K(6), y, K(4), h);
        }
    }

    private int Empty(Graphics g, Rectangle area, string text)
    {
        Theme.Str(g, text, _fText, new Rectangle(area.X, area.Y + K(30), area.Width, K(40)), Theme.Dim, Theme.Center);
        return area.Y + K(80);
    }

    private const TextFormatFlags Wrap = TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;

    /// <summary>Height of a wrapped text in a width.</summary>
    private int TextH(Graphics g, string text, Font font, int width) =>
        TextRenderer.MeasureText(g, text, font, new Size(width, int.MaxValue), Wrap).Height;

    private static readonly Color Good = Color.FromArgb(120, 210, 140);
    private static readonly Color Bad = Color.FromArgb(240, 140, 100);

    /// <summary>Member cards: name, class and place, the key numbers, then strengths (+) and weaknesses (−) with tips.</summary>
    private int Members(Graphics g, Rectangle area)
    {
        if (Report is not { } r) return Empty(g, area, NoData);
        var y = Head(g, area, r);
        if (r.Members.Any(m => m.Global.Count > 0))
        {
            var legend = L.T("% in colour = the member's best kill against all players worldwide of the class with the same CP " +
                             "(NotMeter: every player's best kill) · grey below 25, green, blue from 50, purple from 75, orange from 95",
                "% in Farbe = bester Kill des Mitglieds gegen alle Spieler weltweit derselben Klasse mit gleicher CP " +
                "(NotMeter: der beste Kill jedes Spielers) · grau unter 25, grün, blau ab 50, lila ab 75, orange ab 95");
            var lh = TextH(g, legend, _fSmall, area.Width);
            TextRenderer.DrawText(g, legend, _fSmall, new Rectangle(area.X, y - K(4), area.Width, lh), Theme.Dim, Wrap);
            y += lh + K(6);
        }
        var columns = Math.Max(1, area.Width / K(440));
        var gap = K(12);
        var cardW = (area.Width - gap * (columns - 1)) / columns;
        var colY = Enumerable.Repeat(y, columns).ToArray();
        foreach (var m in r.Members)
        {
            var col = Array.IndexOf(colY, colY.Min());
            var x = area.X + col * (cardW + gap);
            colY[col] = Card(g, m, new Rectangle(x, colY[col], cardW, 0)) + gap;
        }
        return colY.Max();
    }

    private int Head(Graphics g, Rectangle area, RaidReport r)
    {
        var title = r.Title + (r.Zone.Length > 0 ? "  ·  " + r.Zone : "");
        Theme.Str(g, title, _fH, new Rectangle(area.X, area.Y, area.Width, K(24)), Theme.Text, Theme.Left);
        var line = L.T($"{Fmt.Pulls(r.Pulls)} · {r.Kills} kills", $"{Fmt.Pulls(r.Pulls)} · {r.Kills} Kills") +
                   (r.Kills == 0 && r.Pulls > 0 ? L.T($" · best {Fmt.Pct(r.BestHpLeft)} HP left", $" · bester Versuch {Fmt.Pct(r.BestHpLeft)} HP übrig") : "") +
                   $" · {Fmt.Duration(r.FightMs)} " + L.T("in fights", "im Kampf") +
                   (r.WipeDeaths > 0 ? L.T($" · {r.WipeDeaths} deaths in wipes / group mechanics are not held against anyone",
                       $" · {r.WipeDeaths} Tode in Wipes / durch Gruppen-Mechaniken werden niemandem angerechnet") : "");
        var h = TextH(g, line, _fSmall, area.Width);
        TextRenderer.DrawText(g, line, _fSmall, new Rectangle(area.X, area.Y + K(26), area.Width, h), Theme.Dim, Wrap);
        var y = area.Y + K(26) + h + K(6);
        foreach (var n in r.Notes)
        {
            var nh = TextH(g, "! " + n, _fText, area.Width);
            TextRenderer.DrawText(g, "! " + n, _fText, new Rectangle(area.X, y, area.Width, nh), Theme.Accent, Wrap);
            y += nh + K(2);
        }
        return y + K(10);
    }

    private int Card(Graphics g, MemberReport m, Rectangle r)
    {
        var pad = K(12);
        var inner = r.Width - 2 * pad;
        var lines = new List<(string Text, Font Font, Color Color, int Indent)>();
        foreach (var s in m.Strengths) lines.Add(("+  " + s.Text, _fText, Good, 0));
        foreach (var w in m.Weaknesses)
        {
            lines.Add(("−  " + w.Text, _fText, Bad, 0));
            if (w.Tip is { } tip) lines.Add(("→ " + tip, _fSmall, Theme.Dim, K(16)));
        }
        if (lines.Count == 0) lines.Add((L.T("nothing stands out", "nichts Auffälliges"), _fText, Theme.Dim, 0));
        var stats = Stats(m);
        var statsH = TextH(g, stats, _fSmall, inner);
        var heights = lines.Select(l => TextH(g, l.Text, l.Font, inner - l.Indent)).ToList();
        var height = K(40) + statsH + K(8) + heights.Sum() + lines.Count * K(3) + pad;
        var card = new Rectangle(r.X, r.Y, r.Width, height);
        var color = ClassInfo.Color(m.Class);
        using (var path = Theme.Rounded(card, K(6)))
        using (var b = new SolidBrush(Theme.Panel))
            g.FillPath(b, path);
        using (var b = new SolidBrush(color)) g.FillRectangle(b, card.X, card.Y + K(6), K(4), K(28));
        var x = card.X + pad;
        if (ClassInfo.Icon(m.Class) is not null)
        {
            ClassIcons.Draw(g, m.Class, new Rectangle(x, card.Y + K(8), K(26), K(26)));
            x += K(32);
        }
        var place = m.Participating ? L.T($"#{m.DpsRank}", $"Platz {m.DpsRank}") + $"  ·  {Fmt.Compact(m.Dps)}/s" : "";
        var placeW = TextRenderer.MeasureText(place, _fBold).Width;
        // the best kill against all players worldwide, in the colour of its rank
        var badge = m.Global.Count > 0 ? m.Global[0].Rank.Percent + " %" : "";
        var badgeW = badge.Length > 0 ? TextRenderer.MeasureText(badge, _fBold).Width + K(12) : 0;
        Theme.Str(g, m.Name, _fBold, new Rectangle(x, card.Y + K(6), card.Right - pad - placeW - badgeW - x - K(12), K(30)), color, Theme.Left);
        Theme.Str(g, place, _fBold, new Rectangle(card.Right - pad - placeW, card.Y + K(6), placeW, K(30)), Theme.Text, Theme.Right);
        if (badge.Length > 0)
        {
            var box = new Rectangle(card.Right - pad - placeW - badgeW - K(8), card.Y + K(10), badgeW, K(22));
            var rank = Theme.Rank(m.Global[0].Rank.Percent);
            using (var path = Theme.Rounded(box, K(4)))
            using (var b = new SolidBrush(Theme.Alpha(rank, 60)))
            using (var pen = new Pen(rank))
            {
                g.FillPath(b, path);
                g.DrawPath(pen, path);
            }
            Theme.Str(g, badge, _fBold, box, Theme.Text, Theme.Center);
        }
        var y = card.Y + K(40);
        TextRenderer.DrawText(g, stats, _fSmall, new Rectangle(card.X + pad, y, inner, statsH), Theme.Dim, Wrap);
        y += statsH + K(8);
        for (var i = 0; i < lines.Count; i++)
        {
            var (text, font, c, indent) = lines[i];
            TextRenderer.DrawText(g, text, font, new Rectangle(card.X + pad + indent, y, inner - indent, heights[i]), c, Wrap);
            y += heights[i] + K(3);
        }
        return card.Bottom;
    }

    private static string Stats(MemberReport m)
    {
        var parts = new List<string>
        {
            ClassInfo.Name(m.Class),
            L.T("active", "aktiv") + " " + Fmt.Pct(m.Active),
            L.T($"own deaths {m.Deaths} in {Fmt.Pulls(m.Pulls)}", $"eigene Tode {m.Deaths} in {Fmt.Pulls(m.Pulls)}"),
        };
        if (m.AvoidableHits > 0) parts.Add(L.T("mechanic hits", "Mechanik-Treffer") + " " + m.AvoidableHits);
        parts.Add(L.T("crit", "Krit") + " " + Fmt.Pct(m.Crit));
        if (!double.IsNaN(m.BackReference)) parts.Add(L.T("back", "Rücken") + " " + Fmt.Pct(m.Back));
        if (m.MainBuff is { } buff) parts.Add($"{buff} {Fmt.Pct(m.MainBuffUptime)}");
        if (m.Hps > 0 && m.Class == 17) parts.Add("HPS " + Fmt.Compact(m.Hps));
        if (m.Global.Count > 0)
            parts.Add(L.T("worldwide", "weltweit") + " " + string.Join(", ", m.Global.Select(g =>
                $"{g.Boss} {g.Rank.Percent} % ({g.Rank.CpBand}, {L.T("median", "Median")} {Fmt.Compact(g.Rank.Median)}/s)")) + " · NotMeter");
        return string.Join("  ·  ", parts);
    }

    /// <summary>Every member's deaths by cause, whose fault and in which pulls, then the deaths by cause for the whole raid.</summary>
    private int Deaths(Graphics g, Rectangle area)
    {
        if (Report is not { } r) return Empty(g, area, NoData);
        var y = Head(g, area, r);
        Theme.Str(g, L.T("Deaths per member", "Tode pro Mitglied"), _fBold, new Rectangle(area.X, y, area.Width, K(24)), Theme.Text, Theme.Left);
        y += K(24);
        var legend = L.T("own mistake = a mechanic one can dodge · individual = another attack, still the player's own death · " +
                         "group mechanic and died in a wipe are not counted · click a card to copy it for Discord",
            "eigener Fehler = Mechanik, der man ausweichen kann · individuell = anderer Angriff, trotzdem ein eigener Tod · " +
            "Gruppen-Mechanik und Tod im Wipe zählen nicht · Klick auf eine Karte kopiert sie für Discord");
        var legendH = TextH(g, legend, _fSmall, area.Width);
        TextRenderer.DrawText(g, legend, _fSmall, new Rectangle(area.X, y, area.Width, legendH), Theme.Dim, Wrap);
        y += legendH + K(8);
        // a card per member, in columns
        var columns = Math.Max(1, area.Width / K(540));
        var gap = K(12);
        var cardW = (area.Width - gap * (columns - 1)) / columns;
        var colY = Enumerable.Repeat(y, columns).ToArray();
        _deathCards.Clear();
        foreach (var m in RaidText.Ordered(r))
        {
            var col = Array.IndexOf(colY, colY.Min());
            var top = colY[col];
            var x = area.X + col * (cardW + gap);
            colY[col] = DeathCard(g, m, new Rectangle(x, top, cardW, 0)) + gap;
            _deathCards.Add((new Rectangle(x, top, cardW, colY[col] - gap - top), m));
        }
        y = colY.Max() + K(10);
        Theme.Str(g, L.T("Deaths by cause", "Tode nach Ursache"), _fBold, new Rectangle(area.X, y, area.Width, K(24)), Theme.Text, Theme.Left);
        y += K(28);
        var max = Math.Max(1, r.Causes.Select(c => c.Deaths).DefaultIfEmpty(1).Max());
        var nameW = Math.Min(K(300), area.Width / 3);
        foreach (var c in r.Causes.Take(20))
        {
            var row = new Rectangle(area.X, y, area.Width, K(24));
            using (var b = new SolidBrush(Theme.Alpha(c.Kind == MechanicKind.Group ? Theme.Accent : Theme.Danger, 70)))
                g.FillRectangle(b, row.X, row.Y + K(3), (int)(nameW * c.Deaths / (double)max), row.Height - K(6));
            Theme.Str(g, c.Name, _fText, new Rectangle(row.X + K(6), row.Y, nameW - K(6), row.Height), Theme.Text, Theme.Left);
            var info = $"{c.Deaths}×  ·  " + L.T($"{c.Players} players", $"{c.Players} Spieler") + c.Kind switch
            {
                MechanicKind.Group => L.T("  ·  group mechanic", "  ·  Gruppen-Mechanik"),
                MechanicKind.Avoidable => L.T("  ·  avoidable", "  ·  vermeidbar"),
                MechanicKind.Tank => "  ·  Tank",
                _ => "",
            };
            var infoW = K(250);
            Theme.Str(g, info, _fSmall, new Rectangle(row.X + nameW + K(10), row.Y, infoW, row.Height), Theme.Dim, Theme.Left);
            if (c.Tip is { } tip)
                Theme.Str(g, "→ " + tip, _fSmall, new Rectangle(row.X + nameW + infoW + K(16), row.Y, row.Right - nameW - infoW - K(16), row.Height),
                    Theme.Text, Theme.Left);
            y += row.Height;
        }
        return y;
    }

    private static Color KindColor(DeathKind kind) => kind switch
    {
        DeathKind.Mistake => Bad,
        DeathKind.Individual => Theme.Text,
        DeathKind.Group => Theme.Accent,
        _ => Theme.Dim,
    };

    /// <summary>One member's deaths: "3×  Red orb  group mechanic  pulls 3, 4, 5" per cause.</summary>
    private int DeathCard(Graphics g, MemberReport m, Rectangle r)
    {
        var pad = K(12);
        var inner = r.Width - 2 * pad;
        var countW = K(34);
        var kindW = Math.Max(TextRenderer.MeasureText(DeathLine.Label(DeathKind.Group), _fSmall).Width,
            TextRenderer.MeasureText(DeathLine.Label(DeathKind.Mistake), _fSmall).Width) + K(10);
        var causeW = (int)((inner - countW - kindW) * 0.52);
        var pullsW = inner - countW - kindW - causeW;
        var rows = m.DeathLines.Select(l => Math.Max(K(21), Math.Max(TextH(g, l.Cause, _fText, causeW - K(8)), TextH(g, l.PullsText, _fSmall, pullsW))))
            .ToList();
        var height = K(38) + (rows.Count == 0 ? K(4) : rows.Sum() + K(4)) + K(8);
        var card = new Rectangle(r.X, r.Y, r.Width, height);
        var color = ClassInfo.Color(m.Class);
        using (var path = Theme.Rounded(card, K(6)))
        using (var b = new SolidBrush(Theme.Panel))
            g.FillPath(b, path);
        using (var b = new SolidBrush(color)) g.FillRectangle(b, card.X, card.Y + K(6), K(4), K(24));
        var summary = RaidText.Summary(m);
        var summaryW = TextRenderer.MeasureText(summary, _fText).Width;
        var title = $"{m.Name} – {ClassInfo.Name(m.Class)}";
        Theme.Str(g, title, _fBold, new Rectangle(card.X + pad, card.Y + K(4), inner - summaryW - K(8), K(30)), color, Theme.Left);
        Theme.Str(g, summary, _fText, new Rectangle(card.Right - pad - summaryW, card.Y + K(4), summaryW, K(30)),
            m.Deaths > 0 ? Theme.Text : Good, Theme.Right);
        var y = card.Y + K(38);
        for (var i = 0; i < rows.Count; i++)
        {
            var l = m.DeathLines[i];
            var x = card.X + pad;
            var dim = l.Counts ? Theme.Text : Theme.Dim;
            Theme.Str(g, $"{l.Count}×", _fBold, new Rectangle(x, y, countW - K(6), K(21)), dim, Theme.Right);
            x += countW;
            TextRenderer.DrawText(g, l.Cause, _fText, new Rectangle(x, y + K(1), causeW - K(8), rows[i]), dim, Wrap);
            x += causeW;
            Theme.Str(g, l.KindText, _fSmall, new Rectangle(x, y, kindW, K(21)), KindColor(l.Kind), Theme.Left);
            x += kindW;
            TextRenderer.DrawText(g, l.PullsText, _fSmall, new Rectangle(x, y + K(3), pullsW, rows[i]), Theme.Dim, Wrap);
            y += rows[i];
        }
        return card.Bottom;
    }

    /// <summary>Progress pull by pull (boss HP taken, a kill in green) and every member's damage per second per pull.</summary>
    private int Group(Graphics g, Rectangle area)
    {
        if (Report is not { } r) return Empty(g, area, NoData);
        var y = Head(g, area, r);
        var pulls = r.PullList;
        Theme.Str(g, L.T("Progress per pull (boss HP taken) · click a pull to see it", "Fortschritt pro Pull (Boss-HP geschafft) · Klick zeigt den Pull"), _fBold,
            new Rectangle(area.X, y, area.Width, K(24)), Theme.Text, Theme.Left);
        y += K(28);
        var chart = new Rectangle(area.X, y, area.Width, K(150));
        using (var path = Theme.Rounded(chart, K(6)))
        using (var b = new SolidBrush(Theme.Panel))
            g.FillPath(b, path);
        var inner = Rectangle.Inflate(chart, -K(12), -K(10));
        inner.Height -= K(16);
        var slot = inner.Width / (float)Math.Max(1, pulls.Count);
        var barW = Math.Max(K(3), Math.Min(K(40), slot * 0.7f));
        _bars.Clear();
        for (var i = 0; i < pulls.Count; i++)
        {
            var p = pulls[i];
            _bars.Add((new Rectangle((int)(inner.X + slot * i), chart.Y, (int)Math.Ceiling(slot), chart.Height), i));
            var done = 1 - p.HpLeft;
            var h = (float)(inner.Height * done);
            var x = inner.X + slot * i + (slot - barW) / 2;
            using (var b = new SolidBrush(p.Kill ? Good : Theme.Mix(Theme.Accent, Theme.Danger, 0.3 * (1 - done))))
                g.FillRectangle(b, x, inner.Bottom - h, barW, Math.Max(1, h));
            if (slot >= K(26))
            {
                Theme.Str(g, p.Kill ? "✔" : Fmt.Pct(p.HpLeft).Replace(" ", ""), _fSmall,
                    new Rectangle((int)(x - K(10)), (int)(inner.Bottom - h - K(16)), (int)barW + K(20), K(14)), Theme.Text, Theme.Center);
                Theme.Str(g, p.N.ToString(L.Culture), _fSmall, new Rectangle((int)(x - K(10)), inner.Bottom + K(2), (int)barW + K(20), K(14)),
                    Theme.Dim, Theme.Center);
            }
        }
        y = chart.Bottom + K(22);

        var members = r.Members.Where(m => m.Participating).ToList();
        Theme.Str(g, pulls.Count >= 2 ? L.T("Damage per second per pull (while alive)", "Schaden pro Sekunde je Pull (solange am Leben)")
            : L.T("Damage per second (while alive)", "Schaden pro Sekunde (solange am Leben)"), _fBold,
            new Rectangle(area.X, y, area.Width, K(24)), Theme.Text, Theme.Left);
        y += K(28);
        if (pulls.Count < 2)
        {
            // one pull: a bar per member
            var max = Math.Max(1, members.Select(m => m.Dps).DefaultIfEmpty(1).Max());
            foreach (var m in members)
            {
                var row = new Rectangle(area.X, y, area.Width, K(24));
                using (var b = new SolidBrush(Theme.Alpha(ClassInfo.Color(m.Class), 150)))
                    g.FillRectangle(b, row.X, row.Y + K(3), (int)(row.Width * 0.7 * m.Dps / max), row.Height - K(6));
                Theme.StrShadow(g, m.Name, _fText, new Rectangle(row.X + K(6), row.Y, K(260), row.Height), Theme.Text, Theme.Left);
                Theme.Str(g, Fmt.Compact(m.Dps) + "/s", _fBold, new Rectangle(row.X, row.Y, row.Width - K(6), row.Height), Theme.Text, Theme.Right);
                y += row.Height + K(2);
            }
            return y;
        }
        var lines = new Rectangle(area.X, y, area.Width, K(240));
        using (var path = Theme.Rounded(lines, K(6)))
        using (var b = new SolidBrush(Theme.Panel))
            g.FillPath(b, path);
        var plot = Rectangle.Inflate(lines, -K(12), -K(12));
        plot.Width -= K(50);
        var top = Math.Max(1, pulls.SelectMany(p => p.Dps.Values).DefaultIfEmpty(1).Max());
        float X(int i) => plot.X + plot.Width * i / (float)Math.Max(1, pulls.Count - 1);
        float Y(double v) => plot.Bottom - (float)(plot.Height * v / top);
        using (var grid = new Pen(Theme.Alpha(Theme.Line, 160)))
            for (var q = 1; q <= 4; q++)
            {
                var gy = Y(top * q / 4);
                g.DrawLine(grid, plot.X, gy, plot.Right, gy);
                Theme.Str(g, Fmt.Compact(top * q / 4), _fSmall, new Rectangle(plot.Right + K(6), (int)gy - K(7), K(48), K(14)), Theme.Dim, Theme.Left);
            }
        foreach (var m in members)
        {
            var pts = pulls.Select((p, i) => p.Dps.TryGetValue(m.Name, out var v) && v > 0 ? new PointF(X(i), Y(v)) : (PointF?)null).ToList();
            using var pen = new Pen(ClassInfo.Color(m.Class), Math.Max(1.5f, K(2)));
            using var dot = new SolidBrush(ClassInfo.Color(m.Class));
            for (var i = 0; i < pts.Count; i++)
            {
                if (pts[i] is not { } a) continue;
                g.FillEllipse(dot, a.X - K(2.5f), a.Y - K(2.5f), K(5), K(5));
                if (i + 1 < pts.Count && pts[i + 1] is { } b) g.DrawLine(pen, a, b);
            }
        }
        y = lines.Bottom + K(10);
        // legend
        var lx = area.X;
        foreach (var m in members)
        {
            var w = TextRenderer.MeasureText(m.Name, _fSmall).Width + K(26);
            if (lx + w > area.Right)
            {
                lx = area.X;
                y += K(20);
            }
            using (var b = new SolidBrush(ClassInfo.Color(m.Class))) g.FillRectangle(b, lx, y + K(6), K(12), K(6));
            Theme.Str(g, m.Name, _fSmall, new Rectangle(lx + K(16), y, w, K(18)), Theme.Text, Theme.Left);
            lx += w + K(8);
        }
        return y + K(24);
    }

    /// <summary>Personal bests per boss and dungeon, the last boss fights and runs.</summary>
    private int HistoryTab(Graphics g, Rectangle area)
    {
        if (History is not { } h) return Empty(g, area, "");
        var fights = h.Fights;
        var runs = h.Runs;
        if (fights.Count == 0 && runs.Count == 0)
            return Empty(g, area, L.T("No boss fight recorded yet. Every boss fight from now on lands here.",
                "Noch kein Boss-Kampf gespeichert. Ab jetzt landet hier jeder Boss-Kampf."));
        var y = area.Y;
        Theme.Str(g, L.T("Personal bests", "Bestzeiten"), _fH, new Rectangle(area.X, y, area.Width, K(26)), Theme.Text, Theme.Left);
        y += K(32);
        var cols = new[] { 0.34, 0.16, 0.16, 0.16, 0.18 };
        y = Row(g, area, y, cols, [L.T("Boss", "Boss"), L.T("Best kill", "Bester Kill"), L.T("Kills", "Kills"), L.T("Your best DPS", "Deine beste DPS"), L.T("Date", "Datum")], true);
        foreach (var grp in fights.Where(f => f.Kill).GroupBy(f => f.BossCode).OrderBy(gp => gp.Min(f => f.StartMs)))
        {
            var best = grp.MinBy(f => f.DurationMs)!;
            var dps = h.BestSelfDps(grp.Key);
            y = Row(g, area, y, cols, [best.Boss + (best.ZoneName.Length > 0 ? $"  ({best.ZoneName})" : ""), Fmt.Duration(best.DurationMs),
                grp.Count().ToString(L.Culture), dps > 0 ? Fmt.Compact(dps) + "/s" : "–", Date(best.StartMs)], false);
        }
        foreach (var grp in runs.Where(r => r.Complete).GroupBy(r => r.Zone))
        {
            var best = grp.MinBy(r => r.DurationMs)!;
            y = Row(g, area, y, cols, ["▶ " + best.ZoneName + L.T(" (whole run)", " (ganzer Lauf)"), Fmt.Duration(best.DurationMs),
                grp.Count().ToString(L.Culture), "", Date(best.StartMs)], false);
        }
        y += K(20);
        Theme.Str(g, L.T("Last boss fights", "Letzte Boss-Kämpfe"), _fH, new Rectangle(area.X, y, area.Width, K(26)), Theme.Text, Theme.Left);
        y += K(32);
        var cols2 = new[] { 0.16, 0.32, 0.14, 0.12, 0.13, 0.13 };
        y = Row(g, area, y, cols2, [L.T("When", "Wann"), "Boss", L.T("Result", "Ergebnis"), L.T("Time", "Zeit"), L.T("Party DPS", "Gruppen-DPS"), L.T("Your DPS", "Deine DPS")], true);
        var pbs = fights.Where(f => f.Kill).GroupBy(f => f.BossCode).Select(gp => gp.MinBy(f => f.DurationMs)!).ToHashSet();
        foreach (var f in fights.OrderByDescending(f => f.StartMs).Take(150))
        {
            var seconds = Math.Max(1, f.DurationMs / 1000.0);
            var self = f.Players.FirstOrDefault(p => p.Self);
            y = Row(g, area, y, cols2, [DateTimeOffset.FromUnixTimeMilliseconds(f.StartMs).ToLocalTime().ToString("dd.MM. HH:mm"),
                f.Boss + (f.ZoneName.Length > 0 ? $"  ({f.ZoneName})" : ""), f.Kill ? "✔" + (pbs.Contains(f) ? "  ★ PB" : "") : "✖ " + Fmt.Pct(f.HpLeft),
                Fmt.Duration(f.DurationMs), Fmt.Compact(f.PartyDamage / seconds), self is null ? "–" : Fmt.Compact(self.Damage / seconds)], false,
                f.Kill ? Good : null);
        }
        return y;
    }

    private static string Date(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime().ToString("dd.MM.yyyy");

    private int Row(Graphics g, Rectangle area, int y, double[] widths, string[] cells, bool header, Color? tint = null)
    {
        var h = K(header ? 24 : 22);
        if (header)
            using (var b = new SolidBrush(Theme.Header)) g.FillRectangle(b, area.X, y, area.Width, h);
        var x = area.X;
        for (var i = 0; i < cells.Length; i++)
        {
            var w = (int)(area.Width * widths[i]);
            Theme.Str(g, cells[i], header ? _fSmall : _fText, new Rectangle(x + K(6), y, w - K(10), h),
                header ? Theme.Dim : i == 2 && tint is { } t ? t : Theme.Text, Theme.Left);
            x += w;
        }
        return y + h;
    }

    private static string NoData => L.T(
        "No boss pull of at least 20 s yet. Fight a boss, or open a recording (the Raid Announcer keeps one per raid evening).",
        "Noch kein Boss-Pull von mindestens 20 s. Einen Boss bekämpfen oder einen Mitschnitt öffnen (der Raid-Ansager speichert einen pro Raid-Abend).");

    // ----- input -----------------------------------------------------------------------------------------------------

    /// <summary>The member card of the deaths tab under the mouse.</summary>
    private MemberReport? CardAt(Point p)
    {
        if (_tab != 1 || p.Y < TabsH) return null;
        var at = new Point(p.X, p.Y + _scroll);
        foreach (var (r, m) in _deathCards)
            if (r.Contains(at)) return m;
        return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int? hover = null;
        foreach (var (t, r) in Tabs())
            if (r.Contains(e.Location)) hover = t;
        var card = _form is not null && CardAt(e.Location) is not null || PullClickAt(e.Location) is not null;
        var timeline = PullHover(e.Location);
        if (hover == _hoverTab && card == _hoverCard && !timeline) return;
        var repaint = hover != _hoverTab || timeline;
        _hoverTab = hover;
        _hoverCard = card;
        Cursor = hover is not null || card ? Cursors.Hand : Cursors.Default;
        if (repaint) Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (PullHover(null)) Invalidate();
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Left or Keys.Right or Keys.Home or Keys.End || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_tab != PullsTab || Report is not { } r || r.PullList.Count == 0) return;
        var to = e.KeyCode switch
        {
            Keys.Left => _pull - 1,
            Keys.Right => _pull + 1,
            Keys.Home => 0,
            Keys.End => r.PullList.Count - 1,
            _ => int.MinValue,
        };
        if (to == int.MinValue) return;
        SelectPull(Math.Clamp(to, 0, r.PullList.Count - 1));
        e.Handled = true;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        foreach (var (t, r) in Tabs())
            if (r.Contains(e.Location))
            {
                Tab = t;
                return;
            }
        if (e.Button == MouseButtons.Left && CardAt(e.Location) is { } m)
            _form?.Copy(RaidText.MemberDeaths(m, markdown: true), L.T($"deaths of {m.Name}", $"Tode von {m.Name}"));
        else if (e.Button == MouseButtons.Left) PullClick(e.Location);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        var visible = ClientSize.Height - TabsH - K(12);
        _scroll = Math.Clamp(_scroll - Math.Sign(e.Delta) * K(60), 0, Math.Max(0, _contentH - visible));
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        Focus(); // the wheel goes to the focused control
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            foreach (var f in new[] { _fH, _fBold, _fText, _fSmall }) f?.Dispose();
        base.Dispose(disposing);
    }
}
