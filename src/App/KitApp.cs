using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using CubeRadar.Cli;
using CubeRadar.Core.Capture;
using CubeRadar.Core.Dump;
using CubeRadar.Core.Protocol;
using DaevaKit.Kit;
using DpsMeter.App;
using DpsMeter.Meter;
using DpsMeter.Protocol;
using Microsoft.Win32;
using SharpPcap;

namespace DaevaKit;

/// <summary>
/// The kit: one capture (or replay) whose packets go to every switched-on module, the tray icon, the kit window and the
/// updater. Modules are started and stopped on the UI thread; the capture thread only calls the running ones.
/// </summary>
internal sealed class KitApp : ApplicationContext, IKitHost, IHubHost
{
    /// <summary>Held while the live kit runs: one at a time, and the update installer waits for it.</summary>
    public const string LiveMutex = "ErrorsDaevaKit.Live";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "ErrorsDaevaKit";

    private readonly KitSettings _settings;
    private readonly ReplayRequest? _replay;
    private readonly ReplayClock _clock;
    private readonly IKitModule[] _modules;
    private readonly List<IKitModule> _running = new();
    /// <summary>Modules that get every packet, switched on or off (<see cref="IKitCollector"/>).</summary>
    private readonly List<IKitCollector> _collectors = new();
    private readonly object _gate = new();
    private readonly Control _ui = new();
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _menu;
    private readonly HubForm _hub;
    private readonly QuickBar _bar;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly DumpSession _session;
    private readonly PingMeter _ping = new();
    private readonly CancellationTokenSource _cts = new();
    private LiveSniffer? _sniffer;
    private Updater? _updater;
    private volatile string _capture = "starting";
    private volatile bool _connected;
    /// <summary>Does the opcode table still fit the game (a patch may move the opcodes)?</summary>
    private readonly OpcodeHealth _health = new();
    private bool _healthTold;
    /// <summary>The zone the game loaded last (0: none yet).</summary>
    private volatile uint _zone;
    /// <summary>Overlays: is a game menu open (every 150 ms, live only)?</summary>
    private readonly GameMenuWatch _menuWatch = new();
    private System.Windows.Forms.Timer? _overlayTimer;
    private KitHotkeys? _hotkeys;
    private bool _exiting;

    public static int Run(KitSettings settings, ReplayRequest? replay, bool afterUpdate, bool minimized)
    {
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => KitLog.Write("UI", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => KitLog.Write("crash", (Exception)e.ExceptionObject);

        using var single = new Mutex(true, replay is null ? LiveMutex : "ErrorsDaevaKit.Replay." + Environment.ProcessId, out var first);
        if (!first)
        {
            MessageBox.Show("The Daeva Kit is already running (icon in the notification area, bottom right).", KitText.AppName, MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return 1;
        }
        if (replay is null && !LiveSniffer.IsNpcapInstalled())
        {
            var answer = MessageBox.Show("Npcap is not installed. The Daeva Kit uses it to read the network traffic of Aion 2 " +
                    "(read only, like Wireshark).\n\nOpen npcap.com now? Run the installer with its default options, then start the kit again.",
                KitText.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (answer == DialogResult.Yes) KitText.Open("https://npcap.com/#download");
            return 3;
        }
        if (replay is not null && !File.Exists(replay.File))
        {
            MessageBox.Show("File not found: " + replay.File, KitText.AppName, MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return 2;
        }
        if (replay is null)
        {
            CloseOldPrograms();
            // the radar overlay sees Alt in the game (which runs as administrator) only with admin rights
            if (settings.Enabled("radar", false) && !Elevation.IsElevated && RadarModule.WantsAdmin())
            {
                single.ReleaseMutex();
                if (Elevation.TryRestartElevated(Environment.GetCommandLineArgs().Skip(1))) return 0;
                if (!single.WaitOne(0)) return 1;
            }
        }
        using var kit = new KitApp(settings, replay, afterUpdate, minimized);
        Application.Run(kit);
        return 0;
    }

    /// <summary>The former single programs read the same traffic and take the same hotkeys: offer to close them.</summary>
    private static void CloseOldPrograms()
    {
        var names = new (string Process, string Label)[]
        {
            ("DpsMeter", "DPS-Meter"), ("RaidAnsager", "Raid-Ansager"), ("Cube Radar", "Cube Radar"), ("cuberadar", "Cube Radar"),
        };
        var found = names.SelectMany(n => Process.GetProcessesByName(n.Process).Select(p => (p, n.Label))).ToList();
        if (found.Count == 0) return;
        var list = string.Join(", ", found.Select(f => f.Label).Distinct());
        var answer = MessageBox.Show($"These programs are still running: {list}.\n\nThe Daeva Kit replaces them (they would read the same traffic and take " +
                "the same hotkeys). Close them now?",
            KitText.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;
        // the radar closes properly on its quit signal; the others have no window to close, they are ended
        try
        {
            if (EventWaitHandle.TryOpenExisting(@"Local\CubeRadar.Quit", out var quit))
                using (quit)
                    quit.Set();
        }
        catch (UnauthorizedAccessException) { }
        foreach (var (p, _) in found)
        {
            try
            {
                if (!p.ProcessName.Contains("radar", StringComparison.OrdinalIgnoreCase) || !p.WaitForExit(5000)) p.Kill();
                p.WaitForExit(5000);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            finally
            {
                p.Dispose();
            }
        }
    }

    private KitApp(KitSettings settings, ReplayRequest? replay, bool afterUpdate, bool minimized)
    {
        _settings = settings;
        _replay = replay;
        _ui.CreateControl();
        _clock = new ReplayClock(live: replay is null);
        _buffs.LoadSeen(KitPaths.BuffsSeen);
        _cooldowns.LoadSeen(KitPaths.CooldownsSeen);
        var meter = new MeterModule();
        _modules = [meter, new RaidAnsager.App.AnsagerModule(), new RadarModule(), new PingModule(settings),
            new ChecklistModule(), new PartyModule(settings, _party), new CombatTextModule(settings, () => meter.Engine),
            new BuffAlertsModule(settings, _buffs), new CooldownsModule(settings, _cooldowns)];

        // the kit's own look at the traffic: is the game connected, and the ping
        _session = new DumpSession(OpcodeBook.Empty, new DumpOptions { WriteHeartbeats = false }, jsonlPath: null);
        var pong = new List<GameEvent>();
        _session.Tap = (GameFlow flow, in FrameMeta meta, ReadOnlySpan<byte> body) =>
        {
            var kind = Op.KindOf(meta.Opcode);
            _health.OnFrame(meta.Opcode, kind);
            _counters.Flush(flow.TimeMs);
            if (kind == Frame.Zone && body.Length >= 4) _zone = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(body);
            if (CatchUpBuffer.Wants(kind)) _catchUp.OnFrame(kind, meta.Opcode, body, flow.TimeMs);
            if (PartyTracker.Wants(kind)) _party.OnFrame(kind, body, flow.TimeMs);
            var buffs = BuffTracker.Wants(kind);
            if (buffs || CooldownTracker.Wants(kind))
            {
                _buffEvents.Clear();
                CombatDecoder.Decode(meta.Opcode, body, flow.TimeMs, _buffEvents);
                foreach (var e in _buffEvents)
                {
                    if (buffs) _buffs.OnEvent(e);
                    _cooldowns.OnEvent(e);
                }
            }
            else if (kind == Frame.Heartbeat && body.Length == 8)
                _buffs.OnServerTime(System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(body), flow.TimeMs);
            else if (kind == Frame.Cooldowns && DpsMeter.Meter.Cooldowns.TryRead(body, out var cooldowns))
                _cooldowns.OnCooldowns(cooldowns, flow.TimeMs);
            else if (kind == Frame.Charges && DpsMeter.Meter.Charges.TryRead(body, out var charges))
                _cooldowns.OnCharges(charges, flow.TimeMs);
            if (kind is Frame.SelfInfo or Frame.CombatPower)
            {
                OnCharacter(kind, body);
                return;
            }
            if (kind is Frame.Counters or Frame.Counter)
            {
                _counters.OnFrame(kind == Frame.Counters, body, flow.TimeMs);
                return;
            }
            if (kind == Frame.Pets)
            {
                _counters.OnPets(body, flow.TimeMs);
                return;
            }
            if (kind == Frame.Shop)
            {
                _counters.OnShop(body, flow.TimeMs);
                return;
            }
            if (kind is Frame.KinahToday or Frame.AbyssPoints or Frame.DutyBoard or Frame.Supply)
            {
                _counters.OnDaily(kind switch
                {
                    Frame.KinahToday => DailyKind.KinahToday,
                    Frame.AbyssPoints => DailyKind.AbyssPoints,
                    Frame.DutyBoard => DailyKind.DutyBoard,
                    _ => DailyKind.Supply,
                }, body, flow.TimeMs);
                return;
            }
            if (kind is Frame.PetSouls or Frame.PetLevel or Frame.PetSoulsUsed)
            {
                _counters.OnPetChange(kind switch
                {
                    Frame.PetSouls => PetChange.Souls,
                    Frame.PetLevel => PetChange.Level,
                    _ => PetChange.SoulsUsed,
                }, body, flow.TimeMs);
                return;
            }
            if (kind != Frame.Pong || !Live) return;
            pong.Clear();
            CombatDecoder.Decode(meta.Opcode, body, flow.TimeMs, pong);
            foreach (var e in pong)
                if (e is PongEvent p) _ping.OnPong(p.Echoed);
        };
        _session.FlowLocked += _ => _connected = true;
        Op.Changed += () =>
        {
            _health.Reset();
            _healthTold = false;
        };

        _menu = Theme.Menu();
        _menu.Opening += (_, _) => BuildMenu();
        _tray = new NotifyIcon
        {
            Icon = AppIcon(SystemInformation.SmallIconSize.Width),
            Text = KitText.AppName,
            Visible = true,
            ContextMenuStrip = _menu,
        };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) ShowHub();
        };
        _hub = new HubForm(this, _modules, _settings);
        _bar = new QuickBar(this, _modules, _settings);
        KitOverlays.Snap = _settings.SnapOverlays;
        KitOverlays.HideInMenus = _settings.HideOverlaysInMenus;
        KitOverlays.Register(new KitOverlay
        {
            Id = "bar", Name = "Quick bar", Form = _bar, Home = _bar.Home, Save = _bar.SavePosition, HidesItself = true,
        });

        // modules that read the game also while they are off (a replay with --only: just the modules asked for)
        foreach (var m in _modules)
        {
            if (m is not IKitCollector c || replay?.Only is { } some && !some.Contains(m.Id, StringComparer.OrdinalIgnoreCase)) continue;
            try
            {
                c.Prepare(this);
                _collectors.Add(c);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                KitLog.Write("prepare " + m.Id, ex);
            }
        }
        var switchedOn = _modules.Where(m => replay?.Only is { } only
            ? only.Contains(m.Id, StringComparer.OrdinalIgnoreCase)
            : _settings.Enabled(m.Id, DefaultOn(m.Id))).ToList();
        if (replay is not null && Environment.GetEnvironmentVariable("DAEVAKIT_TEST_LATE_START") == "1")
        {
            // test of a replay: the modules come on only when it is over, like a meter switched on in the middle of a
            // fight; what the collectors read in the background must be there
            var wait = new System.Windows.Forms.Timer { Interval = 250 };
            wait.Tick += (_, _) =>
            {
                if (!_clock.Finished) return;
                wait.Dispose();
                foreach (var m in switchedOn) StartModule(m, announce: false);
                _hub.RefreshCards();
            };
            wait.Start();
        }
        else
            foreach (var m in switchedOn)
                StartModule(m, announce: false);

        if (replay is null)
        {
            _sniffer = new LiveSniffer(new LiveSnifferOptions());
            _sniffer.PacketArrived += (raw, dev) => OnPacket(raw, dev.Name, LiveSniffer.Describe(dev));
            _sniffer.StatusChanged += s => _capture = s;
            _sniffer.Start();
            if (afterUpdate)
                Notify($"Updated to version {Program.Version}",
                    "What's new: see the releases page.");
            if (Environment.ProcessPath is { } exe && Updater.Allowed(exe)) StartUpdater(exe);
        }
        else
        {
            _capture = "replay";
            _ = Task.Run(() => Replay(replay), _cts.Token).ContinueWith(t =>
            {
                if (t.Exception is { } ex) KitLog.Write("replay", ex);
                _clock.Finished = true;
            }, TaskScheduler.Default);
        }

        _timer = new System.Windows.Forms.Timer { Interval = 1000 };
        _timer.Tick += (_, _) => OnTick();
        _timer.Start();

        if (replay is null)
        {
            // a game menu open? (for hiding the overlays in menus, and the Black Cloud Merchant's list)
            _overlayTimer = new System.Windows.Forms.Timer { Interval = 150 };
            _overlayTimer.Tick += (_, _) =>
                KitOverlays.SetMenuOpen(_menuWatch.Poll(GameFront.GameInFront(), Environment.TickCount64));
            _overlayTimer.Start();
            _hotkeys = new KitHotkeys();
            for (var i = 0; i < LayoutNames.Length; i++)
            {
                var name = LayoutNames[i];
                _hotkeys.Register(100 + i, Keys.F1 + i, () => UseLayout(name));
            }
            _hotkeys.Register(110, Keys.Home, ResetOverlayPositions);
        }

        if (replay is not null || (!minimized && _settings.ShowWindowAtStart)) _hub.Show();
        if (replay is not null && Environment.GetEnvironmentVariable("DAEVAKIT_TEST_SHOT") is { Length: > 0 } shot) TestShot(shot);
    }

    /// <summary>For tests of a replay: a picture of the kit window after a few seconds, then quit.</summary>
    private void TestShot(string path)
    {
        var seconds = int.TryParse(Environment.GetEnvironmentVariable("DAEVAKIT_TEST_DELAY"), out var s) ? s : 8;
        var timer = new System.Windows.Forms.Timer { Interval = seconds * 1000 };
        timer.Tick += (_, _) =>
        {
            timer.Dispose();
            try
            {
                _hub.RefreshCards();
                _hub.Update();
                using var bmp = new Bitmap(_hub.Width, _hub.Height);
                _hub.DrawToBitmap(bmp, new Rectangle(Point.Empty, _hub.Size)); // the window may be behind others
                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                _bar.UpdateState(false);
                using var bar = new Bitmap(_bar.Width, _bar.Height);
                _bar.DrawToBitmap(bar, new Rectangle(Point.Empty, _bar.Size));
                bar.Save(Path.ChangeExtension(path, null) + "-bar.png", System.Drawing.Imaging.ImageFormat.Png);
                // the overlays the kit knows (snapping, layouts, reset), with their places
                File.WriteAllLines(Path.ChangeExtension(path, null) + "-overlays.txt",
                    KitOverlays.All.Select(o => $"{o.Id}\t{o.Name}\t{o.Form.Bounds}\tvisible={o.Form.Visible}\thome={o.Home()}"));
                foreach (var o in KitOverlays.All.Where(o => o.Form.Visible && o.Form.Width > 0 && o.Form.Height > 0))
                {
                    using var pic = new Bitmap(o.Form.Width, o.Form.Height);
                    o.Form.DrawToBitmap(pic, new Rectangle(Point.Empty, o.Form.Size));
                    pic.Save(Path.ChangeExtension(path, null) + $"-{o.Id}.png", System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                KitLog.Write("test shot", ex);
            }
            ExitThread();
        };
        timer.Start();
    }

    private static bool DefaultOn(string id) => id is "meter" or "ansager";

    public static Icon AppIcon(int size)
    {
        using var s = typeof(KitApp).Assembly.GetManifestResourceStream("daevakit.ico");
        return s is null ? SystemIcons.Application : new Icon(s, size, size);
    }

    // ----- packets ---------------------------------------------------------------------------------------------------

    private void OnPacket(RawCapture raw, string iface, string? desc)
    {
        try
        {
            _session.OnPacket(raw, iface, desc);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            KitLog.Write("packet", ex);
        }
        lock (_gate)
        {
            foreach (var c in _collectors)
            {
                try
                {
                    c.Collect(raw, iface, desc);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    KitLog.Write("packet " + ((IKitModule)c).Id, ex);
                }
            }
            foreach (var m in _running)
            {
                try
                {
                    m.OnPacket(raw, iface, desc);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    KitLog.Write("packet " + m.Id, ex); // one module's bad packet must not stop the others
                }
            }
        }
    }

    private void Replay(ReplayRequest r)
    {
        var real = Stopwatch.StartNew();
        long? first = null;
        var started = r.From <= 0;
        CaptureFileSource.ReadAll(r.File, raw =>
        {
            var ms = (long)raw.Timeval.Seconds * 1000 + (long)raw.Timeval.MicroSeconds / 1000;
            if (first is null)
            {
                first = ms;
                _clock.Start(ms, r.Speed);
            }
            // --from: everything before it at once, then in real time from there
            var start = first.Value + (long)(Math.Max(0, r.From) * 1000);
            if (!started && ms >= start)
            {
                started = true;
                real.Restart();
                _clock.Start(start, r.Speed);
            }
            if (started && r.Speed > 0)
            {
                var wait = (ms - start) / r.Speed - real.ElapsedMilliseconds;
                if (wait > 1) _cts.Token.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(Math.Min(wait, 60_000)));
            }
            OnPacket(raw, "replay", null);
        }, _cts.Token);
    }

    // ----- modules ---------------------------------------------------------------------------------------------------

    /// <summary>The modules as the kit has them, not started (pictures and checks).</summary>
    public static IKitModule[] PreviewModules(KitSettings settings)
    {
        var meter = new MeterModule();
        return [meter, new RaidAnsager.App.AnsagerModule(), new RadarModule(), new PingModule(settings), new ChecklistModule(),
            new PartyModule(settings, new PartyTracker()), new CombatTextModule(settings, () => meter.Engine),
            new BuffAlertsModule(settings, new BuffTracker()), new CooldownsModule(settings, new CooldownTracker())];
    }

    public bool IsRunning(IKitModule m)
    {
        lock (_gate) return _running.Contains(m);
    }

    public void SetEnabled(IKitModule m, bool on)
    {
        if (on == IsRunning(m)) return;
        if (on) StartModule(m, announce: true);
        else StopModule(m);
        if (_replay is null)
        {
            _settings.Modules[m.Id] = on;
            _settings.Save();
        }
        _hub.RefreshCards();
        _bar.UpdateState(false);
    }

    private void StartModule(IKitModule m, bool announce)
    {
        try
        {
            m.Start(this);
            lock (_gate) _running.Add(m);
            if (announce && m.Id == "radar" && !Elevation.IsElevated && RadarModule.WantsAdmin())
                Notify(m.Name, "The radar wants admin rights to see Alt in the game: start the kit again (Windows asks).");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            KitLog.Write("start " + m.Id, ex);
            try { m.Stop(); }
            catch (Exception stop) when (stop is not OutOfMemoryException) { KitLog.Write("stop " + m.Id, stop); }
            Notify(KitText.AppName, $"{m.Name} could not start: {ex.Message}",
                ToolTipIcon.Error);
        }
    }

    private void StopModule(IKitModule m)
    {
        lock (_gate) _running.Remove(m); // no packet reaches it any more
        try
        {
            m.Stop();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            KitLog.Write("stop " + m.Id, ex);
        }
    }

    // ----- IKitHost --------------------------------------------------------------------------------------------------

    public bool Live => _replay is null;

    public string? ReplayName => _replay is null ? null : Path.GetFileName(_replay.File);

    public bool ReplayFinished => _clock.Finished;

    public long Now() => _clock.Now();

    public bool Connected => _connected;

    public double PingMs => _ping.Ms;

    private volatile KitCharacter? _character;
    private long _ownPower;

    public KitCharacter? Character => _character;

    /// <summary>Own record (name, class from the job byte, CP) and own CP updates: who is logged in (capture thread).</summary>
    private void OnCharacter(Frame kind, ReadOnlySpan<byte> body)
    {
        if (kind == Frame.CombatPower)
        {
            var cp = PowerMessages.OfPowerFrame(body);
            if (cp <= 0) return;
            _ownPower = cp;
            if (_character is { } c) _character = c with { Power = cp };
            return;
        }
        if (!PlayerMessages.TryParseIdentity(body, isSelf: true, out var who)) return;
        var old = _character?.Name == who.Name ? _character : null;
        var cls = ClassInfo.FromJob((int)(who.PcId & 0xFF));
        var power = PowerMessages.OfSelf(body);
        if (power <= 0) power = _ownPower > 0 ? _ownPower : old?.Power ?? 0;
        _character = new KitCharacter(who.Name, cls > 0 ? cls : old?.Class ?? 0, power);
        _counters.OnSelf(who.Name, _clock.Now());
    }

    // ----- frames for modules switched on later (names and CP come only at a zone change) ------------------------------

    private readonly CatchUpBuffer _catchUp = new();

    public IReadOnlyList<KitFrame> CatchUp() => _catchUp.Frames();

    /// <summary>The game's counters (entries, tickets, Odyle energy) of the character logged in.</summary>
    private readonly CounterTracker _counters = new();

    /// <summary>The user's party and force (the party list), kept the whole time like the counters.</summary>
    private readonly PartyTracker _party = new();

    /// <summary>The own buffs and their stacks (the buff alerts), kept the whole time like the party.</summary>
    private readonly BuffTracker _buffs = new();

    /// <summary>The own skills' cooldowns and uses (the cooldown icons), kept the whole time like the buffs.</summary>
    private readonly CooldownTracker _cooldowns = new();

    /// <summary>Events of one frame for <see cref="_buffs"/> and <see cref="_cooldowns"/> (capture thread only).</summary>
    private readonly List<GameEvent> _buffEvents = new();

    public KitCounters? Counters => _counters.Current;

    public uint Zone => _zone;

    public IReadOnlyList<KitCounters> AllCounters => _counters.All;

    public bool CaptureProblem
    {
        get
        {
            var s = _capture;
            return s.StartsWith("Npcap", StringComparison.Ordinal) || s.StartsWith("capture error", StringComparison.Ordinal) ||
                   s.StartsWith("no Npcap adapter", StringComparison.Ordinal) || OpcodesOutdated;
        }
    }

    /// <summary>The game talks, but the kit knows hardly any of its frames: a game patch moved the opcodes, and the
    /// modules see nothing until a new table comes (from GitHub, by itself).</summary>
    public bool OpcodesOutdated => _replay is null && _connected && _health.Outdated;

    /// <summary>Share of the game's frames (heartbeats not counted) the opcode table knows, NaN before the first.</summary>
    public double KnownShare => _health.KnownShare;

    /// <summary>The capture state in the current language.</summary>
    public string CaptureStatus
    {
        get
        {
            if (_replay is not null)
                return _clock.Finished
                    ? "replay finished"
                    : $"replay ×{_replay.Speed:0.#}: " + ReplayName;
            var s = _capture;
            return s switch
            {
                "starting" => "starting …",
                "stopped" => "stopped",
                "AION 2 is not running" => "Aion 2 is not running",
                "waiting for the game to connect" => "waiting for the game connection",
                _ when s.StartsWith("AION 2 not running", StringComparison.Ordinal) => "Aion 2 is not running",
                _ when s.StartsWith("no game connection", StringComparison.Ordinal) => "no game connection",
                _ when s.StartsWith("capturing on", StringComparison.Ordinal) && OpcodesOutdated =>
                    "packets unknown: game patch? waiting for a new packet table",
                _ when s.StartsWith("capturing on", StringComparison.Ordinal) =>
                    (_connected ? "connected (" : "reading (") + s["capturing on ".Length..] + ")",
                _ when s.StartsWith("Npcap is not installed", StringComparison.Ordinal) => "Npcap missing (npcap.com)",
                _ when s.StartsWith("capture error", StringComparison.Ordinal) =>
                    "capture error: " + s["capture error: ".Length..],
                _ when s.StartsWith("no Npcap adapter", StringComparison.Ordinal) =>
                    "no network adapter carries the game connection (VPN?)",
                _ => s,
            };
        }
    }

    public void Notify(string title, string text, ToolTipIcon icon = ToolTipIcon.Info) => OnUi(() =>
    {
        if (!_exiting) _tray.ShowBalloonTip(5000, title, text, icon);
    });

    public void ShowHub() => OnUi(() =>
    {
        if (_exiting) return;
        _hub.RefreshCards();
        _hub.Show();
        if (_hub.WindowState == FormWindowState.Minimized) _hub.WindowState = FormWindowState.Normal;
        _hub.Activate();
    });

    public void Exit() => OnUi(ExitThread);

    /// <summary>After a card action: states and buttons may have changed.</summary>
    public void RefreshHub() => OnUi(() =>
    {
        if (!_exiting && _hub.Visible) _hub.RefreshCards();
    });

    public void Disable(string moduleId) => OnUi(() =>
    {
        if (_modules.FirstOrDefault(m => m.Id == moduleId) is { } m) SetEnabled(m, false);
    });

    private void OnUi(Action action)
    {
        if (_ui.IsDisposed) return;
        if (_ui.InvokeRequired) _ui.BeginInvoke(action);
        else action();
    }

    // ----- tray, settings --------------------------------------------------------------------------------------------

    private void OnTick()
    {
        var text = KitText.AppName + (_replay is not null ? " – " + ReplayName : _connected ? " – connected" : "");
        if (_tray.Text != text) _tray.Text = text.Length > 63 ? text[..63] : text;
        if (OpcodesOutdated && !_healthTold)
        {
            _healthTold = true;
            Notify("Game patch?", "The kit does not know the game's packets any more. Meter, announcer, radar and tracker see " +
                "nothing until a new packet table comes; the kit fetches it by itself when automatic updates are on.",
                ToolTipIcon.Warning);
        }
        if (_hub.Visible) _hub.RefreshStatus();
    }

    private void BuildMenu()
    {
        _menu.Items.Clear();
        ToolStripMenuItem Item(string text, Action action, bool check = false)
        {
            var item = new ToolStripMenuItem(text) { Checked = check };
            item.Click += (_, _) => action();
            return item;
        }
        _menu.Items.Add(new ToolStripMenuItem($"{KitText.AppName} {Program.Version}") { Enabled = false });
        _menu.Items.Add(new ToolStripMenuItem(CaptureStatus) { Enabled = false });
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(Item("Open the kit window", ShowHub));
        _menu.Items.Add(new ToolStripSeparator());
        foreach (var m in _modules)
        {
            var on = IsRunning(m);
            var parent = new ToolStripMenuItem(m.Name) { Checked = on };
            parent.DropDown.Renderer = _menu.Renderer;
            if (parent.DropDown is ToolStripDropDownMenu dd)
            {
                dd.ShowImageMargin = false;
                dd.ShowCheckMargin = true;
            }
            parent.DropDownItems.Add(Item("Switched on", () => SetEnabled(m, !on), on));
            // the module's settings, also while it is off
            var items = new ToolStripMenuItem().DropDownItems; // filled by the module, then moved over
            m.FillMenu(items);
            if (items.Count > 0) parent.DropDownItems.Add(new ToolStripSeparator());
            foreach (var item in items.Cast<ToolStripItem>().ToList()) parent.DropDownItems.Add(item);
            _menu.Items.Add(parent);
        }
        _menu.Items.Add(new ToolStripSeparator());
        var bar = new ToolStripMenuItem("Quick bar");
        bar.DropDown.Renderer = _menu.Renderer;
        FillBarMenu(bar.DropDownItems);
        _menu.Items.Add(bar);
        var overlays = new ToolStripMenuItem("Overlays");
        overlays.DropDown.Renderer = _menu.Renderer;
        FillOverlayMenu(overlays.DropDownItems);
        _menu.Items.Add(overlays);
        _menu.Items.Add(Item("Start with Windows", () => SetAutostart(!Autostart), Autostart));
        FillUpdateMenu(_menu.Items);
        _menu.Items.Add(Item("Report a problem …", () => ReportProblem()));
        _menu.Items.Add(Item("Exit", ExitThread));
        // the submenus get the dark look as well
        foreach (var item in _menu.Items.OfType<ToolStripMenuItem>())
            foreach (var sub in item.DropDownItems.OfType<ToolStripMenuItem>().Where(s => s.HasDropDownItems))
                sub.DropDown.Renderer = _menu.Renderer;
    }

    /// <summary>One line per module for a problem report: on or off (not the status: it can name a fight).</summary>
    public IEnumerable<string> ModuleLines() => _modules.Select(m => $"{m.Name}: {(IsRunning(m) ? "on" : "off")}");

    /// <summary>"Report a problem": a note and the error logs to the guild's admin.</summary>
    public void ReportProblem(IWin32Window? owner = null) => ProblemReport.Show(this, owner);

    /// <summary>The quick bar's options, for the tray menu, the kit window and the bar itself.</summary>
    public void FillBarMenu(ToolStripItemCollection items)
    {
        foreach (var (mode, text) in new[]
                 {
                     (QuickBar.ModeGame, "Show while Aion 2 is in front"), (QuickBar.ModeAlways, "Always show"),
                     (QuickBar.ModeOff, "Hide the quick bar"),
                 })
            items.Add(new ToolStripMenuItem(text, null, (_, _) =>
            {
                _settings.Bar = mode;
                _settings.Save();
            }) { Checked = _settings.Bar == mode });
        items.Add(new ToolStripSeparator());
        items.Add(new ToolStripMenuItem("Icons only (names when the mouse is on them)", null, (_, _) =>
        {
            _settings.BarIconsOnly = !_settings.BarIconsOnly;
            _settings.Save();
            _bar.ApplyLayout();
        }) { Checked = _settings.BarIconsOnly });
        items.Add(new ToolStripMenuItem("Upright (one below the other, for a screen edge)", null, (_, _) =>
        {
            _settings.BarVertical = !_settings.BarVertical;
            // a place of its own was for the other shape: the new one starts at its home place
            _settings.BarX = _settings.BarY = null;
            _settings.Save();
            _bar.ApplyLayout(turned: true);
        }) { Checked = _settings.BarVertical });
        items.Add(new ToolStripMenuItem(_settings.BarVertical ? "Reset the bar's position (left edge of the screen)"
            : "Reset the bar's position (top of the screen)", null, (_, _) => _bar.ResetPosition()));
    }

    /// <summary>The saved overlay layouts, with their hotkeys Ctrl+Alt+F1 … F3.</summary>
    public static readonly string[] LayoutNames = ["Raid", "Farm", "Stream"];

    /// <summary>The overlays' options and layouts, for the tray menu and the kit window.</summary>
    public void FillOverlayMenu(ToolStripItemCollection items)
    {
        items.Add(new ToolStripMenuItem("Snap to the screen edges and to each other", null, (_, _) =>
        {
            _settings.SnapOverlays = KitOverlays.Snap = !_settings.SnapOverlays;
            _settings.Save();
        }) { Checked = _settings.SnapOverlays });
        items.Add(new ToolStripMenuItem("Hide while a game menu is open (mouse pointer visible)", null, (_, _) =>
        {
            _settings.HideOverlaysInMenus = KitOverlays.HideInMenus = !_settings.HideOverlaysInMenus;
            if (!KitOverlays.HideInMenus) KitOverlays.SetMenuOpen(false); // shows what was hidden
            _settings.Save();
        }) { Checked = _settings.HideOverlaysInMenus });
        items.Add(new ToolStripSeparator());
        for (var i = 0; i < LayoutNames.Length; i++)
        {
            var name = LayoutNames[i];
            var saved = _settings.Layouts.TryGetValue(name, out var layout) && layout.Count > 0;
            var item = new ToolStripMenuItem($"{name} layout");
            item.DropDownItems.Add(new ToolStripMenuItem(saved ? $"Use it now (Ctrl+Alt+F{i + 1})" : "Use it now (not saved yet)", null,
                (_, _) => UseLayout(name)) { Enabled = saved });
            item.DropDownItems.Add(new ToolStripMenuItem($"Save the overlays' places as \"{name}\"", null, (_, _) => SaveLayout(name)));
            items.Add(item);
        }
        items.Add(new ToolStripSeparator());
        items.Add(new ToolStripMenuItem("Reset all positions (Ctrl+Alt+Home)", null, (_, _) => ResetOverlayPositions()));
    }

    private void SaveLayout(string name)
    {
        var places = KitOverlays.Places();
        _settings.Layouts[name] = places;
        _settings.Save();
        Notify($"{name} layout saved", $"The places of {places.Count} overlay(s). Ctrl+Alt+F{Array.IndexOf(LayoutNames, name) + 1} puts them back.");
    }

    private void UseLayout(string name)
    {
        if (!_settings.Layouts.TryGetValue(name, out var layout) || layout.Count == 0)
        {
            Notify($"No {name} layout yet", "Place the overlays, then save them as a layout (kit window → Overlays).");
            return;
        }
        KitOverlays.Apply(layout);
    }

    private void ResetOverlayPositions() => KitOverlays.ResetAll();

    public bool AutoUpdate => _settings.AutoUpdate;

    public bool CanUpdate => _updater is not null;

    public void SetAutoUpdate(bool on)
    {
        _settings.AutoUpdate = on;
        _settings.Save();
    }

    public bool Autostart
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunValue) is string;
        }
    }

    public void SetAutostart(bool on)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (on && Environment.ProcessPath is { } exe) key.SetValue(RunValue, $"\"{exe}\" --minimized");
            else key.DeleteValue(RunValue, throwOnMissingValue: false);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            KitLog.Write("autostart", ex);
        }
    }

    private void StartUpdater(string exe)
    {
        // a module that collects in the background must not lose a fight either
        _updater = new Updater(_settings, exe, busy: () => _modules.Any(m => (IsRunning(m) || m is IKitCollector) && m.Busy), quit: Exit);
        _updater.Found += r => Notify(
            $"Version {r.Version.ToString(3)} is available",
            _settings.AutoUpdate
                ? "It installs itself as soon as you are not in a fight or a dungeon."
                : "Right-click the icon → Install update.");
        _updater.Installing += r => Notify(KitText.AppName,
            $"Installing version {r.Version.ToString(3)} …");
        _updater.Failed += reason => Notify("Update failed", reason, ToolTipIcon.Warning);
        _updater.Start();
    }

    /// <summary>The update entries (tray menu, quick bar menu): "Install update x now" when one is there, else "Check for
    /// updates", and the automatic updates.</summary>
    public void FillUpdateMenu(ToolStripItemCollection items)
    {
        if (_updater is null) return;
        items.Add(new ToolStripMenuItem(UpdateText, null, (_, _) => UpdateClicked()) { Font = _updater.Available is null ? null : BoldMenu });
        items.Add(new ToolStripMenuItem("Automatic updates", null, (_, _) => SetAutoUpdate(!_settings.AutoUpdate)) { Checked = _settings.AutoUpdate });
    }

    private static readonly Font BoldMenu = Theme.Ui(9f, FontStyle.Bold);

    /// <summary>What the update button says: the new version when one is there.</summary>
    public string UpdateText => _updater?.Available is { } r ? $"Install update {r.Version.ToString(3)} now" : "Check for updates";

    public async void UpdateClicked()
    {
        if (_updater is null) return;
        if (_updater.Available is null)
        {
            if (!await _updater.CheckAsync())
                Notify(KitText.AppName, $"You have the latest version ({Program.Version}).");
            return;
        }
        if (_updater.Available is { Installable: false } page)
        {
            KitText.Open(page.PageUrl);
            return;
        }
        await _updater.InstallAsync(); // quits on success; Failed shows the reason otherwise
    }

    protected override void ExitThreadCore()
    {
        if (_exiting) return;
        _exiting = true;
        _timer.Stop();
        _overlayTimer?.Stop();
        _hotkeys?.Dispose();
        _cts.Cancel();
        _sniffer?.Stop();
        _updater?.Dispose();
        foreach (var m in _modules.Where(IsRunning).ToList()) StopModule(m);
        lock (_gate)
        {
            foreach (var c in _collectors)
            {
                try
                {
                    c.Shutdown();
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    KitLog.Write("shutdown " + ((IKitModule)c).Id, ex);
                }
            }
            _collectors.Clear(); // no packet reaches them any more
        }
        _hub.SaveBounds();
        _bar.Hide();
        _settings.Save();
        // the own buffs seen (Buff alerts), also while that module is off; a replay does not count
        if (_replay is null && _buffs.TakeSeenChanged()) _buffs.SaveSeen(KitPaths.BuffsSeen);
        if (_replay is null && _cooldowns.TakeSeenChanged()) _cooldowns.SaveSeen(KitPaths.CooldownsSeen);
        _tray.Visible = false;
        base.ExitThreadCore();
    }

    private bool _disposed;

    /// <summary>Runs once: WinForms disposes the context after Application.Run, and the caller's using does it again.</summary>
    protected override void Dispose(bool disposing)
    {
        if (_disposed) return;
        _disposed = true;
        if (disposing)
        {
            _timer.Dispose();
            _tray.Dispose();
            _menu.Dispose();
            _sniffer?.Dispose();
            _session.Dispose();
            _hub.Dispose();
            _bar.Dispose();
            _ui.Dispose();
            _cts.Dispose();
        }
        base.Dispose(disposing);
    }
}
