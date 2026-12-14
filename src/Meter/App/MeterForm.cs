using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using CubeRadar.Core.Protocol;
using DpsMeter.Meter;

namespace DpsMeter.App;

/// <summary>
/// The meter overlay: fight title with timer (click: choose a fight), in boss fights a bar with the boss HP and the time to
/// kill, tabs damage / buffs / healing / taken, one bar per player (click: details). Borderless, always on top, never takes the focus from the game; drag by the header, resize at
/// the edges. Locked = fixed in place (no moving or resizing, everything else still works); click-through = clicks go
/// through to the game.
/// </summary>
internal sealed class MeterForm : Form
{
    private readonly MeterEngine _engine;
    private readonly Settings _settings;
    private readonly Func<string?> _status;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 250 };
    private FightView? _view;
    private Font _fTitle = null!, _fText = null!, _fBold = null!, _fSmall = null!, _fIcon = null!, _fPower = null!;
    private float _k = 1;
    private int _scroll;
    private string? _hover;
    private Point? _pressAt;
    private string? _pressOn;

    public MeterForm(MeterEngine engine, Settings settings, Func<string?> status)
    {
        _engine = engine;
        _settings = settings;
        _status = status;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Back;
        Text = L.AppName;
        MinimumSize = new Size(200, 110);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw, true);
        Bounds = InitialBounds();
        Opacity = Math.Clamp(settings.Opacity, 30, 100) / 100.0;
        MakeFonts();
        _timer.Tick += (_, _) => Refresh(force: false);
        _timer.Start();
    }

    /// <summary>The fight on display: <see cref="MeterEngine.Follow"/>, <see cref="MeterEngine.Total"/> or a fight id.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int FightId { get; set; } = MeterEngine.Follow;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Mode Mode { get; set; } = Mode.Damage;

    /// <summary>Settings / main menu (built by the tray app).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public ContextMenuStrip? MainMenu { get; set; }

    public event Action<int, RowView, Mode>? RowClicked;
    /// <summary>The lock button in the header was clicked.</summary>
    public event Action? LockClicked;

    /// <summary>Personal bests from the history: fastest kill of a boss (by NPC code), fastest complete run (by zone).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<uint, long?>? BestKill { get; set; }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<uint, long?>? BestRun { get; set; }

    /// <summary>Best DPS of a DPS test by length in seconds and class.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<int, int, double?>? TestBest { get; set; }

    /// <summary>All players worldwide (NotMeter): after a kill every row shows its rank among the class at its CP.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public IDpsBenchmarks? Worldwide { get; set; }

    /// <summary>The rank of a row among all players worldwide: damage tab of a finished boss kill only.</summary>
    public DpsRank? RankOf(RowView row) =>
        Mode == Mode.Damage && Worldwide is { } world && _view?.Info is { Active: false, BossCode: > 0, BossBar.Dead: true } info &&
        row.Entity != 0 && row.PerSec > 0
            ? world.Board(info.BossCode, row.Class, row.Power)?.Rank(row.PerSec)
            : null;

    /// <summary>The DPS test that just set a new best (shown as such).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int NewBestFight { get; set; }

    private int _armed;

    private RunView? _run;

    /// <summary>The view on display (for copying a summary).</summary>
    public FightView? CurrentView => _view;

    private Rectangle InitialBounds()
    {
        var w = Math.Max(200, _settings.MeterW);
        var h = Math.Max(110, _settings.MeterH);
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        var r = new Rectangle(_settings.MeterX, _settings.MeterY, w, h);
        if (_settings.MeterX < 0 || !Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(r)))
            r = new Rectangle(area.Right - w - 24, area.Top + area.Height / 4, w, h);
        return r;
    }

    /// <summary>The right edge of the main screen, a quarter down.</summary>
    public Point Home()
    {
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        return new Point(area.Right - Width - 24, area.Top + area.Height / 4);
    }

    public void SaveBounds()
    {
        if (WindowState != FormWindowState.Normal) return;
        _settings.MeterX = Left;
        _settings.MeterY = Top;
        _settings.MeterW = Width;
        _settings.MeterH = Height;
    }

    public void ApplySettings()
    {
        Opacity = Math.Clamp(_settings.Opacity, 30, 100) / 100.0;
        MakeFonts();
        ApplyLock();
        Refresh(force: true);
    }

    public void ApplyLock()
    {
        if (IsHandleCreated) Theme.ClickThrough(Handle, _settings.ClickThrough);
        Invalidate();
    }

    private void MakeFonts()
    {
        _k = (float)(Math.Clamp(_settings.Scale, 0.7, 2.0) * DeviceDpi / 96.0);
        foreach (var f in new[] { _fTitle, _fText, _fBold, _fSmall, _fIcon, _fPower }) f?.Dispose();
        _fTitle = new Font("Segoe UI", 12.5f * _k, FontStyle.Bold, GraphicsUnit.Pixel);
        _fText = new Font("Segoe UI", 12.5f * _k, FontStyle.Regular, GraphicsUnit.Pixel);
        _fBold = new Font("Segoe UI", 12.5f * _k, FontStyle.Bold, GraphicsUnit.Pixel);
        _fSmall = new Font("Segoe UI", 11f * _k, FontStyle.Regular, GraphicsUnit.Pixel);
        _fIcon = new Font(Theme.IconFont, 11f * _k, FontStyle.Regular, GraphicsUnit.Pixel);
        _fPower = new Font("Segoe UI Semibold", 10.5f * _k, FontStyle.Regular, GraphicsUnit.Pixel);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Theme.WS_EX_TOOLWINDOW | Theme.WS_EX_TOPMOST | Theme.WS_EX_NOACTIVATE | Theme.WS_EX_LAYERED;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyLock();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        MakeFonts();
        Invalidate();
    }

    public void Refresh(bool force)
    {
        if (!Visible && !force) return;
        _view = _engine.View(FightId, Mode);
        _armed = _engine.TestArmed;
        if (FightId > 0 && _view is null) FightId = MeterEngine.Follow; // fight dropped by a reset
        _run = FightId == MeterEngine.Follow ? _engine.CurrentRun() : null;
        Invalidate();
    }

    // ----- layout ----------------------------------------------------------------------------------------------------

    private int K(float v) => (int)Math.Round(v * _k);

    private int HeaderH => K(28);
    private int TabsH => K(22);
    /// <summary>DPS test bar: waiting for the first hit, the countdown, or the result.</summary>
    private bool ShowTest => _armed > 0 || _view?.Info.TestSeconds > 0;
    private bool ShowBoss => !ShowTest && _settings.BossBar && _view?.Info.BossBar is not null;
    /// <summary>In a dungeon or raid between the bosses: the run bar instead of the boss bar.</summary>
    private bool ShowRun => _settings.BossBar && !ShowBoss && _run is not null && _view?.Info.Active != true;
    private int BossH => ShowTest || ShowBoss || ShowRun ? K(20) : 0;
    /// <summary>Kill bar under the boss bar: a boss with a known enrage timer.</summary>
    private bool ShowKill => ShowBoss && _settings.EnrageBar && _view?.Info.BossBar?.EnrageSeconds is > 0;
    private int KillH => ShowKill ? K(20) : 0;
    private int TabsTop => HeaderH + BossH + KillH;
    private int RowH => K(22);
    private int RowGap => Math.Max(1, K(2));

    private IEnumerable<(string Id, Rectangle R, string Glyph)> Buttons()
    {
        var w = K(26);
        var x = ClientSize.Width - w;
        yield return ("close", new Rectangle(x, 0, w, HeaderH), Theme.IconClose);
        x -= w;
        yield return ("lock", new Rectangle(x, 0, w, HeaderH), _settings.Locked ? Theme.IconLock : Theme.IconUnlock);
        x -= w;
        yield return ("reset", new Rectangle(x, 0, w, HeaderH), Theme.IconReset);
        x -= w;
        yield return ("menu", new Rectangle(x, 0, w, HeaderH), Theme.IconMenu);
    }

    private Rectangle TitleRect => new(0, 0, ClientSize.Width - 4 * K(26), HeaderH);

    private IEnumerable<(Mode Mode, Rectangle R)> Tabs()
    {
        var x = K(6);
        foreach (var m in MeterModes)
        {
            var w = TextRenderer.MeasureText(ModeName(m), _fSmall).Width + K(6);
            yield return (m, new Rectangle(x, TabsTop, w, TabsH));
            x += w + K(2);
        }
    }

    private Rectangle RowsArea => new(0, TabsTop + TabsH + K(3), ClientSize.Width, ClientSize.Height - TabsTop - TabsH - K(6));

    private int VisibleRows => Math.Max(1, (RowsArea.Height + RowGap) / (RowH + RowGap));

    private Rectangle RowRect(int index) =>
        new(K(4), RowsArea.Top + (index - _scroll) * (RowH + RowGap), ClientSize.Width - K(8), RowH);

    /// <summary>The tabs of the meter, in this order.</summary>
    public static readonly Mode[] MeterModes = [Mode.Damage, Mode.Buffs, Mode.Debuffs, Mode.Healing, Mode.Taken];

    public static string ModeName(Mode m) => m switch
    {
        Mode.Damage => L.T("Damage", "Schaden"),
        Mode.Healing => L.T("Healing", "Heilung"),
        Mode.Buffs => "Buffs",
        Mode.Debuffs => "Debuffs",
        Mode.BuffsReceived => L.T("Buffs received", "Buffs erhalten"),
        Mode.Rotation => "Rotation",
        Mode.Deaths => L.T("Deaths", "Tode"),
        _ => L.T("Taken", "Erlitten"),
    };

    // ----- painting --------------------------------------------------------------------------------------------------

    protected override void OnPaint(PaintEventArgs e) => Draw(e.Graphics);

    /// <summary>Paints the whole window (also used for the preview images).</summary>
    public void Draw(Graphics g)
    {
        Theme.Setup(g);
        g.Clear(Theme.Back);
        PaintHeader(g);
        if (ShowTest) PaintTest(g);
        else if (ShowBoss) PaintBoss(g, _view!.Info.BossBar!);
        else if (ShowRun) PaintRun(g, _run!);
        if (ShowKill) PaintKill(g, _view!.Info.BossBar!);
        PaintTabs(g);
        PaintRows(g);
        using var border = new Pen(Theme.Line);
        g.DrawRectangle(border, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }

    private void PaintHeader(Graphics g)
    {
        using (var b = new SolidBrush(Theme.Header)) g.FillRectangle(b, 0, 0, ClientSize.Width, HeaderH);
        var info = _view?.Info;
        var x = K(8);
        // live dot: green while the fight runs
        var dot = K(7);
        using (var b = new SolidBrush(info is { Active: true } ? Theme.Live : Theme.Faint))
            g.FillEllipse(b, x, (HeaderH - dot) / 2f, dot, dot);
        x += dot + K(6);
        var title = TitleRect;
        var right = title.Right - K(4);
        var time = info is null ? "" : Fmt.Duration(info.DurationMs);
        if (!ShowBoss && info?.BossHp is { } hp) time = $"{(hp * 100).ToString("0", L.Culture)} %  ·  {time}";
        var timeW = TextRenderer.MeasureText(time, _fSmall).Width;
        var name = info?.Title ?? L.AppName;
        if (FightId == MeterEngine.Total && info is not null) name = info.Title;
        var chevron = "";
        var chevW = K(14);
        var nameRect = new Rectangle(x, 0, Math.Max(10, right - timeW - x - chevW - K(4)), HeaderH);
        var hoverTitle = _hover == "title";
        Theme.Str(g, name, _fTitle, nameRect, hoverTitle ? Theme.Accent : Theme.Text, Theme.Left);
        var nameW = Math.Min(nameRect.Width, TextRenderer.MeasureText(name, _fTitle).Width);
        Theme.Str(g, chevron, _fIcon, new Rectangle(x + nameW, 0, chevW, HeaderH), Theme.Dim, Theme.Center);
        Theme.Str(g, time, _fSmall, new Rectangle(right - timeW, 0, timeW, HeaderH), Theme.Dim, Theme.Right);
        if (FightId != MeterEngine.Follow)
        {
            // not following the running fight: an accent line tells
            using var p = new Pen(Theme.Accent, Math.Max(1, K(2)));
            g.DrawLine(p, 0, HeaderH - 1, K(40), HeaderH - 1);
        }
        if (!ShowBoss && info?.BossHp is { } bossHp)
        {
            var w = (int)(ClientSize.Width * bossHp);
            using var bar = new SolidBrush(Theme.Alpha(Theme.Danger, 200));
            g.FillRectangle(bar, 0, HeaderH - Math.Max(2, K(2)), w, Math.Max(2, K(2)));
        }
        foreach (var (id, r, glyph) in Buttons())
        {
            if (_hover == id)
                using (var b = new SolidBrush(id == "close" ? Theme.Alpha(Theme.Danger, 160) : Theme.Hover)) g.FillRectangle(b, r);
            var color = id == "lock" && _settings.Locked ? Theme.Accent : _hover == id ? Theme.Text : Theme.Dim;
            Theme.Str(g, glyph, _fIcon, r, color, Theme.Center);
        }
    }

    /// <summary>Boss bar: HP left as a red bar with the percentage, the HP in numbers when there is room, and the time
    /// the party needs at its current damage on the boss.</summary>
    private void PaintBoss(Graphics g, BossView b)
    {
        var r = new Rectangle(0, HeaderH, ClientSize.Width, BossH);
        using (var back = new SolidBrush(Theme.Back)) g.FillRectangle(back, r);
        var track = Rectangle.Inflate(r, -K(4), -Math.Max(1, K(2)));
        using (var t = new SolidBrush(Theme.Panel)) g.FillRectangle(t, track);
        if (b.Fraction > 0)
            using (var fill = new SolidBrush(Theme.Mix(Theme.Panel, Theme.Danger, b.Dead ? 0.25 : 0.62)))
                g.FillRectangle(fill, track.X, track.Y, Math.Max(K(2), (int)(track.Width * b.Fraction)), track.Height);
        var pad = Rectangle.Inflate(track, -K(6), 0);
        var pct = b.Dead ? "†" : (b.Fraction * 100).ToString(b.Fraction < 0.1 ? "0.0" : "0", L.Culture) + " %";
        var pctW = TextRenderer.MeasureText(pct, _fBold).Width;
        Theme.StrShadow(g, pct, _fBold, new Rectangle(pad.X, pad.Y, pctW + K(4), pad.Height), Theme.Text, Theme.Left);
        string right;
        if (b.Dead) right = L.T("defeated", "besiegt");
        else if (_view?.Info.Active != true) right = "";
        else right = b.KillSeconds is { } s && s < 6 * 3600
            ? L.T("kill in ≈ ", "Kill in ≈ ") + Fmt.Duration((long)(s * 1000))
            : L.T("kill in –", "Kill in –");
        // the personal best of this boss, when there is room
        if (_view?.Info is { BossCode: > 0 } info && BestKill?.Invoke(info.BossCode) is { } pb)
        {
            var withPb = (right.Length > 0 ? right + "  ·  " : "") + "PB " + Fmt.Duration(pb);
            if (TextRenderer.MeasureText(withPb, _fSmall).Width < pad.Width - pctW - K(20)) right = withPb;
        }
        var rightW = TextRenderer.MeasureText(right, _fSmall).Width;
        if (right.Length > 0)
            Theme.StrShadow(g, right, _fSmall, new Rectangle(pad.Right - rightW - K(2), pad.Y, rightW + K(2), pad.Height), Theme.Text,
                Theme.Right);
        // HP in numbers in the middle when it fits
        var hp = $"{Fmt.Compact(b.Hp)} / {Fmt.Compact(b.MaxHp)}";
        var hpW = TextRenderer.MeasureText(hp, _fSmall).Width;
        var free = pad.Width - pctW - rightW - K(24);
        if (!b.Dead && hpW < free)
            Theme.StrShadow(g, hp, _fSmall, new Rectangle(pad.X + pctW + K(10), pad.Y, free, pad.Height), Theme.Alpha(Theme.Text, 190),
                Theme.Left);
    }

    private static readonly Color Good = Color.FromArgb(150, 230, 170), Bad = Color.FromArgb(255, 140, 140);
    /// <summary>The DPS of the last 5 s (light blue, apart from the average in white).</summary>
    private static readonly Color NowColor = Color.FromArgb(140, 200, 255);

    /// <summary>Kill bar: the fight time against the enrage timer (red line). The time gone by, then the time the party
    /// still needs at its damage (green: kill before the enrage, red: after it). Text: the verdict, the DPS needed for the
    /// rest of the boss in time and the DPS on the boss of the last 5 s.</summary>
    private void PaintKill(Graphics g, BossView b)
    {
        var r = new Rectangle(0, HeaderH + BossH, ClientSize.Width, KillH);
        using (var back = new SolidBrush(Theme.Back)) g.FillRectangle(back, r);
        var track = Rectangle.Inflate(r, -K(4), -Math.Max(1, K(2)));
        using (var t = new SolidBrush(Theme.Panel)) g.FillRectangle(t, track);
        var enrage = (double)b.EnrageSeconds!.Value;
        var elapsed = b.ElapsedSeconds;
        var active = _view?.Info.Active == true;
        double? kill = b.Dead ? elapsed : active && b.KillSeconds is { } s && s < 6 * 3600 ? elapsed + s : null;
        var scale = Math.Max(enrage * 1.15, Math.Max(elapsed, Math.Min(kill ?? 0, enrage * 1.6)));
        int X(double sec) => track.X + (int)(track.Width * Math.Clamp(sec / scale, 0, 1));
        var over = !b.Dead && elapsed >= enrage;
        var inTime = kill is { } k0 && k0 <= enrage;
        // the time gone by
        var gone = b.Dead ? Theme.Live : over ? Theme.Danger : Theme.Text;
        using (var fill = new SolidBrush(Theme.Mix(Theme.Panel, gone, b.Dead ? 0.40 : over ? 0.55 : 0.20)))
            g.FillRectangle(fill, track.X, track.Y, X(elapsed) - track.X, track.Height);
        // the time still needed at the party's damage
        if (!b.Dead && active && kill is { } k && k > elapsed)
            using (var fill = new SolidBrush(Theme.Mix(Theme.Panel, inTime ? Theme.Live : Theme.Danger, 0.42)))
                g.FillRectangle(fill, X(elapsed), track.Y, Math.Max(1, X(k) - X(elapsed)), track.Height);
        // the enrage: a faint line through the text, strong marks at the top and the bottom
        var lx = X(enrage) - Math.Max(1, K(1));
        var lw = Math.Max(2, K(2));
        using (var line = new SolidBrush(Theme.Alpha(Theme.Danger, 110))) g.FillRectangle(line, lx, r.Y, lw, r.Height);
        using (var mark = new SolidBrush(Theme.Danger))
        {
            g.FillRectangle(mark, lx - Math.Max(1, K(1)), r.Y, lw + 2 * Math.Max(1, K(1)), K(4));
            g.FillRectangle(mark, lx - Math.Max(1, K(1)), r.Bottom - K(4), lw + 2 * Math.Max(1, K(1)), K(4));
        }

        var pad = Rectangle.Inflate(track, -K(6), 0);
        string Time(double sec) => Fmt.Duration((long)(sec * 1000));
        var need = !b.Dead && active && !over ? b.Hp / (enrage - elapsed) : double.NaN;
        string left;
        var parts = new List<(string Text, Color Color)>();
        if (b.Dead)
        {
            left = "✔ Killed at " + Time(elapsed);
            parts.Add((elapsed <= enrage ? Time(enrage - elapsed) + " before the enrage" : Time(elapsed - enrage) + " after the enrage", Theme.Text));
        }
        else if (!active)
        {
            left = "✖ Wipe at " + Time(elapsed);
            parts.Add(("enrage " + Time(enrage), Theme.Text));
        }
        else if (over)
        {
            left = "⚠ Enrage!";
            parts.Add(("+" + Time(elapsed - enrage), Bad));
        }
        else
        {
            left = kill is null ? "Enrage in " + Time(enrage - elapsed)
                : inTime ? "✔ Kill ≈ " + Time(kill.Value)
                : "✖ Enrage first";
            parts.Add(("need " + Fmt.Compact(need) + "/s", Theme.Text));
            if (!double.IsNaN(b.NowDps)) parts.Add(("now " + Fmt.Compact(b.NowDps) + "/s", b.NowDps >= need ? Good : Bad));
        }
        var leftColor = left.StartsWith('✔') ? Good : left.StartsWith('✖') || over ? Bad : Theme.Text;
        var leftW = TextRenderer.MeasureText(left, _fBold).Width;
        Theme.StrShadow(g, left, _fBold, new Rectangle(pad.X, pad.Y, leftW + K(4), pad.Height), leftColor, Theme.Left);
        // the right side from the right edge on; what does not fit is dropped from the front
        var gap = K(10);
        while (parts.Count > 0 && parts.Sum(p => TextRenderer.MeasureText(p.Text, _fSmall).Width) + gap * (parts.Count - 1) >
               pad.Width - leftW - K(12))
            parts.RemoveAt(0);
        var x = pad.Right;
        for (var i = parts.Count - 1; i >= 0; i--)
        {
            var w = TextRenderer.MeasureText(parts[i].Text, _fSmall).Width;
            Theme.StrShadow(g, parts[i].Text, _fSmall, new Rectangle(x - w - K(2), pad.Y, w + K(2), pad.Height), parts[i].Color, Theme.Right);
            x -= w + gap;
        }
    }

    /// <summary>DPS test bar: waiting for the first hit, then the time left filling up, then the result with the best.</summary>
    private void PaintTest(Graphics g)
    {
        var r = new Rectangle(0, HeaderH, ClientSize.Width, BossH);
        var track = Rectangle.Inflate(r, -K(4), -Math.Max(1, K(2)));
        using (var t = new SolidBrush(Theme.Panel)) g.FillRectangle(t, track);
        var pad = Rectangle.Inflate(track, -K(6), 0);
        var info = _view?.Info;
        string left, right = "";
        var me = _view?.Rows.FirstOrDefault(x => x.IsSelf);
        var best = info is { TestSeconds: > 0 } && me is { Class: > 0 } ? TestBest?.Invoke(info.TestSeconds, me.Class) : null;
        if (_armed > 0 && info is not { TestSeconds: > 0, Active: true })
        {
            // waiting: an accent frame
            using var pen = new Pen(Theme.Accent, Math.Max(1, K(1)));
            g.DrawRectangle(pen, track.X, track.Y, track.Width - 1, track.Height - 1);
            left = $"DPS test {_armed} s";
            right = "starts with your first hit";
        }
        else if (info is { Active: true })
        {
            var total = info.TestSeconds * 1000L;
            using (var fill = new SolidBrush(Theme.Mix(Theme.Panel, Theme.Accent, 0.35)))
                g.FillRectangle(fill, track.X, track.Y, (int)(track.Width * Math.Clamp(info.DurationMs / (double)total, 0, 1)), track.Height);
            left = $"DPS test  {Fmt.Duration(Math.Max(0, total - info.DurationMs))} left";
            if (best is { } b) right = "PB " + Fmt.Compact(b);
        }
        else
        {
            var done = info!.DurationMs >= info.TestSeconds * 1000L;
            var dps = info.Damage / (info.DurationMs / 1000.0);
            using (var fill = new SolidBrush(Theme.Mix(Theme.Panel, done ? Theme.Live : Theme.Faint, 0.30)))
                g.FillRectangle(fill, track);
            left = done ? $"DPS test {info.TestSeconds} s  ✔" : $"DPS test {info.TestSeconds} s  (cancelled)";
            right = Fmt.Compact(dps) + " DPS";
            if (done && NewBestFight == info.Id) right += "  ·  new PB ★";
            else if (best is { } b) right += "  ·  PB " + Fmt.Compact(b);
        }
        var leftW = TextRenderer.MeasureText(left, _fBold).Width;
        Theme.StrShadow(g, left, _fBold, new Rectangle(pad.X, pad.Y, leftW + K(4), pad.Height), Theme.Text, Theme.Left);
        Theme.StrShadow(g, right, _fSmall, new Rectangle(pad.X + leftW + K(8), pad.Y, Math.Max(10, pad.Width - leftW - K(8)), pad.Height),
            Theme.Text, Theme.Right);
    }

    /// <summary>Run bar: time since entering the dungeon, bosses killed of all, the best complete run.</summary>
    private void PaintRun(Graphics g, RunView run)
    {
        var r = new Rectangle(0, HeaderH, ClientSize.Width, BossH);
        var track = Rectangle.Inflate(r, -K(4), -Math.Max(1, K(2)));
        using (var t = new SolidBrush(Theme.Panel)) g.FillRectangle(t, track);
        var best = BestRun?.Invoke(run.Zone);
        if (best is { } pb && pb > 0)
        {
            // the bar fills up towards the best time
            var part = Math.Clamp(run.ElapsedMs / (double)pb, 0, 1);
            using var fill = new SolidBrush(Theme.Mix(Theme.Panel, run.ElapsedMs > pb ? Theme.Danger : Theme.Accent, 0.35));
            g.FillRectangle(fill, track.X, track.Y, (int)(track.Width * part), track.Height);
        }
        var pad = Rectangle.Inflate(track, -K(6), 0);
        var left = $"Run {Fmt.Duration(run.ElapsedMs)}";
        var leftW = TextRenderer.MeasureText(left, _fBold).Width;
        Theme.StrShadow(g, left, _fBold, new Rectangle(pad.X, pad.Y, leftW + K(4), pad.Height), Theme.Text, Theme.Left);
        var parts = new List<string>();
        if (run.BossesTotal > 0) parts.Add(L.T("bosses", "Bosse") + $" {run.BossesKilled}/{run.BossesTotal}");
        if (run.Wipes > 0) parts.Add(L.T($"{run.Wipes} wipes", $"{run.Wipes} Wipes"));
        if (best is { } b) parts.Add("PB " + Fmt.Duration(b));
        var text = string.Join("  ·  ", parts);
        while (parts.Count > 1 && TextRenderer.MeasureText(text, _fSmall).Width > pad.Width - leftW - K(12))
        {
            parts.RemoveAt(parts.Count - 1);
            text = string.Join("  ·  ", parts);
        }
        Theme.StrShadow(g, text, _fSmall, new Rectangle(pad.X + leftW + K(8), pad.Y, pad.Width - leftW - K(8), pad.Height), Theme.Text,
            Theme.Right);
    }

    private void PaintTabs(Graphics g)
    {
        using (var b = new SolidBrush(Theme.Panel)) g.FillRectangle(b, 0, TabsTop, ClientSize.Width, TabsH);
        var lastRight = 0;
        foreach (var (m, r) in Tabs())
        {
            var on = m == Mode;
            Theme.Str(g, ModeName(m), _fSmall, r, on ? Theme.Text : _hover == "tab" + (int)m ? Theme.Text : Theme.Dim, Theme.Center);
            if (on)
                using (var p = new SolidBrush(Theme.Accent))
                    g.FillRectangle(p, r.Left + K(3), r.Bottom - Math.Max(2, K(2)), r.Width - K(6), Math.Max(2, K(2)));
            lastRight = r.Right;
        }
        if (_view is { Total: > 0 } v)
        {
            // buffs: the percentages are parts of the party's damage; debuffs: of the boss's time
            var text = Mode == Mode.Buffs ? L.T("% of party dmg", "% v. Gruppenschaden")
                : Mode == Mode.Debuffs ? L.T("uptime on the boss", "Uptime am Boss")
                : $"Σ {Fmt.Compact(v.Total)}  ·  {Fmt.Compact(v.PerSec)}/s";
            var r = new Rectangle(lastRight + K(4), TabsTop, ClientSize.Width - lastRight - K(10), TabsH);
            if (Mode is not (Mode.Buffs or Mode.Debuffs) || TextRenderer.MeasureText(text, _fSmall).Width <= r.Width)
                Theme.Str(g, text, _fSmall, r, Theme.Dim, Theme.Right);
        }
    }

    private void PaintRows(Graphics g)
    {
        var rows = _view?.Rows ?? [];
        var area = RowsArea;
        if (rows.Count == 0)
        {
            var text = _status() ?? (_view is null
                ? L.T("Waiting for a fight …", "Warte auf einen Kampf …")
                : Mode == Mode.Buffs
                    ? L.T("No buffs on other players in this fight yet.", "Noch keine Buffs auf andere Spieler in diesem Kampf.")
                    : Mode == Mode.Debuffs
                        ? L.T("No debuffs on the boss in this fight yet.", "Noch keine Debuffs auf dem Boss in diesem Kampf.")
                        : L.T("Nothing in this tab.", "Nichts in diesem Reiter."));
            Theme.Str(g, text, _fSmall, new Rectangle(K(10), area.Top, area.Width - K(20), Math.Min(area.Height, K(60))), Theme.Dim,
                Theme.Center | TextFormatFlags.WordBreak);
            return;
        }
        _scroll = Math.Clamp(_scroll, 0, Math.Max(0, rows.Count - VisibleRows));
        // debuffs: the bars show the uptime itself (a full bar is all the time)
        var max = Mode == Mode.Debuffs ? MeterEngine.UptimeScale : Math.Max(1, rows.Max(r => r.Value));
        // damage tab of a running fight: the DPS of the last 5 s in front of the average
        var showNow = _settings.ShowNow && Mode == Mode.Damage && rows.Any(x => !double.IsNaN(x.Now));
        var colNow = showNow ? K(48) : 0;
        // combat power: a column of small boxes in front of the numbers, so the values line up
        var showPower = _settings.ShowPower && rows.Any(x => x.Power > 0);
        var powerW = showPower ? TextRenderer.MeasureText("888.8k", _fPower).Width + K(8) : 0;
        // a finished kill: the rank among all players worldwide in front of the DPS (where the 5 s column was)
        var ranks = rows.Select(RankOf).ToList();
        var colRank = ranks.Any(x => x is not null) ? K(36) : 0;
        // the total only when the names keep some room (the 5 s column, the ranks and the CP boxes take theirs first)
        var showTotal = ClientSize.Width >= K(250) + colNow + (showPower ? powerW : 0) * (showNow ? 1 : 0) &&
                        (colRank == 0 || ClientSize.Width >= K(300) + colRank + (showPower ? powerW : 0));
        var colShare = K(42);
        var colTotal = showTotal ? K(52) : 0;
        var colRate = K(52);
        var state = g.Save();
        g.SetClip(area);
        for (var i = _scroll; i < rows.Count && i < _scroll + VisibleRows + 1; i++)
        {
            var row = rows[i];
            var r = RowRect(i);
            var color = ClassInfo.Color(row.Class);
            using (var track = new SolidBrush(_hover == "row" + i ? Theme.Hover : Theme.Panel)) g.FillRectangle(track, r);
            var w = (int)(r.Width * (row.Value / (double)max));
            // one colour per class, the same for everyone (you are marked by the gold edge and the bold name)
            using (var bar = new SolidBrush(Theme.Mix(Theme.Panel, color, 0.56)))
                g.FillRectangle(bar, r.X, r.Y, Math.Max(w, K(2)), r.Height);
            if (row.IsSelf)
                using (var edge = new SolidBrush(Theme.Accent)) g.FillRectangle(edge, r.X, r.Y, Math.Max(2, K(2)), r.Height);
            var tx = r.X + K(6);
            var rank = (i + 1).ToString();
            var rankW = K(18);
            Theme.StrShadow(g, rank, _fSmall, new Rectangle(tx - K(2), r.Y, rankW, r.Height), Theme.Alpha(Theme.Text, 190),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            tx += rankW;
            var iconH = r.Height - K(2);
            ClassIcons.Badge(g, row.Class, new Rectangle(tx, r.Y + (r.Height - iconH) / 2, iconH, iconH), K(4));
            tx += iconH + K(5);
            var numbersW = colRate + colTotal + colShare + colNow + colRank + K(6);
            var powerSpace = showPower ? powerW + K(6) : 0;
            var nameRect = new Rectangle(tx, r.Y, Math.Max(10, r.Right - numbersW - powerSpace - tx), r.Height);
            var nameFont = row.IsSelf ? _fBold : _fText;
            Theme.StrShadow(g, row.Name, nameFont, nameRect, Theme.Text, Theme.Left);
            var nameW = Math.Min(nameRect.Width, TextRenderer.MeasureText(row.Name, nameFont).Width);
            // the server as in the game, dimmed: "Name [PHE]"
            if (_settings.ShowServer && !_settings.Streamer && Servers.Short(row.Server) is { } server)
            {
                var tag = "[" + server + "]";
                var tagW = TextRenderer.MeasureText(tag, _fPower).Width;
                if (nameW + tagW < nameRect.Width)
                {
                    Theme.StrShadow(g, tag, _fPower, new Rectangle(nameRect.X + nameW - K(2), r.Y, tagW + K(2), r.Height),
                        Theme.Alpha(Theme.Text, 150), Theme.Left);
                    nameW += tagW - K(2);
                }
            }
            if (showPower && row.Power > 0)
            {
                var bh = r.Height - K(6);
                var box = new Rectangle(r.Right - numbersW - powerW, r.Y + (r.Height - bh) / 2, powerW, bh);
                var smooth = g.SmoothingMode;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var path = Theme.Rounded(box, K(3)))
                {
                    using (var fill = new SolidBrush(Color.FromArgb(150, 12, 13, 18))) g.FillPath(fill, path);
                    using (var pen = new Pen(Color.FromArgb(110, 255, 255, 255), Math.Max(1f, K(1)))) g.DrawPath(pen, path);
                }
                g.SmoothingMode = smooth;
                Theme.Str(g, Fmt.Power(row.Power), _fPower, box, Color.FromArgb(235, 238, 242), Theme.Center);
            }
            if (row.Deaths > 0)
            {
                // deaths: a red mark after the name
                var dead = "☠" + row.Deaths;
                var deadW = TextRenderer.MeasureText(dead, _fSmall).Width;
                if (nameW + deadW < nameRect.Width)
                    Theme.StrShadow(g, dead, _fSmall, new Rectangle(nameRect.X + nameW, r.Y, deadW + K(2), r.Height),
                        Color.FromArgb(255, 140, 140), Theme.Left);
            }
            var x = r.Right - K(6);
            if (Mode == Mode.Debuffs)
            {
                Theme.StrShadow(g, Fmt.Pct(row.Share).Replace(" ", ""), _fBold, new Rectangle(x - colRate, r.Y, colRate, r.Height),
                    Theme.Text, Theme.Right);
                continue;
            }
            if (Mode == Mode.Buffs)
            {
                // buffs: the share of the party's damage under them is the main number, then the amount
                Theme.StrShadow(g, Fmt.Pct(row.Share).Replace(" ", ""), _fBold, new Rectangle(x - colRate, r.Y, colRate, r.Height),
                    Theme.Text, Theme.Right);
                x -= colRate;
                Theme.StrShadow(g, Fmt.Compact(row.Value), _fSmall, new Rectangle(x - colTotal - colShare, r.Y, colTotal + colShare, r.Height),
                    Theme.Alpha(Theme.Text, 215), Theme.Right);
                continue;
            }
            // boss fights: damage on the boss against its max HP, red below the 5 % loot needs
            var bossHp = _settings.BossHpShare && !double.IsNaN(row.BossShare);
            var shareColor = !bossHp || row.Entity == 0 ? Theme.Alpha(Theme.Text, 215)
                : row.BossShare >= MeterEngine.LootShare ? Good : Bad;
            Theme.StrShadow(g, Fmt.Pct(bossHp ? row.BossShare : row.Share).Replace(" ", ""), _fSmall,
                new Rectangle(x - colShare, r.Y, colShare, r.Height), shareColor, Theme.Right);
            x -= colShare;
            if (showTotal)
            {
                Theme.StrShadow(g, Fmt.Compact(row.Value), _fSmall, new Rectangle(x - colTotal, r.Y, colTotal, r.Height),
                    Theme.Alpha(Theme.Text, 215), Theme.Right);
                x -= colTotal;
            }
            Theme.StrShadow(g, Fmt.Compact(row.PerSec), _fBold, new Rectangle(x - colRate, r.Y, colRate, r.Height), Theme.Text, Theme.Right);
            x -= colRate;
            if (colRank > 0 && ranks[i] is { } worldRank)
            {
                // a small box in the colour of the rank, the number in it
                var bh = r.Height - K(6);
                var box = new Rectangle(x - colRank + K(6), r.Y + (r.Height - bh) / 2, colRank - K(8), bh);
                var rankColor = Theme.Rank(worldRank.Percent);
                var smooth = g.SmoothingMode;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var path = Theme.Rounded(box, K(3)))
                {
                    using (var fill = new SolidBrush(Theme.Mix(Color.FromArgb(12, 13, 18), rankColor, 0.45))) g.FillPath(fill, path);
                    using (var pen = new Pen(rankColor, Math.Max(1f, K(1)))) g.DrawPath(pen, path);
                }
                g.SmoothingMode = smooth;
                Theme.Str(g, worldRank.Percent.ToString(), _fPower, box, Color.FromArgb(245, 246, 250), Theme.Center);
            }
            x -= colRank;
            if (showNow)
                Theme.StrShadow(g, double.IsNaN(row.Now) ? "–" : Fmt.Compact(row.Now), _fSmall, new Rectangle(x - colNow, r.Y, colNow, r.Height),
                    NowColor, Theme.Right);
        }
        g.Restore(state);
        if (rows.Count > VisibleRows)
        {
            // scroll position
            var h = Math.Max(K(12), area.Height * VisibleRows / rows.Count);
            var y = area.Top + (area.Height - h) * _scroll / Math.Max(1, rows.Count - VisibleRows);
            using var b = new SolidBrush(Theme.Line);
            g.FillRectangle(b, ClientSize.Width - K(3), y, K(2), h);
        }
    }

    // ----- input -----------------------------------------------------------------------------------------------------

    private string? HitTest(Point p)
    {
        foreach (var (id, r, _) in Buttons())
            if (r.Contains(p)) return id;
        if (p.Y < HeaderH) return "title";
        if (p.Y < TabsTop) return null;
        foreach (var (m, r) in Tabs())
            if (r.Contains(p)) return "tab" + (int)m;
        if (p.Y < TabsTop + TabsH) return null;
        var rows = _view?.Rows ?? [];
        for (var i = _scroll; i < rows.Count && i < _scroll + VisibleRows + 1; i++)
            if (RowRect(i).Contains(p)) return "row" + i;
        return null;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Theme.WM_NCHITTEST)
        {
            if (_settings.ClickThrough)
            {
                m.Result = Theme.HTTRANSPARENT;
                return;
            }
            var p = PointToClient(new Point((short)(m.LParam.ToInt64() & 0xFFFF), (short)((m.LParam.ToInt64() >> 16) & 0xFFFF)));
            var edge = _settings.Locked ? Theme.HTCLIENT : Theme.Edge(p, ClientSize, Math.Max(4, K(5)));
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
        if (_pressAt is { } at && _pressOn == "title" && !_settings.Locked && (Math.Abs(e.X - at.X) > 3 || Math.Abs(e.Y - at.Y) > 3))
        {
            // drag the window by its header
            _pressAt = null;
            ReleaseCapture();
            SendMessage(Handle, 0xA1 /* WM_NCLBUTTONDOWN */, 2 /* HTCAPTION */, 0);
            return;
        }
        var hover = HitTest(e.Location);
        if (hover != _hover)
        {
            _hover = hover;
            Cursor = hover is not null && hover != "title" ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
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
        if (e.Button == MouseButtons.Right)
        {
            MainMenu?.Show(this, e.Location);
            return;
        }
        if (e.Button != MouseButtons.Left || _pressAt is null) return;
        _pressAt = null;
        var on = HitTest(e.Location);
        if (on != _pressOn) return;
        switch (on)
        {
            case "close":
                Hide();
                _settings.Hidden = true;
                break;
            case "lock":
                LockClicked?.Invoke();
                break;
            case "reset":
                _engine.Split();
                FightId = MeterEngine.Follow;
                Refresh(force: true);
                break;
            case "menu":
                MainMenu?.Show(this, new Point(Buttons().First(b => b.Id == "menu").R.Left, HeaderH));
                break;
            case "title":
                FightMenu().Show(this, new Point(K(8), HeaderH));
                break;
            case { } t when t.StartsWith("tab"):
                Mode = (Mode)int.Parse(t[3..]);
                _scroll = 0;
                Refresh(force: true);
                break;
            case { } r when r.StartsWith("row"):
                var rows = _view?.Rows ?? [];
                var i = int.Parse(r[3..]);
                if (i < rows.Count && rows[i].Entity != 0) RowClicked?.Invoke(FightId, rows[i], Mode);
                break;
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        _scroll = Math.Max(0, _scroll - Math.Sign(e.Delta));
        Invalidate();
    }

    /// <summary>The fights to choose from: the running one (follow), all together, then each fight, newest first.</summary>
    private ContextMenuStrip FightMenu()
    {
        var menu = Theme.Menu();
        void Add(string text, int id)
        {
            var item = new ToolStripMenuItem(text) { Checked = FightId == id };
            item.Click += (_, _) =>
            {
                FightId = id;
                _scroll = 0;
                Refresh(force: true);
            };
            menu.Items.Add(item);
        }
        Add(L.T("Current fight (follow)", "Aktueller Kampf (folgen)"), MeterEngine.Follow);
        Add(L.T("All fights together", "Alle Kämpfe zusammen"), MeterEngine.Total);
        var fights = _engine.Fights();
        if (fights.Count > 0) menu.Items.Add(new ToolStripSeparator());
        foreach (var f in fights.Take(30))
        {
            var start = DateTimeOffset.FromUnixTimeMilliseconds(f.StartMs).ToLocalTime();
            // boss fights: kill or wipe (with the HP the boss had left)
            var outcome = f is { Active: false, BossBar: { } b } ? b.Dead ? "   ✔" : $"   ✖ {Fmt.Pct(b.Fraction)}" : "";
            var text = $"{start:HH:mm}   {f.Title}   {Fmt.Duration(f.DurationMs)}   {Fmt.Compact(f.Damage)}{outcome}";
            Add(f.Active ? "● " + text : text, f.Id);
        }
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        return menu;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            foreach (var f in new[] { _fTitle, _fText, _fBold, _fSmall, _fIcon, _fPower }) f?.Dispose();
        }
        base.Dispose(disposing);
    }

    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);
}
