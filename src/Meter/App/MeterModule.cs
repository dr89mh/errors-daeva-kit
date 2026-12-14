using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using DaevaKit.Kit;
using DpsMeter.Meter;
using DpsMeter.Protocol;
using SharpPcap;

namespace DpsMeter.App;

internal static class TrayApp
{
    public static void Open(string target) => KitText.Open(target);

    public static Icon AppIcon(int size = 0)
    {
        using var s = typeof(TrayApp).Assembly.GetManifestResourceStream("meter.ico");
        if (size == 0) size = SystemInformation.SmallIconSize.Width;
        return s is null ? SystemIcons.Application : new Icon(s, size, size);
    }
}

/// <summary>
/// The DPS meter as a module of the Daeva Kit: packets → engine → meter and detail windows, global hotkeys, history.
/// The engine (<see cref="Core"/>) reads the game the whole time the kit runs, also while the meter is switched off, so
/// a meter switched on in the middle of a fight has the whole fight. Start builds the windows, Stop takes them down.
/// </summary>
internal sealed class MeterModule : IKitModule, IKitCollector
{
    private readonly Settings _settings = Settings.Load();
    private IKitHost? _host;
    private Core? _core;
    /// <summary>The kit feeds the core through <see cref="Collect"/> (else <see cref="OnPacket"/> does it).</summary>
    private bool _collecting;
    private Session? _run;

    public MeterModule()
    {
        // the kit speaks English only (also for settings left in German by the former DPS meter)
        L.Lang = "en";
        if (_settings.Language == "en") return;
        _settings.Language = "en";
        _settings.Save();
    }

    public string Id => "meter";

    public string Name => L.T("DPS meter", "DPS-Meter");

    public string Description => L.T(
        "Damage, buffs, healing and deaths of every player, boss HP with time to kill, skill and rotation details, " +
        "raid analysis with strengths and weaknesses.",
        "Schaden, Buffs, Heilung und Tode jedes Spielers, Boss-HP mit Zeit bis zum Kill, Skill- und Rotations-Details, " +
        "Raid-Auswertung mit Stärken und Schwächen.");

    public Image Icon { get; } = TrayApp.AppIcon(48).ToBitmap();

    public bool Running => _run is not null;

    /// <summary>The engine that reads the game (also while the meter is off; null before the kit prepared it).</summary>
    public MeterEngine? Engine => _core?.Engine;

    public bool Busy => _core is { } c && (c.Engine.InFight || GameData.IsInstance(c.Engine.Zone));

    public string Status => _run is { } r ? r.StatusLine()
        : _core is { } c && c.Engine.InFight ? "off · counting this fight in the background"
        : _core is not null ? "off · still counts the fights in the background" : "off";

    public IReadOnlyList<KitAction> Actions => _run is { } r
        ?
        [
            new(r.Meter.Visible ? L.T("Hide meter", "Meter ausblenden") : L.T("Show meter", "Meter zeigen"), r.ToggleMeter),
            new(L.T("Raid analysis", "Raid-Auswertung"), () => r.OpenAnalysis(AnalysisCanvas.PullsTab)),
            new(L.T("History & bests", "Verlauf & Bestzeiten"), () => r.OpenAnalysis(3)),
        ]
        : [];

    public void Prepare(IKitHost host)
    {
        _host = host;
        _core ??= new Core(_settings, host);
        _collecting = true;
    }

    public void Collect(RawCapture raw, string iface, string? desc) => _core?.Pipe.OnPacket(raw, iface, desc);

    public void Shutdown()
    {
        _collecting = false;
        var c = _core;
        _core = null;
        c?.Dispose();
    }

    public void Start(IKitHost host)
    {
        if (_run is not null) return;
        _host = host;
        _core ??= new Core(_settings, host); // without Prepare: fed by OnPacket while switched on
        _run = new Session(this, _settings, host, _core);
    }

    public void Stop()
    {
        var r = _run;
        _run = null;
        r?.Dispose();
    }

    public void OnPacket(RawCapture raw, string iface, string? desc)
    {
        if (!_collecting) _core?.Pipe.OnPacket(raw, iface, desc);
    }

    /// <summary>Switched on: the meter's commands and its settings; switched off: the settings (saved, used at the next
    /// switch-on).</summary>
    public void FillMenu(ToolStripItemCollection items)
    {
        if (_run is { } r)
        {
            r.FillMenu(items, forTray: true);
            return;
        }
        items.Clear();
        FillSettings(items, null, forTray: true, renderer: null);
    }

    /// <summary>The meter's settings, for the menu of the running meter (<paramref name="r"/>) or of the switched-off one.</summary>
    private void FillSettings(ToolStripItemCollection items, Session? r, bool forTray, ToolStripRenderer? renderer)
    {
        ToolStripMenuItem Item(string text, Action action, bool check = false, string? keys = null)
        {
            var item = new ToolStripMenuItem(text) { Checked = check, ShortcutKeyDisplayString = keys };
            item.Click += (_, _) => action();
            return item;
        }
        void Changed()
        {
            _settings.Save();
            r?.SettingsChanged();
        }
        void ApplyEngine()
        {
            if (_core is { } c) _settings.Apply(c.Engine);
        }
        ToolStripMenuItem Choice<T>(string text, IEnumerable<(string Label, T Value)> options, T current, Action<T> set)
        {
            var parent = new ToolStripMenuItem(text);
            foreach (var (label, value) in options)
                parent.DropDownItems.Add(Item(label, () =>
                {
                    set(value);
                    Changed();
                }, EqualityComparer<T>.Default.Equals(value, current)));
            if (parent.DropDown is ToolStripDropDownMenu dd)
            {
                dd.ShowImageMargin = false;
                dd.ShowCheckMargin = true;
            }
            if (!forTray && renderer is not null) parent.DropDown.Renderer = renderer;
            return parent;
        }

        items.Add(Item("Lock in place (no moving or resizing)", () =>
        {
            if (r is not null) r.ToggleLock();
            else
            {
                _settings.Locked = !_settings.Locked;
                _settings.Save();
            }
        }, _settings.Locked));
        items.Add(Item("Click-through (clicks go to the game)", () =>
        {
            if (r is not null) r.ToggleClickThrough();
            else
            {
                _settings.ClickThrough = !_settings.ClickThrough;
                _settings.Save();
            }
        }, _settings.ClickThrough, L.T("Ctrl+Alt+L", "Strg+Alt+L")));
        items.Add(Item("Show only during fights (and 30 s after)", () =>
        {
            if (r is not null) r.ToggleOnlyInFights();
            else
            {
                _settings.OnlyInFights = !_settings.OnlyInFights;
                _settings.Save();
            }
        }, _settings.OnlyInFights));
        items.Add(Choice(L.T("Opacity", "Deckkraft"), new[] { 100, 90, 80, 70, 60, 50, 40 }.Select(v => ($"{v} %", v)),
            _settings.Opacity, v => _settings.Opacity = v));
        items.Add(Choice(L.T("Text size", "Textgröße"),
            new[] { 0.8, 0.9, 1.0, 1.15, 1.3, 1.5 }.Select(v => ($"{v * 100:0} %", v)), _settings.Scale, v => _settings.Scale = v));
        items.Add(Choice(L.T("Fight ends after", "Kampfende nach"),
            new[] { 4, 6, 8, 12, 20, 30 }.Select(v => (L.T($"{v} s without a hit", $"{v} s ohne Treffer"), v)), _settings.QuietSeconds,
            v =>
            {
                _settings.QuietSeconds = v;
                ApplyEngine();
            }));
        items.Add(Item(L.T("Boss bar (HP and time to kill)", "Boss-Leiste (HP und Zeit bis zum Kill)"), () =>
        {
            _settings.BossBar = !_settings.BossBar;
            Changed();
        }, _settings.BossBar));
        items.Add(Item("Enrage bar (kill in time? Ludra: 10 min)", () =>
        {
            _settings.EnrageBar = !_settings.EnrageBar;
            Changed();
        }, _settings.EnrageBar));
        items.Add(Choice("Time to kill from the DPS of", new[]
            {
                ("the last 5 s", 5), ("the last 30 s", 30), ("the last 2 min (steadiest)", 120), ("the whole fight", 0),
            }, _settings.KillWindow,
            v =>
            {
                _settings.KillWindow = v;
                ApplyEngine();
            }));
        items.Add(Item("Boss fights: % of the boss's max HP (loot needs 5 %)", () =>
        {
            _settings.BossHpShare = !_settings.BossHpShare;
            Changed();
        }, _settings.BossHpShare));
        items.Add(Item("Current DPS (last 5 s, light blue)", () =>
        {
            _settings.ShowNow = !_settings.ShowNow;
            Changed();
        }, _settings.ShowNow));
        items.Add(Item("Kills: rank among all players worldwide (NotMeter)", () =>
        {
            _settings.Worldwide = NotMeterData.Shared.Enabled = !_settings.Worldwide;
            Changed();
        }, _settings.Worldwide));
        items.Add(Item("Combat power (CP) after the names", () =>
        {
            _settings.ShowPower = !_settings.ShowPower;
            Changed();
        }, _settings.ShowPower));
        items.Add(Item("Server after the names ([PHE])", () =>
        {
            _settings.ShowServer = !_settings.ShowServer;
            Changed();
        }, _settings.ShowServer));
        items.Add(Item(L.T("Streamer mode (no player names)", "Streamer-Modus (keine Spielernamen)"), () =>
        {
            _settings.Streamer = !_settings.Streamer;
            ApplyEngine();
            Changed();
        }, _settings.Streamer));
        items.Add(Item(L.T("Skill icons in the details", "Skill-Icons in den Details"), () =>
        {
            _settings.SkillIcons = !_settings.SkillIcons;
            Changed();
        }, _settings.SkillIcons));
    }

    /// <summary>What reads the game the whole time the kit runs, switched on or off: the engine with its fights, the
    /// history and personal bests, the names of the players around, the opcode updates.</summary>
    private sealed class Core : IDisposable
    {
        private readonly IKitHost _host;
        private readonly SynchronizationContext? _ui;
        public readonly MeterEngine Engine;
        public readonly Pipeline Pipe;
        public readonly History History;
        private readonly NameCache? _names;
        private readonly OpcodeUpdate _opcodes;
        private readonly System.Windows.Forms.Timer _timer;
        private int _ticks;

        public Core(Settings settings, IKitHost host)
        {
            _host = host;
            _ui = SynchronizationContext.Current;
            Engine = new MeterEngine(GameData.Load());
            settings.Apply(Engine);
            Pipe = new Pipeline(Engine);
            _opcodes = new OpcodeUpdate(() => host.AutoUpdate);
            // history and names only live: a replay is no new fight, and its ids are not today's
            History = new History(host.Live ? AppPaths.History : null);
            Engine.FightEnded += f => History.Add(f);
            Engine.RunFinished += r => History.Add(r);
            History.NewBest += (what, ms, before) => OnUi(() =>
                host.Notify(L.T("New personal best!", "Neue Bestzeit!"),
                    $"{what}: {Fmt.Duration(ms)}" + (before is { } b ? L.T($" (before {Fmt.Duration(b)})", $" (vorher {Fmt.Duration(b)})") : "")));
            if (host.Live)
            {
                _names = new NameCache(AppPaths.Names);
                _names.Preload(Engine);
            }
            // what the game sent before (zone, bosses, players, the user): the kit kept it
            CatchUpBuffer.Replay(host.CatchUp(), Engine.OnEvent);
            _timer = new System.Windows.Forms.Timer { Interval = 250 };
            _timer.Tick += (_, _) => Tick();
            _timer.Start();
        }

        private void Tick()
        {
            Engine.Tick(_host.Now());
            // the names of the players around, for the next start (every 5 minutes)
            if (++_ticks % 1200 == 0 && _names is not null) Task.Run(() => _names.Save(Engine));
        }

        public void SaveNames() => _names?.Save(Engine);

        private void OnUi(Action action)
        {
            if (_ui is null) action();
            else _ui.Post(_ => action(), null);
        }

        public void Dispose()
        {
            _timer.Stop();
            try
            {
                _names?.Save(Engine);
                _opcodes.Dispose();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                ErrorLog.Write("exit", ex);
            }
            _timer.Dispose();
            Pipe.Dispose();
        }
    }

    /// <summary>Everything that exists while the meter is switched on: the windows, the menu, the hotkeys.</summary>
    private sealed class Session : IDisposable
    {
        private readonly MeterModule _module;
        private readonly Settings _settings;
        private readonly IKitHost _host;
        private readonly Core _core;
        public MeterEngine Engine => _core.Engine;
        public Pipeline Pipe => _core.Pipe;
        public readonly MeterForm Meter;
        private readonly DetailForm _detail;
        private readonly HotkeyWindow _hotkeys;
        private readonly System.Windows.Forms.Timer _timer;
        private readonly ContextMenuStrip _menu;
        private readonly SkillIcons _icons;
        private readonly History _history;
        private AnalysisForm? _analysis;
        private System.Windows.Forms.Timer? _saveTimer;

        public Session(MeterModule module, Settings settings, IKitHost host, Core core)
        {
            _module = module;
            _settings = settings;
            _host = host;
            _core = core;
            _history = core.History;
            Engine.TestFinished += TestFinished;

            Meter = new MeterForm(Engine, _settings, EmptyText)
            {
                BestKill = code => _history.BestKill(code)?.DurationMs,
                BestRun = zone => _history.BestRun(zone)?.DurationMs,
                TestBest = (seconds, cls) => _settings.TestBests.TryGetValue($"{seconds}/{cls}", out var best) ? best : null,
            };
            _icons = new SkillIcons(_settings.SkillIcons);
            _detail = new DetailForm(Engine, _settings, _icons);
            NotMeterData.Shared.Enabled = _settings.Worldwide;
            Meter.Worldwide = _detail.Worldwide = NotMeterData.Shared;
            NotMeterData.Shared.Changed += WorldwideArrived;
            _menu = Theme.Menu();
            _menu.Opening += (_, _) => FillMenu(_menu.Items, forTray: false);
            FillMenu(_menu.Items, forTray: false);
            Meter.MainMenu = _menu;
            Meter.RowClicked += (fight, row, mode) => _detail.ShowFor(fight, row.Entity, row.Name, mode, Meter);
            Meter.LockClicked += ToggleLock;
            Meter.ResizeEnd += (_, _) => SaveSoon();
            _detail.ResizeEnd += (_, _) => SaveSoon();

            _hotkeys = new HotkeyWindow();
            _hotkeys.Register(1, 'D', ToggleMeter);
            _hotkeys.Register(2, 'N', NewFight);
            _hotkeys.Register(3, 'L', ToggleClickThrough);

            _timer = new System.Windows.Forms.Timer { Interval = 250 };
            _timer.Tick += (_, _) => OnTick();
            _timer.Start();

            _settings.Hidden = false;
            Meter.Show();
            Meter.ApplyLock();
            KitOverlays.Register(new KitOverlay
            {
                Id = "meter", Name = "DPS meter", Form = Meter, Home = Meter.Home, Resizable = true, HidesItself = true,
                Save = () =>
                {
                    Meter.SaveBounds();
                    _settings.Save();
                },
            });
            if (_settings.ClickThrough) _host.Notify(L.AppName, ClickThroughNote);
        }

        /// <summary>Text for the empty meter while nothing has been counted yet; null once there is a fight.</summary>
        private string? EmptyText()
        {
            if (Engine.Fights().Count > 0) return null;
            if (_host.ReplayName is { } replay)
                return _host.ReplayFinished ? L.T("Replay finished, no fight in it.", "Wiedergabe fertig, kein Kampf darin.") : L.T("Replay: ", "Wiedergabe: ") + replay;
            if (!Pipe.Connected)
                return _host.CaptureProblem
                    ? L.T("Capture problem: ", "Mitschnitt-Problem: ") + _host.CaptureStatus
                    : L.T("Looking for the Aion 2 connection … (start the game, or change the zone once)",
                        "Suche die Aion-2-Verbindung … (Spiel starten oder einmal das Gebiet wechseln)");
            if (!Engine.SelfKnown)
                return L.T("Connected. Waiting for your character … (a teleport or zone change helps)",
                    "Verbunden. Warte auf deinen Charakter … (Teleport oder Gebietswechsel hilft)");
            return L.T("Ready. Waiting for a fight …", "Bereit. Warte auf einen Kampf …");
        }

        /// <summary>The line on the module card.</summary>
        public string StatusLine()
        {
            if (Meter.CurrentView is { Rows.Count: > 0 } v)
                return (Engine.InFight ? L.T("In a fight: ", "Im Kampf: ") : L.T("Last fight: ", "Letzter Kampf: ")) +
                       $"{v.Info.Title} · {Fmt.Duration(v.Info.DurationMs)}" +
                       (v.Info.BossBar is { } boss ? boss.Dead ? " · ✔" : $" · {L.T("boss", "Boss")} {Fmt.Pct(boss.Fraction)}" : "");
            return EmptyText() ?? L.T("Ready", "Bereit");
        }

        /// <summary>Test of the windows (DPSMETER_TEST_SHOT=folder, replay only): when the replay is done, the meter and the
        /// analysis window are drawn into PNG files and the program ends.</summary>
        private readonly string? _testShot = Environment.GetEnvironmentVariable("DPSMETER_TEST_SHOT");
        private int _shotState;

        private void TestShot()
        {
            if (_testShot is null || _host.ReplayName is null || !_host.ReplayFinished) return;
            if (_shotState++ == 0)
            {
                OpenAnalysis(AnalysisCanvas.PullsTab);
                return;
            }
            if (_shotState < 8) return; // let it paint
            Directory.CreateDirectory(_testShot);
            foreach (var (form, name) in new (Form?, string)[] { (Meter, "test-meter.png"), (_analysis, "test-analysis.png") })
            {
                if (form is null) continue;
                using var bmp = new Bitmap(form.Width, form.Height);
                form.DrawToBitmap(bmp, new Rectangle(Point.Empty, form.Size));
                bmp.Save(Path.Combine(_testShot, name));
            }
            _host.Exit();
        }

        // the core ticks the engine (also while the meter is off)
        private void OnTick()
        {
            TestShot();
            ApplyVisibility();
        }

        private const long ShowAfterFightMs = 30_000;
        private long _fightSeenMs = long.MinValue / 2, _peekUntilMs = Environment.TickCount64 + ShowAfterFightMs;
        /// <summary>The details were open when a game menu hid the meter: back with it.</summary>
        private bool _detailBack;

        /// <summary>Shown unless hidden with Ctrl+Alt+D; with "only during fights" also hidden outside fights (30 s after
        /// the last one, Ctrl+Alt+D shows it for 30 s), and hidden while a game menu is open (kit option).</summary>
        private void ApplyVisibility()
        {
            var now = Environment.TickCount64;
            if (Engine.InFight) _fightSeenMs = now;
            var fights = !_settings.OnlyInFights || now - _fightSeenMs < ShowAfterFightMs || now < _peekUntilMs || _detail.Visible;
            var menu = KitOverlays.Hidden && !_menu.Visible;
            var show = !_settings.Hidden && fights && !menu;
            if (show == Meter.Visible) return;
            if (show)
            {
                Meter.Show();
                Meter.Refresh(force: true);
                if (_detailBack) _detail.Show();
                _detailBack = false;
            }
            else
            {
                Meter.Hide();
                _detailBack = menu && _detail.Visible;
                _detail.Hide();
            }
        }

        // ----- actions -----------------------------------------------------------------------------------------------

        public void ToggleMeter()
        {
            if (Meter.Visible)
            {
                Meter.Hide();
                _detail.Hide();
                _peekUntilMs = 0;
            }
            else
            {
                Meter.Show();
                Meter.Refresh(force: true);
                _peekUntilMs = Environment.TickCount64 + ShowAfterFightMs; // "only during fights": a look in between
            }
            _settings.Hidden = !Meter.Visible;
        }

        internal void ToggleOnlyInFights()
        {
            _settings.OnlyInFights = !_settings.OnlyInFights;
            _peekUntilMs = Environment.TickCount64 + ShowAfterFightMs; // not gone the moment it is switched on
            _settings.Save();
        }

        /// <summary>DPS test on a dummy (0 = cancel): the meter follows it.</summary>
        private void StartTest(int seconds)
        {
            Engine.StartTest(seconds);
            Meter.FightId = MeterEngine.Follow;
            if (seconds > 0 && !Meter.Visible) ToggleMeter();
            Meter.Refresh(force: true);
        }

        /// <summary>A finished DPS test: kept on screen (the next hits would start a new fight), a new best is saved.</summary>
        private void TestFinished(int fight, int seconds, int cls, double dps, long power)
        {
            if (_host.Live) TestLog.Add(DateTime.UtcNow, seconds, cls, power, dps); // not the tests of a replay
            void Apply()
            {
                var key = $"{seconds}/{cls}";
                if (cls > 0 && dps > _settings.TestBests.GetValueOrDefault(key))
                {
                    _settings.TestBests[key] = dps;
                    _settings.Save();
                    Meter.NewBestFight = fight;
                }
                Meter.FightId = fight;
                Meter.Refresh(force: true);
            }
            if (Meter.IsHandleCreated) Meter.BeginInvoke(Apply);
            else Apply();
        }

        /// <summary>Sends the DPS test results not shared yet to the guild's admin (class, CP, length, DPS, time; no names).</summary>
        private async Task ShareTests()
        {
            var lines = TestLog.Unsent();
            if (lines.Count == 0) return;
            if (MessageBox.Show($"Send your {lines.Count} new DPS test result(s) to the guild's admin?\n\n" +
                                "Sent: length of the test, class, CP, DPS and the time. No names.\n\n" +
                                "They help to see what each class does at its CP.", "Share DPS test results",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            var data = Encoding.UTF8.GetBytes(string.Join("\n", lines) + "\n");
            var result = await Task.Run(() => KitShare.SendAsync("dps-tests", [("dps-tests.jsonl", data)]));
            if (result.Code is { } code)
            {
                TestLog.MarkSent(lines.Count);
                _host.Notify("DPS test results shared", $"{lines.Count} result(s) sent (code {code}). Thank you!");
            }
            else _host.Notify("DPS test results not sent", result.Error ?? "", ToolTipIcon.Warning);
        }

        private void NewFight()
        {
            Engine.Split();
            Meter.FightId = MeterEngine.Follow;
            Meter.Refresh(force: true);
        }

        private const string ClickThroughNote = "Clicks go through the DPS meter to the game. Ctrl+Alt+L switches this off.";

        /// <summary>Fixed in place: no moving or resizing, everything else on the meter still works.</summary>
        internal void ToggleLock()
        {
            _settings.Locked = !_settings.Locked;
            Meter.ApplyLock();
            _settings.Save();
        }

        internal void ToggleClickThrough()
        {
            _settings.ClickThrough = !_settings.ClickThrough;
            Meter.ApplyLock();
            _settings.Save();
            if (_settings.ClickThrough) _host.Notify(L.AppName, ClickThroughNote, ToolTipIcon.None);
        }

        private void CopySummary()
        {
            if (Meter.CurrentView is not { Rows.Count: > 0 } v) return;
            var sb = new StringBuilder();
            sb.Append($"{v.Info.Title}");
            if (v.Info.Zone.Length > 0) sb.Append($" ({v.Info.Zone})");
            var buffs = v.Mode == Mode.Buffs;
            var debuffs = v.Mode == Mode.Debuffs;
            sb.Append($" – {Fmt.Duration(v.Info.DurationMs)} – {MeterForm.ModeName(v.Mode)}" +
                      (buffs ? L.T(" (party damage under their buffs)", " (Gruppenschaden unter ihren Buffs)")
                          : debuffs ? L.T(" (uptime on the boss)", " (Uptime am Boss)") : $" {Fmt.Short(v.Total)}"));
            if (v.Info.BossBar is { } boss) sb.Append(boss.Dead ? " – ✔" : $" – {L.T("boss", "Boss")} {Fmt.Pct(boss.Fraction)}");
            sb.AppendLine();
            var i = 0;
            foreach (var r in v.Rows.Take(12))
                sb.AppendLine(debuffs
                    ? $"{++i}. {r.Name} ({ClassInfo.Tag(r.Class)}) {Fmt.Pct(r.Share)}"
                    : buffs
                    ? $"{++i}. {r.Name} ({ClassInfo.Tag(r.Class)}) {Fmt.Pct(r.Share)} · {Fmt.Short(r.Value)}"
                    : $"{++i}. {r.Name} ({ClassInfo.Tag(r.Class)}) {Fmt.Short(r.PerSec)}/s · {Fmt.Short(r.Value)} · {Fmt.Pct(r.Share)}");
            try
            {
                Clipboard.SetText(sb.ToString().TrimEnd());
                _host.Notify(L.AppName, L.T("Summary copied.", "Zusammenfassung kopiert."), ToolTipIcon.None);
            }
            catch (ExternalException) { }
        }

        /// <summary>A NotMeter board arrived (pool thread): the meter, the details and the analysis show the ranks.</summary>
        private void WorldwideArrived()
        {
            if (Meter.IsDisposed || !Meter.IsHandleCreated) return;
            Meter.BeginInvoke(() =>
            {
                if (Meter.IsDisposed) return;
                Meter.Refresh(force: true);
                _detail.Invalidate(true);
                _analysis?.WorldwideArrived();
            });
        }

        public void OpenAnalysis(int tab)
        {
            if (_analysis is null || _analysis.IsDisposed)
            {
                _analysis = new AnalysisForm(Engine, _settings, _history);
                _analysis.FormClosed += (_, _) => _analysis = null;
            }
            _analysis.ShowTab(tab);
        }

        private void SaveSoon()
        {
            _saveTimer ??= new System.Windows.Forms.Timer { Interval = 800 };
            _saveTimer.Stop();
            _saveTimer.Tick -= SaveNow;
            _saveTimer.Tick += SaveNow;
            _saveTimer.Start();
        }

        private void SaveNow(object? sender, EventArgs e)
        {
            _saveTimer?.Stop();
            Meter.SaveBounds();
            _detail.SaveBounds();
            _settings.Save();
        }

        // ----- menu --------------------------------------------------------------------------------------------------

        /// <summary>The meter's commands and settings: in its own menu (☰ and right-click) and in the kit's tray menu.</summary>
        /// <summary>A setting changed in the menu: meter, details and analysis show it.</summary>
        public void SettingsChanged()
        {
            _icons.Enabled = _settings.SkillIcons;
            Meter.ApplySettings();
            _detail.ApplySettings();
            _analysis?.WorldwideArrived();
        }

        public void FillMenu(ToolStripItemCollection items, bool forTray)
        {
            items.Clear();
            var renderer = _menu.Renderer;
            ToolStripMenuItem Item(string text, Action action, bool check = false, string? keys = null)
            {
                var item = new ToolStripMenuItem(text) { Checked = check, ShortcutKeyDisplayString = keys };
                item.Click += (_, _) => action();
                return item;
            }

            items.Add(Item(Meter.Visible ? L.T("Hide meter", "Meter ausblenden") : L.T("Show meter", "Meter anzeigen"), ToggleMeter,
                keys: L.T("Ctrl+Alt+D", "Strg+Alt+D")));
            items.Add(Item(L.T("New fight", "Neuer Kampf"), NewFight, keys: L.T("Ctrl+Alt+N", "Strg+Alt+N")));
            var test = new ToolStripMenuItem("DPS test on a dummy");
            var armed = Engine.TestArmed;
            foreach (var s in new[] { 60, 120 })
                test.DropDownItems.Add(Item($"{s} seconds (starts with your first hit)", () => StartTest(s), armed == s));
            test.DropDownItems.Add(Item("Cancel the test", () => StartTest(0)));
            test.DropDownItems.Add(new ToolStripSeparator());
            var unsent = TestLog.Unsent().Count;
            var share = Item(unsent > 0 ? $"Share my results with the guild ({unsent} new) …" : "Share my results with the guild (none new)",
                () => _ = ShareTests());
            share.Enabled = unsent > 0;
            test.DropDownItems.Add(share);
            if (test.DropDown is ToolStripDropDownMenu testMenu)
            {
                testMenu.ShowImageMargin = false;
                testMenu.ShowCheckMargin = true;
            }
            if (!forTray) test.DropDown.Renderer = renderer;
            items.Add(test);
            items.Add(Item(L.T("Clear all fights", "Alle Kämpfe löschen"), () =>
            {
                Engine.Reset();
                Meter.FightId = MeterEngine.Follow;
                _detail.Hide();
                Meter.Refresh(force: true);
            }));
            items.Add(Item(L.T("Copy summary", "Zusammenfassung kopieren"), CopySummary));
            items.Add(new ToolStripSeparator());
            items.Add(Item(L.T("Raid analysis (pull by pull, strengths and weaknesses) …", "Raid-Auswertung (Pull für Pull, Stärken und Schwächen) …"),
                () => OpenAnalysis(AnalysisCanvas.PullsTab)));
            items.Add(Item(L.T("History and personal bests …", "Verlauf und Bestzeiten …"), () => OpenAnalysis(3)));
            items.Add(new ToolStripSeparator());
            _module.FillSettings(items, this, forTray, renderer);
            if (forTray) return;
            items.Add(new ToolStripSeparator());
            items.Add(Item("Errors Daeva Kit …", _host.ShowHub));
            items.Add(Item(L.T("Switch the DPS meter off", "DPS-Meter ausschalten"), () => _host.Disable(_module.Id)));
        }

        public void Dispose()
        {
            // the engine keeps counting in the core; only the windows go
            Engine.TestFinished -= TestFinished;
            NotMeterData.Shared.Changed -= WorldwideArrived;
            try
            {
                _timer.Stop();
                Meter.SaveBounds();
                _detail.SaveBounds();
                _settings.Save();
                _core.SaveNames();
                _analysis?.Close();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                ErrorLog.Write("exit", ex);
            }
            _timer.Dispose();
            _saveTimer?.Dispose();
            _hotkeys.Dispose();
            Meter.Dispose();
            _detail.Dispose();
            _icons.Dispose();
            _menu.Dispose();
        }
    }
}

/// <summary>Global hotkeys Ctrl+Alt+key (a key another program already took is silently left out).</summary>
internal sealed class HotkeyWindow : NativeWindow, IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_NOREPEAT = 0x4000;
    private readonly Dictionary<int, Action> _actions = new();

    public HotkeyWindow() => CreateHandle(new CreateParams());

    public void Register(int id, char key, Action action)
    {
        if (RegisterHotKey(Handle, id, MOD_ALT | MOD_CONTROL | MOD_NOREPEAT, key)) _actions[id] = action;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY && _actions.TryGetValue((int)m.WParam, out var action)) action();
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        foreach (var id in _actions.Keys) UnregisterHotKey(Handle, id);
        DestroyHandle();
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
