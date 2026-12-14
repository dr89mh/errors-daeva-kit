using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using CubeRadar.Core.Protocol;
using DpsMeter.Meter;

namespace DpsMeter.App;

/// <summary>
/// Details of one player in one fight: summary tiles, the amount per second as a chart, and a table sortable by any
/// column: every skill (amount, share, per second, hits, crit, back, perfect, double, multi, average, max, misses), or in
/// the buff tabs every buff and debuff the player gave or had (kind, uptime, applications, damage while it was up).
/// Updates live while the fight runs; ◀ ▶ step through the players of the fight.
/// </summary>
internal sealed class DetailForm : Form
{
    private sealed record Column(string Title, int Width, int Priority, Func<IDetailRow, string> Text, Func<IDetailRow, double> Key,
        bool Left = false)
    {
        /// <summary>The main number of the table: drawn bold.</summary>
        public bool Main { get; init; }

        /// <summary>Text colour per row (null: normal).</summary>
        public Func<IDetailRow, Color?>? Tint { get; init; }
    }

    /// <summary>A column over skill rows.</summary>
    private static Column S(string title, int width, int priority, Func<SkillRow, string> text, Func<SkillRow, double> key) =>
        new(title, width, priority, r => text((SkillRow)r), r => key((SkillRow)r));

    /// <summary>A column over buff rows.</summary>
    private static Column E(string title, int width, int priority, Func<EffectRow, string> text, Func<EffectRow, double> key) =>
        new(title, width, priority, r => text((EffectRow)r), r => key((EffectRow)r));

    private static bool IsBuffMode(Mode m) => m is Mode.Buffs or Mode.BuffsReceived or Mode.Debuffs;

    /// <summary>The table kind of a tab: skills, buffs, casts or death lines (the sorting starts over between kinds).</summary>
    private static int TableKind(Mode m) => m switch
    {
        Mode.Buffs or Mode.BuffsReceived or Mode.Debuffs => 1,
        Mode.Rotation => 2,
        Mode.Deaths => 3,
        _ => 0,
    };

    private IReadOnlyList<IDetailRow> TableRows => _view is null ? [] : _view.Mode switch
    {
        Mode.Buffs or Mode.BuffsReceived or Mode.Debuffs => _view.Effects,
        Mode.Rotation => _view.CastRows,
        Mode.Deaths => _view.RecapRows,
        _ => _view.Skills,
    };

    /// <summary>A column over cast rows.</summary>
    private static Column R(string title, int width, int priority, Func<CastRow, string> text, Func<CastRow, double> key) =>
        new(title, width, priority, r => text((CastRow)r), r => key((CastRow)r));

    /// <summary>A column over death recap rows.</summary>
    private static Column D(string title, int width, int priority, Func<RecapRow, string> text) =>
        new(title, width, priority, r => text((RecapRow)r), r => 0);

    private readonly MeterEngine _engine;
    private readonly Settings _settings;
    private readonly SkillIcons? _icons;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 500 };
    private DetailView? _view;

    /// <summary>All players worldwide (NotMeter): a finished kill shows the player's rank in the head.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public IDpsBenchmarks? Worldwide { get; set; }
    private int _fightId;
    private uint _entity;
    private string? _name;
    private Mode _mode;
    private int _sortColumn = 1;
    private bool _sortAscending;
    private int _scroll;
    private string? _hover;
    private Point? _pressAt;
    private string? _pressOn;
    private float _k = 1;
    private Font _fName = null!, _fText = null!, _fBold = null!, _fSmall = null!, _fTile = null!, _fIcon = null!;

    public DetailForm(MeterEngine engine, Settings settings, SkillIcons? icons = null)
    {
        _engine = engine;
        _settings = settings;
        _icons = icons;
        if (icons is not null)
            icons.IconReady += () =>
            {
                if (IsHandleCreated && Visible) BeginInvoke(Invalidate);
            };
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Back;
        Text = L.T("Details", "Details");
        MinimumSize = new Size(420, 260);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw, true);
        Size = new Size(Math.Max(420, settings.DetailW), Math.Max(260, settings.DetailH));
        Opacity = Math.Clamp(settings.Opacity, 30, 100) / 100.0;
        MakeFonts();
        _timer.Tick += (_, _) => Reload();
    }

    /// <summary>Opens (or switches) the window to a player.</summary>
    public void ShowFor(int fightId, uint entity, string name, Mode mode, Form near)
    {
        if (_entity != entity || _fightId != fightId) _scroll = 0;
        _fightId = fightId;
        _entity = entity;
        _name = name;
        SetMode(mode);
        if (!Visible)
        {
            var area = Screen.FromControl(near).WorkingArea;
            var r = new Rectangle(_settings.DetailX, _settings.DetailY, Width, Height);
            if (_settings.DetailX < 0 || !Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(r)))
            {
                var x = near.Left - Width - 8;
                if (x < area.Left) x = Math.Min(near.Right + 8, area.Right - Width);
                r = new Rectangle(x, Math.Clamp(near.Top, area.Top, Math.Max(area.Top, area.Bottom - Height)), Width, Height);
            }
            Bounds = r;
            Show();
        }
        Reload();
        _timer.Start();
    }

    /// <summary>Loads a player without showing the window (preview images).</summary>
    public void ShowForPreview(int fightId, uint entity, string name, Mode mode)
    {
        _fightId = fightId;
        _entity = entity;
        _name = name;
        SetMode(mode);
        _scroll = 0;
        Reload();
    }

    public void SaveBounds()
    {
        if (WindowState != FormWindowState.Normal || !Visible) return;
        _settings.DetailX = Left;
        _settings.DetailY = Top;
        _settings.DetailW = Width;
        _settings.DetailH = Height;
    }

    public void ApplySettings()
    {
        Opacity = Math.Clamp(_settings.Opacity, 30, 100) / 100.0;
        MakeFonts();
        Reload();
    }

    private void Reload()
    {
        _view = _engine.Detail(_fightId, _entity, _name, _mode);
        if (_view is not null)
        {
            _entity = _view.Entity;
            _name = _view.Name;
        }
        Invalidate();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible) _timer.Stop();
    }

    private void MakeFonts()
    {
        _k = (float)(Math.Clamp(_settings.Scale, 0.7, 2.0) * DeviceDpi / 96.0);
        foreach (var f in new[] { _fName, _fText, _fBold, _fSmall, _fTile, _fIcon }) f?.Dispose();
        _fName = new Font("Segoe UI", 17f * _k, FontStyle.Bold, GraphicsUnit.Pixel);
        _fText = new Font("Segoe UI", 12.5f * _k, FontStyle.Regular, GraphicsUnit.Pixel);
        _fBold = new Font("Segoe UI", 12.5f * _k, FontStyle.Bold, GraphicsUnit.Pixel);
        _fSmall = new Font("Segoe UI", 11f * _k, FontStyle.Regular, GraphicsUnit.Pixel);
        _fTile = new Font("Segoe UI", 15f * _k, FontStyle.Bold, GraphicsUnit.Pixel);
        _fIcon = new Font(Theme.IconFont, 11f * _k, FontStyle.Regular, GraphicsUnit.Pixel);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Theme.WS_EX_TOOLWINDOW | Theme.WS_EX_TOPMOST | Theme.WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        MakeFonts();
        Invalidate();
    }

    // ----- columns ---------------------------------------------------------------------------------------------------

    private static string Rate(SkillRow s, int n) => s.Hits == 0 ? "–" : (n * 100.0 / s.Hits).ToString("0", L.Culture) + " %";

    private static string Count(int n) => n == 0 ? "–" : n.ToString("#,0", L.Culture);

    public static string KindName(EffectKind k) => k switch
    {
        EffectKind.Self => L.T("Self", "Selbst"),
        EffectKind.Party => L.T("Party", "Gruppe"),
        EffectKind.Debuff => "Debuff",
        _ => L.T("Enemy", "Gegner"),
    };

    /// <summary>Party buffs green, debuffs on enemies orange, enemy debuffs red, own buffs plain.</summary>
    private static Color? KindColor(EffectKind k) => k switch
    {
        EffectKind.Party => Color.FromArgb(120, 210, 140),
        EffectKind.Debuff => Color.FromArgb(240, 170, 90),
        EffectKind.Enemy => Color.FromArgb(235, 110, 110),
        _ => null,
    };

    private static string Uptime(EffectRow e) => double.IsNaN(e.Uptime) ? "–" : Fmt.Pct(e.Uptime);

    private List<Column> Columns()
    {
        var common = _mode switch
        {
            Mode.Buffs or Mode.BuffsReceived or Mode.Debuffs => BuffColumns(),
            Mode.Rotation => RotationColumns(),
            Mode.Deaths => DeathColumns(),
            _ => SkillColumns(),
        };
        // drop the least important columns until the rest fits
        var width = ClientSize.Width - 2 * K(10);
        var minName = K(150);
        for (var p = 5; p >= 1 && common.Sum(c => K(c.Width)) + minName > width; p--) common.RemoveAll(c => c.Priority == p);
        return common;
    }

    /// <summary>Given: kind, targets, uptime, applications, party damage while up and its share. Received: who it came
    /// from, uptime, applications, own damage while up and its share of the own damage.</summary>
    private List<Column> BuffColumns()
    {
        var given = _mode is Mode.Buffs or Mode.Debuffs;
        var cols = new List<Column>
        {
            new(_mode == Mode.Debuffs ? L.T("Debuff on the boss", "Debuff auf dem Boss")
                : given ? L.T("Buff / debuff given", "Gegebener Buff / Debuff") : L.T("Buff / debuff on the player", "Buff / Debuff auf dem Spieler"),
                0, 0, r => r.Name, r => 0, Left: true),
        };
        // the debuffs tab has only debuffs
        if (_mode != Mode.Debuffs)
            cols.Add(E(L.T("Kind", "Art"), 66, 1, e => KindName(e.Kind), e => (int)e.Kind) with { Tint = r => KindColor(((EffectRow)r).Kind) });
        if (given) cols.Add(E(L.T("Targets", "Ziele"), 52, 3, e => Count(e.Targets), e => e.Targets));
        else cols.Add(new(L.T("From", "Von"), 120, 2, r => ((EffectRow)r).From ?? "", r => 0, Left: true));
        // debuffs: the uptime is the main number
        var debuffs = _mode == Mode.Debuffs;
        cols.Add(E("Uptime", debuffs ? 92 : 66, 0, Uptime, e => double.IsNaN(e.Uptime) ? -1 : e.Uptime) with { Main = debuffs });
        cols.Add(E(L.T("Applied", "Angewandt"), 86, 2, e => Count(e.Applications), e => e.Applications));
        // debuffs: their own damage over time (what they add on top of it the game does not say)
        if (debuffs) cols.Add(E(L.T("DoT damage", "DoT-Schaden"), 100, 1, e => e.DotDamage > 0 ? Fmt.Full(e.DotDamage) : "–", e => e.DotDamage));
        cols.Add(E(DamageWhileUp, 184, 0, e => Fmt.Full(e.DamageUnder), e => e.DamageUnder) with { Main = !debuffs });
        cols.Add(E(L.T("Share", "Anteil"), 60, 0, e => Fmt.Pct(e.Share), e => e.Share));
        return cols;
    }

    /// <summary>Rotation: every skill by casts, how often per minute, the average time between two casts, the first
    /// cast and the damage of the skill.</summary>
    private static List<Column> RotationColumns() =>
    [
        new(L.T("Skill", "Fähigkeit"), 0, 0, r => r.Name, r => 0, Left: true),
        R(L.T("Casts", "Einsätze"), 90, 0, c => Count(c.Casts), c => c.Casts) with { Main = true },
        R(L.T("Share", "Anteil"), 60, 1, c => Fmt.Pct(c.Share), c => c.Share),
        R(L.T("per min", "pro Min."), 66, 1, c => c.PerMinute.ToString("0.0", L.Culture), c => c.PerMinute),
        R(L.T("Ø gap", "Ø Abstand"), 76, 2, c => double.IsNaN(c.AvgGapS) ? "–" : c.AvgGapS.ToString("0.0", L.Culture) + " s",
            c => double.IsNaN(c.AvgGapS) ? double.MaxValue : c.AvgGapS),
        R(L.T("First", "Erster"), 60, 3, c => Fmt.Duration(c.FirstMs), c => c.FirstMs),
        R(L.T("Damage", "Schaden"), 96, 2, c => c.Damage == 0 ? "–" : Fmt.Full(c.Damage), c => c.Damage),
    ];

    /// <summary>Death recap: a header line per death, then the hits and heals before it, oldest first.</summary>
    private static List<Column> DeathColumns() =>
    [
        new(L.T("What happened", "Was passiert ist"), 0, 0, r => r.Name, r => 0, Left: true),
        D(L.T("Time", "Zeit"), 62, 1, r => r.Header ? "" : "−" + (r.BeforeMs / 1000.0).ToString("0.0", L.Culture) + " s"),
        new(L.T("From", "Von"), 150, 2, r => ((RecapRow)r).Source, r => 0, Left: true),
        D(L.T("Amount", "Betrag"), 92, 0, r => r.Header ? Fmt.Full(r.Amount) : (r.Heal ? "+" : "−") + Fmt.Full(r.Amount))
            with { Main = true, Tint = r => ((RecapRow)r) is { Header: false, Heal: true } ? Color.FromArgb(120, 210, 140) : null },
        D(L.T("HP after", "HP danach"), 92, 1, r => r.Header ? (r.MaxHp > 0 ? "max " + Fmt.Compact(r.MaxHp) : "")
            : r.Hp >= 0 ? Fmt.Full(r.Hp) : "?"),
    ];

    private List<Column> SkillColumns()
    {
        var name = new Column(L.T("Skill", "Fähigkeit"), 0, 0, s => s.Name, s => 0, Left: true);
        var common = new List<Column>
        {
            name,
            S(ModeAmount(_mode), 96, 0, s => Fmt.Full(s.Total), s => s.Total) with { Main = true },
            S(L.T("Share", "Anteil"), 60, 0, s => Fmt.Pct(s.Share), s => s.Share),
            S(_mode == Mode.Healing ? "HPS" : _mode == Mode.Damage ? "DPS" : L.T("per s", "pro s"), 66, 1,
                s => Fmt.Compact(s.PerSec), s => s.PerSec),
            S(L.T("Hits", "Treffer"), 58, 1, s => Count(s.Hits), s => s.Hits),
            S(L.T("Crit", "Krit"), 52, 2, s => Rate(s, s.Crits), s => s.Rate(s.Crits)),
        };
        if (_mode == Mode.Damage)
        {
            common.Add(S(L.T("Back", "Rücken"), 58, 3, s => Rate(s, s.Back), s => s.Rate(s.Back)));
            common.Add(S(L.T("Perfect", "Perfekt"), 58, 4, s => Rate(s, s.Perfect), s => s.Rate(s.Perfect)));
            common.Add(S(L.T("Double", "Wucht"), 54, 4, s => Rate(s, s.Double), s => s.Rate(s.Double)));
            common.Add(S(L.T("Multi", "Mehrf."), 54, 5, s => Rate(s, s.Multi), s => s.Rate(s.Multi)));
        }
        if (_mode == Mode.Taken)
        {
            common.Add(S(L.T("Block", "Block"), 54, 3, s => Rate(s, s.Blocks), s => s.Rate(s.Blocks)));
            common.Add(S(L.T("Parry", "Parade"), 56, 3, s => Rate(s, s.Parries), s => s.Rate(s.Parries)));
        }
        common.Add(S("Ø", 70, 2, s => s.Hits == 0 ? "–" : Fmt.Compact(s.Avg), s => s.Avg));
        common.Add(S("Max", 78, 2, s => s.Max == 0 ? "–" : Fmt.Full(s.Max), s => s.Max));
        if (_mode != Mode.Healing)
            common.Add(S(_mode == Mode.Taken ? L.T("Evaded", "Ausgew.") : L.T("Missed", "Verfehlt"), 58, 5,
                s => Count(s.Misses), s => s.Misses));
        return common;
    }

    private static string ModeAmount(Mode m) => m switch
    {
        Mode.Damage => L.T("Damage", "Schaden"),
        Mode.Healing => L.T("Healing", "Heilung"),
        Mode.Buffs => L.T("Party dmg under buffs", "Gruppenschaden unter Buffs"),
        Mode.BuffsReceived => L.T("Damage", "Schaden"),
        Mode.Debuffs => L.T("Uptime on the boss", "Uptime am Boss"),
        _ => L.T("Taken", "Erlitten"),
    };

    // ----- layout ----------------------------------------------------------------------------------------------------

    private int K(float v) => (int)Math.Round(v * _k);
    private int HeaderH => K(46);
    private int TilesH => K(50);
    private int TabsH => K(26);
    private int ChartH => Math.Clamp(ClientSize.Height / (_mode == Mode.Rotation ? 3 : 5), K(60), K(_mode == Mode.Rotation ? 190 : 110));
    private int TableTop => HeaderH + TilesH + TabsH + ChartH + K(12);
    private bool ShowIcons => _icons is { Enabled: true };

    /// <summary>A bit taller with icons, so they are big enough to recognise.</summary>
    private int RowH => K(ShowIcons ? 26 : 22);
    private int VisibleRows => Math.Max(1, (ClientSize.Height - TableTop - RowH - K(8)) / RowH);

    private IEnumerable<(string Id, Rectangle R, string Glyph)> Buttons()
    {
        var w = K(30);
        var x = ClientSize.Width - w;
        yield return ("close", new Rectangle(x, 0, w, HeaderH), Theme.IconClose);
        x -= w;
        yield return ("next", new Rectangle(x, 0, w, HeaderH), Theme.IconNext);
        x -= w;
        yield return ("prev", new Rectangle(x, 0, w, HeaderH), Theme.IconPrev);
    }

    private static readonly Mode[] DetailModes =
        [Mode.Damage, Mode.Rotation, Mode.Buffs, Mode.Debuffs, Mode.BuffsReceived, Mode.Healing, Mode.Taken, Mode.Deaths];

    private IEnumerable<(Mode Mode, Rectangle R)> Tabs()
    {
        var x = K(10);
        var y = HeaderH + TilesH;
        foreach (var m in DetailModes)
        {
            var w = TextRenderer.MeasureText(MeterForm.ModeName(m), _fText).Width + K(12);
            yield return (m, new Rectangle(x, y, w, TabsH));
            x += w + K(4);
        }
    }

    private List<(Column Col, Rectangle R)> ColumnRects(List<Column> cols)
    {
        var list = new List<(Column, Rectangle)>();
        var left = K(10);
        var right = ClientSize.Width - K(10);
        var fixedW = cols.Where(c => c.Width > 0).Sum(c => K(c.Width));
        var nameW = Math.Max(K(80), right - left - fixedW);
        var x = left;
        foreach (var c in cols)
        {
            var w = c.Width == 0 ? nameW : K(c.Width);
            list.Add((c, new Rectangle(x, TableTop, w, RowH)));
            x += w;
        }
        return list;
    }

    /// <summary>Switches the tab; between skills and buffs the sorting goes back to the amount (skills: their total,
    /// buffs: the damage while they were up).</summary>
    private void SetMode(Mode mode)
    {
        // the debuffs tab sorts by uptime, the other buff tabs by the damage while up
        var reset = TableKind(mode) != TableKind(_mode) || (mode == Mode.Debuffs) != (_mode == Mode.Debuffs);
        _mode = mode;
        if (!reset) return;
        // debuffs: by their uptime on the boss
        _sortColumn = mode == Mode.Debuffs ? Math.Max(1, Columns().FindIndex(c => c.Title == "Uptime"))
            : IsBuffMode(mode) ? Math.Max(1, Columns().FindIndex(c => c.Title == DamageWhileUp)) : 1;
        _sortAscending = false;
    }

    private string DamageWhileUp => _mode is Mode.Buffs or Mode.Debuffs
        ? L.T("Party dmg while up", "Gruppenschaden dabei")
        : L.T("Own dmg while up", "Eigener Schaden dabei");

    private List<IDetailRow> SortedRows(List<Column> cols)
    {
        var skills = TableRows.ToList();
        if (_mode == Mode.Deaths) return skills; // in the order of the fight
        if (_sortColumn <= 0 || _sortColumn >= cols.Count)
            skills.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCulture) * (_sortAscending ? 1 : -1));
        else
        {
            var key = cols[_sortColumn].Key;
            skills.Sort((a, b) => key(a).CompareTo(key(b)) * (_sortAscending ? 1 : -1));
        }
        return skills;
    }

    // ----- painting --------------------------------------------------------------------------------------------------

    protected override void OnPaint(PaintEventArgs e) => Draw(e.Graphics);

    /// <summary>Paints the whole window (also used for the preview images).</summary>
    public void Draw(Graphics g)
    {
        Theme.Setup(g);
        g.Clear(Theme.Back);
        PaintHeader(g);
        if (_view is null)
        {
            Theme.Str(g, L.T("This player has nothing in this fight.", "Dieser Spieler hat in diesem Kampf nichts."), _fText,
                new Rectangle(0, HeaderH, ClientSize.Width, K(80)), Theme.Dim, Theme.Center);
        }
        else
        {
            PaintTiles(g, _view);
            PaintTabs(g);
            PaintChart(g, _view);
            PaintTable(g, _view);
        }
        using var border = new Pen(Theme.Line);
        g.DrawRectangle(border, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }

    private void PaintHeader(Graphics g)
    {
        using (var b = new SolidBrush(Theme.Header)) g.FillRectangle(b, 0, 0, ClientSize.Width, HeaderH);
        var v = _view;
        var color = ClassInfo.Color(v?.Class ?? 0);
        using (var b = new SolidBrush(color)) g.FillRectangle(b, 0, 0, Math.Max(3, K(4)), HeaderH);
        var x = K(14);
        if (ClassInfo.Icon(v?.Class ?? 0) is not null)
        {
            var iconH = K(28);
            ClassIcons.Draw(g, v!.Class, new Rectangle(x - K(2), (HeaderH - iconH) / 2, iconH, iconH));
            x += iconH + K(6);
        }
        var buttonsLeft = ClientSize.Width - 3 * K(30);
        var name = v?.Name ?? _name ?? "";
        var nameW = Math.Min(TextRenderer.MeasureText(name, _fName).Width, buttonsLeft - x - K(40));
        Theme.Str(g, name, _fName, new Rectangle(x, 0, nameW, HeaderH), color, Theme.Left);
        x += nameW + K(10);
        if (v is not null)
        {
            var parts = new List<string> { ClassInfo.Name(v.Class) };
            if (v.Power > 0) parts.Add("CP " + Fmt.Power(v.Power));
            if (v.Mode == Mode.Damage && Worldwide is { } world && v.Fight is { Active: false, BossCode: > 0, BossBar.Dead: true } kill &&
                world.Board(kill.BossCode, v.Class, v.Power)?.Rank(v.PerSec) is { } rank)
                parts.Add(L.T($"worldwide {rank.Percent} % ({rank.CpBand}, median {Fmt.Compact(rank.Median)}/s)",
                    $"weltweit {rank.Percent} % ({rank.CpBand}, Median {Fmt.Compact(rank.Median)}/s)"));
            if (!_settings.Streamer && Servers.Name(v.Server) is { } server) parts.Add(server);
            parts.Add(v.Fight.Title);
            if (v.Fight.Zone.Length > 0) parts.Add(v.Fight.Zone);
            parts.Add(Fmt.Duration(v.Fight.DurationMs) + (v.Fight.Active ? L.T(" (running)", " (läuft)") : ""));
            Theme.Str(g, string.Join("  ·  ", parts), _fText, new Rectangle(x, 0, Math.Max(10, buttonsLeft - x - K(6)), HeaderH),
                Theme.Dim, Theme.Left);
        }
        foreach (var (id, r, glyph) in Buttons())
        {
            if (_hover == id)
                using (var b = new SolidBrush(id == "close" ? Theme.Alpha(Theme.Danger, 160) : Theme.Hover)) g.FillRectangle(b, r);
            Theme.Str(g, glyph, _fIcon, r, _hover == id ? Theme.Text : Theme.Dim, Theme.Center);
        }
    }

    /// <summary>Buff tabs: what the player's buffs covered, and how many buffs and debuffs there were.</summary>
    private static List<(string Caption, string Value)> BuffTiles(DetailView v)
    {
        string Avg(IEnumerable<EffectRow> rows)
        {
            var list = rows.Where(e => !double.IsNaN(e.Uptime)).ToList();
            return list.Count == 0 ? "–" : Fmt.Pct(list.Average(e => e.Uptime));
        }
        if (v.Mode == Mode.Debuffs)
            return
            [
                (L.T("Uptime on the boss", "Uptime am Boss"), Fmt.Pct(v.Share)),
                ("Debuffs", v.Effects.Count.ToString(L.Culture)),
                (L.T("Ø uptime", "Ø Uptime"), Avg(v.Effects)),
                (L.T("Applied", "Angewandt"), Fmt.Full(v.Effects.Sum(e => e.Applications))),
                (L.T("DoT damage", "DoT-Schaden"), Fmt.Compact(v.Effects.Sum(e => e.DotDamage))),
                (L.T("DoT share of own dmg", "DoT-Anteil eig. Schaden"),
                    v.Damage > 0 ? Fmt.Pct(v.Effects.Sum(e => e.DotDamage) / (double)v.Damage) : "–"),
            ];
        if (v.Mode == Mode.Buffs)
        {
            var party = v.Effects.Where(e => e.Kind == EffectKind.Party).ToList();
            var debuffs = v.Effects.Where(e => e.Kind == EffectKind.Debuff).ToList();
            return
            [
                (L.T("Dmg under buffs", "Unter Buffs"), Fmt.Compact(v.Support)),
                (L.T("Party share", "Anteil Gruppe"), Fmt.Pct(v.Share)),
                (L.T("Party buffs", "Gruppen-Buffs"), party.Count.ToString(L.Culture)),
                (L.T("Ø uptime party", "Ø Uptime Gruppe"), Avg(party)),
                ("Debuffs", debuffs.Count.ToString(L.Culture)),
                (L.T("Ø uptime debuffs", "Ø Uptime Debuffs"), Avg(debuffs)),
                (L.T("Applied", "Angewandt"), Fmt.Full(v.Effects.Sum(e => e.Applications))),
            ];
        }
        return
        [
            (L.T("Damage", "Schaden"), Fmt.Compact(v.Damage)),
            (L.T("Under others' buffs", "Unter fremden Buffs"), Fmt.Pct(v.Share)),
            (L.T("Buffs from others", "Buffs von anderen"), v.Effects.Count(e => e.Kind == EffectKind.Party).ToString(L.Culture)),
            (L.T("Own buffs", "Eigene Buffs"), v.Effects.Count(e => e.Kind == EffectKind.Self).ToString(L.Culture)),
            (L.T("Enemy debuffs", "Gegner-Debuffs"), v.Effects.Count(e => e.Kind == EffectKind.Enemy).ToString(L.Culture)),
            (L.T("Deaths", "Tode"), v.Deaths.ToString(L.Culture)),
        ];
    }

    /// <summary>Rotation: casts, casts per minute, the active time (seconds with a cast), skills used, first cast.</summary>
    private static List<(string Caption, string Value)> RotationTiles(DetailView v)
    {
        var seconds = Math.Max(1, (int)Math.Ceiling(v.Fight.DurationMs / 1000.0));
        var active = new bool[seconds];
        foreach (var c in v.Casts)
            for (var s = c.Ms / 1000; s <= c.Ms / 1000 + 1 && s < seconds; s++) active[s] = true;
        return
        [
            (L.T("Casts", "Einsätze"), Fmt.Full(v.Casts.Count)),
            (L.T("Per minute", "Pro Minute"), (v.Casts.Count / (seconds / 60.0)).ToString("0", L.Culture)),
            (L.T("Active time", "Aktivzeit"), v.Casts.Count == 0 ? "–" : Fmt.Pct(active.Count(a => a) / (double)seconds)),
            (L.T("Skills used", "Skills genutzt"), v.CastRows.Count.ToString(L.Culture)),
            (L.T("First cast", "Erster Einsatz"), v.Casts.Count == 0 ? "–" : Fmt.Duration(v.Casts[0].Ms)),
            ("DPS", Fmt.Compact(v.Damage / Math.Max(1.0, v.Fight.DurationMs / 1000.0))),
            (L.T("Deaths", "Tode"), v.Deaths.ToString(L.Culture)),
        ];
    }

    /// <summary>Deaths: how many, how many to mechanics one can dodge, the most common cause.</summary>
    private static List<(string Caption, string Value)> DeathTiles(DetailView v)
    {
        var top = v.DeathList.GroupBy(d => d.SkillName).OrderByDescending(g => g.Count()).FirstOrDefault();
        return
        [
            (L.T("Deaths", "Tode"), v.DeathList.Count.ToString(L.Culture)),
            (L.T("Avoidable", "Vermeidbar"), v.DeathList.Count(d => d.Avoidable).ToString(L.Culture)),
            (L.T("Most common cause", "Häufigste Ursache"), top is null ? "–" : top.Key + (top.Count() > 1 ? $" ({top.Count()}×)" : "")),
            (L.T("Damage taken", "Schaden erlitten"), Fmt.Compact(v.Taken)),
        ];
    }

    private void PaintTiles(Graphics g, DetailView v)
    {
        var s = v.Sum;
        var tiles = IsBuffMode(v.Mode) ? BuffTiles(v) : v.Mode == Mode.Rotation ? RotationTiles(v) : v.Mode == Mode.Deaths ? DeathTiles(v)
            : new List<(string Caption, string Value)>
        {
            (ModeAmount(v.Mode), Fmt.Compact(v.Total)),
            (v.Mode == Mode.Healing ? "HPS" : v.Mode == Mode.Damage ? "DPS" : L.T("Per second", "Pro Sekunde"), Fmt.Compact(v.PerSec)),
            (L.T("Share", "Anteil"), Fmt.Pct(v.Share)),
            (L.T("Hits", "Treffer"), Fmt.Full(s.Hits)),
            (L.T("Crit", "Krit"), Rate(s, s.Crits)),
        };
        if (TableKind(v.Mode) != 0) { }
        else if (v.Mode == Mode.Damage)
        {
            tiles.Add((L.T("Back", "Rücken"), Rate(s, s.Back)));
            tiles.Add((L.T("Perfect", "Perfekt"), Rate(s, s.Perfect)));
            tiles.Add((L.T("Double", "Wucht"), Rate(s, s.Double)));
            tiles.Add((L.T("Multi hit", "Mehrfach"), Rate(s, s.Multi)));
        }
        if (v.Mode == Mode.Taken)
        {
            tiles.Add((L.T("Block", "Block"), Rate(s, s.Blocks)));
            tiles.Add((L.T("Parry", "Parade"), Rate(s, s.Parries)));
        }
        if (TableKind(v.Mode) == 0)
        {
            tiles.Add((L.T("Max hit", "Max. Treffer"), s.Max == 0 ? "–" : Fmt.Full(s.Max)));
            tiles.Add((L.T("Deaths", "Tode"), v.Deaths.ToString(L.Culture)));
        }
        var left = K(10);
        var width = ClientSize.Width - 2 * left;
        var n = tiles.Count;
        // narrow window: fewer tiles
        while (n > 4 && width / n < K(78)) n--;
        var tw = width / n;
        for (var i = 0; i < n; i++)
        {
            var r = new Rectangle(left + i * tw, HeaderH + K(6), tw - K(4), TilesH - K(8));
            using (var path = Theme.Rounded(r, K(4)))
            using (var b = new SolidBrush(Theme.Panel))
                g.FillPath(b, path);
            Theme.Str(g, tiles[i].Caption, _fSmall, new Rectangle(r.X + K(8), r.Y + K(3), r.Width - K(10), K(16)), Theme.Dim, Theme.Left);
            Theme.Str(g, tiles[i].Value, _fTile, new Rectangle(r.X + K(8), r.Y + K(18), r.Width - K(10), r.Height - K(19)),
                i == 0 ? ClassInfo.Color(v.Class) : Theme.Text, Theme.Left);
        }
    }

    private void PaintTabs(Graphics g)
    {
        foreach (var (m, r) in Tabs())
        {
            var on = m == _mode;
            Theme.Str(g, MeterForm.ModeName(m), on ? _fBold : _fText, r, on || _hover == "tab" + (int)m ? Theme.Text : Theme.Dim,
                Theme.Center);
            if (on)
                using (var b = new SolidBrush(Theme.Accent))
                    g.FillRectangle(b, r.Left + K(4), r.Bottom - Math.Max(2, K(2)), r.Width - K(8), Math.Max(2, K(2)));
        }
        if (_view is { } v && _view.Ranking.Count > 1)
        {
            var place = v.Ranking.ToList().FindIndex(r => r.Entity == v.Entity) + 1;
            var text = place > 0
                ? L.T($"Place {place} of {v.Ranking.Count}", $"Platz {place} von {v.Ranking.Count}")
                : "";
            var y = HeaderH + TilesH;
            Theme.Str(g, text, _fSmall, new Rectangle(0, y, ClientSize.Width - K(12), TabsH), Theme.Dim, Theme.Right);
        }
    }

    private void PaintChart(Graphics g, DetailView v)
    {
        var area = new Rectangle(K(10), HeaderH + TilesH + TabsH + K(4), ClientSize.Width - K(20), ChartH);
        using (var path = Theme.Rounded(area, K(4)))
        using (var b = new SolidBrush(Theme.Panel))
            g.FillPath(b, path);
        if (v.Mode == Mode.Rotation)
        {
            PaintRotation(g, v, area);
            return;
        }
        var series = v.Series;
        if (series.Length < 2) return;
        // 5-second moving average, like the in-game graph it smooths single big hits
        var smooth = new double[series.Length];
        double sum = 0;
        for (var i = 0; i < series.Length; i++)
        {
            sum += series[i];
            if (i >= 5) sum -= series[i - 5];
            smooth[i] = sum / Math.Min(i + 1, 5);
        }
        // debuffs: the uptime in percent, up to 100 %
        var uptime = v.Mode == Mode.Debuffs;
        string Value(double x) => uptime ? x.ToString("0", L.Culture) + " %" : Fmt.Compact(x);
        var max = uptime ? 100 : Math.Max(1, smooth.Max());
        var inner = Rectangle.Inflate(area, -K(8), -K(8));
        inner.Width -= K(46);
        float X(int i) => inner.Left + inner.Width * i / (float)(series.Length - 1);
        float Y(double val) => inner.Bottom - (float)(inner.Height * val / max);
        var pts = new List<PointF> { new(X(0), inner.Bottom) };
        for (var i = 0; i < smooth.Length; i++) pts.Add(new PointF(X(i), Y(smooth[i])));
        pts.Add(new PointF(X(series.Length - 1), inner.Bottom));
        var color = ClassInfo.Color(v.Class);
        using (var fill = new LinearGradientBrush(new Rectangle(inner.Left, inner.Top - 1, inner.Width, inner.Height + 2),
                   Theme.Alpha(color, 150), Theme.Alpha(color, 20), LinearGradientMode.Vertical))
            g.FillPolygon(fill, pts.ToArray());
        using (var line = new Pen(color, Math.Max(1.5f, K(2))))
            g.DrawLines(line, pts.Skip(1).Take(smooth.Length).ToArray());
        // average line and labels
        var avgY = Y(v.PerSec);
        using (var dash = new Pen(Theme.Alpha(Theme.Text, 120), 1) { DashStyle = DashStyle.Dash })
            g.DrawLine(dash, inner.Left, avgY, inner.Right, avgY);
        var labelX = inner.Right + K(6);
        // the top label only where the average's label leaves room for it
        if (avgY - inner.Top >= K(14))
            Theme.Str(g, Value(max), _fSmall, new Rectangle(labelX, inner.Top - K(6), K(48), K(14)), Theme.Dim, Theme.Left);
        Theme.Str(g, "Ø " + Value(v.PerSec), _fSmall, new Rectangle(labelX, (int)avgY - K(7), K(48), K(14)), Theme.Text,
            Theme.Left);
        Theme.Str(g, "0:00", _fSmall, new Rectangle(inner.Left, inner.Bottom - K(14), K(40), K(14)), Theme.Faint, Theme.Left);
        Theme.Str(g, Fmt.Duration(v.Fight.DurationMs), _fSmall, new Rectangle(inner.Right - K(50), inner.Bottom - K(14), K(50), K(14)),
            Theme.Faint, Theme.Right);
        PaintDeathMarks(g, v, inner);
    }

    /// <summary>A red line with a cross where the player died.</summary>
    private void PaintDeathMarks(Graphics g, DetailView v, Rectangle inner)
    {
        if (v.DeathMarks.Count == 0) return;
        var length = Math.Max(1, v.Fight.DurationMs);
        using var pen = new Pen(Theme.Alpha(Theme.Danger, 200), Math.Max(1, K(1.5f)));
        foreach (var ms in v.DeathMarks)
        {
            var x = inner.Left + (float)(inner.Width * Math.Clamp(ms / (double)length, 0, 1));
            g.DrawLine(pen, x, inner.Top, x, inner.Bottom);
            Theme.Str(g, "✖", _fSmall, new Rectangle((int)x - K(8), inner.Top - K(4), K(16), K(14)), Theme.Danger, Theme.Center);
        }
    }

    /// <summary>The rotation strip: one lane per skill (the most used ones; the one under the mouse always), every cast
    /// a mark at its time. Regular marks are a steady rotation, gaps are pauses, a red line is a death.</summary>
    private void PaintRotation(Graphics g, DetailView v, Rectangle area)
    {
        var inner = Rectangle.Inflate(area, -K(8), -K(6));
        inner.Height -= K(12);
        var length = Math.Max(1000, v.Fight.DurationMs);
        if (v.Casts.Count == 0)
        {
            Theme.Str(g, L.T("No skill uses seen for this player.", "Für diesen Spieler wurden keine Skill-Einsätze gesehen."), _fText,
                area, Theme.Dim, Theme.Center);
            return;
        }
        // the skill of the row under the mouse
        uint? lit = null;
        if (_hover is { } h && h.StartsWith("skill") && int.TryParse(h[5..], out var n))
        {
            var rows = SortedRows(Columns());
            if (_scroll + n < rows.Count) lit = rows[_scroll + n].Code;
        }
        var laneH = Math.Max(K(12), K(16));
        var lanes = Math.Max(1, inner.Height / laneH);
        var shown = v.CastRows.Take(lanes).Select(r => r.Code).ToList();
        if (lit is { } l && !shown.Contains(l) && v.CastRows.Any(r => r.Code == l)) shown[^1] = l;
        var iconW = laneH - K(2);
        var track = new Rectangle(inner.Left + iconW + K(6), inner.Top, inner.Width - iconW - K(6), lanes * laneH);
        var color = ClassInfo.Color(v.Class);
        // a minute grid
        using (var grid = new Pen(Theme.Alpha(Theme.Line, 140)))
            for (var m = 60_000L; m < length; m += 60_000)
            {
                var gx = track.Left + (float)(track.Width * m / (double)length);
                g.DrawLine(grid, gx, track.Top, gx, inner.Bottom);
                Theme.Str(g, Fmt.Duration(m), _fSmall, new Rectangle((int)gx - K(20), inner.Bottom, K(40), K(14)), Theme.Faint, Theme.Center);
            }
        for (var i = 0; i < shown.Count; i++)
        {
            var code = shown[i];
            var y = track.Top + i * laneH;
            var on = lit == code;
            if (on)
                using (var b = new SolidBrush(Theme.Hover)) g.FillRectangle(b, inner.Left, y, inner.Width, laneH);
            var icon = new Rectangle(inner.Left, y + K(1), iconW, iconW);
            if (ShowIcons && _icons!.Get(code) is { } img) PaintIcon(g, img, icon, false);
            else
                using (var b = new SolidBrush(Theme.Alpha(color, 160))) g.FillRectangle(b, icon);
            var tint = on ? Theme.Accent : lit is null ? color : Theme.Alpha(color, 110);
            using var mark = new SolidBrush(tint);
            var w = Math.Max(2, K(2.5f));
            foreach (var c in v.Casts)
            {
                if (Meter.Skills.Family(c.Skill) != code) continue;
                var x = track.Left + (float)((track.Width - w) * Math.Clamp(c.Ms / (double)length, 0, 1));
                g.FillRectangle(mark, x, y + K(2), w, laneH - K(4));
            }
        }
        Theme.Str(g, "0:00", _fSmall, new Rectangle(track.Left, inner.Bottom, K(40), K(14)), Theme.Faint, Theme.Left);
        Theme.Str(g, Fmt.Duration(length), _fSmall, new Rectangle(track.Right - K(50), inner.Bottom, K(50), K(14)), Theme.Faint, Theme.Right);
        PaintDeathMarks(g, v, track);
    }

    private void PaintTable(Graphics g, DetailView v)
    {
        var cols = Columns();
        var rects = ColumnRects(cols);
        var head = new Rectangle(K(10), TableTop, ClientSize.Width - K(20), RowH);
        using (var b = new SolidBrush(Theme.Header)) g.FillRectangle(b, head);
        for (var i = 0; i < rects.Count; i++)
        {
            var (c, r) = rects[i];
            var sorted = i == _sortColumn && _mode != Mode.Deaths;
            var title = c.Title + (sorted ? _sortAscending ? " ▲" : " ▼" : "");
            var pad = new Rectangle(r.X + K(6), r.Y, r.Width - K(12), r.Height);
            Theme.Str(g, title, sorted ? _fBold : _fSmall, pad,
                sorted || _hover == "col" + i ? Theme.Text : Theme.Dim, c.Left ? Theme.Left : Theme.Right);
        }
        var skills = SortedRows(cols);
        _scroll = Math.Clamp(_scroll, 0, Math.Max(0, skills.Count - VisibleRows));
        var color = ClassInfo.Color(v.Class);
        // debuffs: the bars are the uptime itself (a full bar is all the time)
        double BarOf(IDetailRow r) => _mode == Mode.Debuffs ? r is EffectRow { Uptime: var u } && !double.IsNaN(u) ? u : 0 : r.Share;
        var maxShare = _mode == Mode.Debuffs ? 1 : skills.Count == 0 ? 1 : Math.Max(0.0001, skills.Max(s => s.Share));
        // enemy skills (damage taken) have no icons: then no empty tiles either
        var icons = ShowIcons && skills.Any(s => _icons!.IconName(s.Code) is not null);
        for (var n = 0; n < VisibleRows && _scroll + n < skills.Count; n++)
        {
            var s = skills[_scroll + n];
            var y = TableTop + RowH * (n + 1);
            var row = new Rectangle(head.X, y, head.Width, RowH);
            var deathHead = s is RecapRow { Header: true };
            if (deathHead)
                using (var b = new SolidBrush(Theme.Alpha(Theme.Danger, 60))) g.FillRectangle(b, row);
            else if (_hover == "skill" + n)
                using (var b = new SolidBrush(Theme.Hover)) g.FillRectangle(b, row);
            else if (n % 2 == 1)
                using (var b = new SolidBrush(Theme.Alpha(Theme.Panel, 140))) g.FillRectangle(b, row);
            // skill icon, then the share bar under the skill name
            var nameRect = rects[0].R;
            var textX = nameRect.X;
            if (icons)
            {
                var size = RowH - K(4);
                PaintIcon(g, _icons!.Get(s.Code), new Rectangle(nameRect.X + K(3), y + K(2), size, size), s.Periodic);
                textX += size + K(5);
            }
            var barW = (int)((nameRect.Right - textX - K(8)) * (BarOf(s) / maxShare));
            using (var b = new SolidBrush(Theme.Alpha(color, 70)))
                g.FillRectangle(b, textX + K(2), y + K(3), Math.Max(K(2), barW), RowH - K(6));
            for (var i = 0; i < rects.Count; i++)
            {
                var (c, r) = rects[i];
                var pad = i == 0
                    ? new Rectangle(textX + K(6), y, r.Right - textX - K(12), RowH)
                    : new Rectangle(r.X + K(6), y, r.Width - K(12), RowH);
                var font = c.Main || deathHead ? _fBold : _fText;
                var fg = c.Tint?.Invoke(s) ?? (deathHead ? Theme.Text : i == 0 && s.Periodic ? Theme.Mix(Theme.Text, color, 0.35) : Theme.Text);
                Theme.Str(g, c.Text(s), font, pad, fg, c.Left ? Theme.Left : Theme.Right);
            }
        }
        if (skills.Count > VisibleRows)
        {
            var area = new Rectangle(0, TableTop + RowH, 0, VisibleRows * RowH);
            var h = Math.Max(K(14), area.Height * VisibleRows / skills.Count);
            var y = area.Top + (area.Height - h) * _scroll / Math.Max(1, skills.Count - VisibleRows);
            using var b = new SolidBrush(Theme.Line);
            g.FillRectangle(b, ClientSize.Width - K(6), y, K(3), h);
        }
        if (skills.Count == 0)
            Theme.Str(g, v.Mode switch
                {
                    Mode.Buffs or Mode.BuffsReceived => L.T("No buffs or debuffs in this tab.", "Keine Buffs oder Debuffs in diesem Reiter."),
                    Mode.Debuffs => L.T("No debuffs of this player on the boss.", "Keine Debuffs dieses Spielers auf dem Boss."),
                    Mode.Deaths => L.T("No deaths in this fight.", "Kein Tod in diesem Kampf."),
                    Mode.Rotation => L.T("No skill uses seen.", "Keine Skill-Einsätze gesehen."),
                    _ => L.T("No skills in this tab.", "Keine Fähigkeiten in diesem Reiter."),
                }, _fText,
                new Rectangle(0, TableTop + RowH, ClientSize.Width, RowH * 2), Theme.Dim, Theme.Center);
    }

    /// <summary>A skill icon with rounded corners and a thin frame; an empty tile while it loads or for enemy skills.
    /// Damage-over-time rows show the icon a little dimmed.</summary>
    private void PaintIcon(Graphics g, Image? icon, Rectangle r, bool periodic)
    {
        using var path = Theme.Rounded(r, K(4));
        if (icon is null)
        {
            using var b = new SolidBrush(Theme.Header);
            g.FillPath(b, path);
        }
        else
        {
            var state = g.Save();
            g.SetClip(path);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(icon, r);
            if (periodic)
                using (var dim = new SolidBrush(Color.FromArgb(90, Theme.Back)))
                    g.FillRectangle(dim, r);
            g.Restore(state);
        }
        using var pen = new Pen(Theme.Alpha(Color.Black, 150), 1f);
        g.DrawPath(pen, path);
    }

    // ----- input -----------------------------------------------------------------------------------------------------

    private string? HitTest(Point p)
    {
        foreach (var (id, r, _) in Buttons())
            if (r.Contains(p)) return id;
        if (p.Y < HeaderH) return "header";
        foreach (var (m, r) in Tabs())
            if (r.Contains(p)) return "tab" + (int)m;
        if (_view is null) return null;
        var rects = ColumnRects(Columns());
        for (var i = 0; i < rects.Count; i++)
            if (rects[i].R.Contains(p)) return "col" + i;
        if (p.Y > TableTop + RowH)
        {
            var n = (p.Y - TableTop - RowH) / RowH;
            if (n < VisibleRows && _scroll + n < TableRows.Count) return "skill" + n;
        }
        return null;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Theme.WM_NCHITTEST)
        {
            var p = PointToClient(new Point((short)(m.LParam.ToInt64() & 0xFFFF), (short)((m.LParam.ToInt64() >> 16) & 0xFFFF)));
            var edge = Theme.Edge(p, ClientSize, Math.Max(5, K(6)));
            if (edge != Theme.HTCLIENT)
            {
                m.Result = edge;
                return;
            }
        }
        base.WndProc(ref m);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_pressAt is { } at && _pressOn == "header" && (Math.Abs(e.X - at.X) > 3 || Math.Abs(e.Y - at.Y) > 3))
        {
            _pressAt = null;
            ReleaseCapture();
            SendMessage(Handle, 0xA1, 2, 0);
            return;
        }
        var hover = HitTest(e.Location);
        if (hover == _hover) return;
        _hover = hover;
        Cursor = hover is not null && hover != "header" && !hover.StartsWith("skill") ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = null;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        _pressAt = e.Location;
        _pressOn = HitTest(e.Location);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || _pressAt is null) return;
        _pressAt = null;
        var on = HitTest(e.Location);
        if (on != _pressOn) return;
        switch (on)
        {
            case "close":
                SaveBounds();
                Hide();
                break;
            case "prev":
            case "next":
                Step(on == "next" ? 1 : -1);
                break;
            case { } t when t.StartsWith("tab"):
                SetMode((Mode)int.Parse(t[3..]));
                _scroll = 0;
                Reload();
                break;
            case { } c when c.StartsWith("col"):
                var i = int.Parse(c[3..]);
                if (i == _sortColumn) _sortAscending = !_sortAscending;
                else
                {
                    _sortColumn = i;
                    _sortAscending = i == 0;
                }
                Invalidate();
                break;
        }
    }

    private void Step(int direction)
    {
        if (_view is null) return;
        var ranking = _view.Ranking.Where(r => r.Entity != 0).ToList();
        if (ranking.Count == 0) return;
        var at = ranking.FindIndex(r => r.Entity == _view.Entity);
        var next = ranking[((at < 0 ? 0 : at) + direction + ranking.Count) % ranking.Count];
        _entity = next.Entity;
        _name = next.Name;
        _scroll = 0;
        Reload();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        _scroll = Math.Max(0, _scroll - Math.Sign(e.Delta) * 3);
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            foreach (var f in new[] { _fName, _fText, _fBold, _fSmall, _fTile, _fIcon }) f?.Dispose();
        }
        base.Dispose(disposing);
    }

    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);
}
