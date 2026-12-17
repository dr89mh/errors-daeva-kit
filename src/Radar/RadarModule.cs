using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using CubeRadar.Core.Capture;
using CubeRadar.Core.Dump;
using CubeRadar.Core.Protocol;
using CubeRadar.Core.Radar;
using DaevaKit.Kit;
using SharpPcap;

namespace CubeRadar.Cli;

/// <summary>
/// The cube radar as a module of the Daeva Kit: packets → <see cref="RadarEngine"/> → mini radar overlay with arrow.
/// Live it records the session to <c>%LOCALAPPDATA%\CubeRadar\captures\radar_&lt;time&gt;</c> (deleted after the set number
/// of days) and keeps the sightings in <c>radar.db</c>, as the former "Cube Radar.exe" did.
/// </summary>
internal sealed class RadarModule : IKitModule
{
    private Session? _run;

    public string Id => "radar";

    public string Name => "Cube radar";

    public string Description => "Hidden cubes nearby on a mini radar with an arrow to the nearest one, enemy players with faction and PvP rank.";

    public Image Icon { get; } = OverlayWindow.AppIcon(48).ToBitmap();

    public bool Running => _run is not null;

    public bool Busy => false;

    public string Status => _run?.StatusLine() ?? "off";

    public IReadOnlyList<KitAction> Actions => _run is { } r
        ?
        [
            new("Settings", r.Overlay.OpenSettings),
            new("Overlay on/off", r.Overlay.ToggleVisible),
            new("Hide nearest cube", r.Overlay.HideTarget),
        ]
        : [];

    /// <summary>The overlay should see Alt in the game (which runs as administrator): the kit has to run elevated too.</summary>
    public static bool WantsAdmin()
    {
        AppPaths.Init(installed: true);
        var s = RadarSettings.Load(Path.Combine(AppPaths.DataDir, "settings.json"));
        return s.OverlayHideInMenus && s.OverlayAdminRights;
    }

    public void Start(IKitHost host)
    {
        if (_run is not null) return;
        _offSettings?.Close(); // the running radar has its own settings window
        _run = new Session(host);
    }

    public void Stop()
    {
        var r = _run;
        _run = null;
        r?.Dispose();
    }

    public void OnPacket(RawCapture raw, string iface, string? desc) => _run?.OnPacket(raw, iface, desc);

    /// <summary>Switched on: the radar's commands; switched off: its settings window (saved, used at the next switch-on)
    /// and the recordings.</summary>
    public void FillMenu(ToolStripItemCollection items)
    {
        if (_run is { } r)
        {
            r.FillMenu(items);
            return;
        }
        items.Clear();
        items.Add(new ToolStripMenuItem("Settings …", null, (_, _) => OpenSettingsWhileOff()));
        items.Add(new ToolStripMenuItem("Open recordings folder", null, (_, _) =>
        {
            Directory.CreateDirectory(AppPaths.Captures);
            KitText.Open(AppPaths.Captures);
        }));
    }

    private SettingsForm? _offSettings;

    /// <summary>The settings window without the radar running: it changes and saves the settings file only.</summary>
    private void OpenSettingsWhileOff()
    {
        if (_offSettings is { IsDisposed: false })
        {
            _offSettings.Activate();
            return;
        }
        AppPaths.Init(installed: true);
        var s = RadarSettings.Load(Path.Combine(AppPaths.DataDir, "settings.json"));
        var actions = new OverlayActions(
            Quit: () => { },
            TestSound: () => CubeSound.Play(s.SoundFile, s.SoundStyle, s.SoundVolumePct),
            GetNorth: () => s.North ?? "-y",
            SetNorth: north =>
            {
                if (north is not ("-y" or "+y" or "+x" or "-x")) throw new FormatException(north);
                s.North = north;
                s.Save();
            },
            OpenCaptures: () =>
            {
                Directory.CreateDirectory(AppPaths.Captures);
                KitText.Open(AppPaths.Captures);
            },
            GetFaction: () => s.OwnFaction,
            SetFaction: faction =>
            {
                s.OwnFaction = faction;
                s.Save();
            },
            SetCaptureKeepDays: days =>
            {
                s.CaptureKeepDays = Math.Max(0, days);
                s.Save();
            });
        _offSettings = new SettingsForm(s, actions, () => s.Save(), () => { });
        _offSettings.FormClosed += (_, _) => _offSettings = null;
        _offSettings.Show();
    }

    /// <summary>Everything that exists while the radar is switched on (one session per switch-on).</summary>
    private sealed class Session : IDisposable
    {
        private readonly IKitHost _host;
        private readonly RadarSettings _settings;
        private readonly SqliteRadarStore _store;
        private readonly RadarEngine _engine;
        private readonly DumpSession _session;
        private readonly string? _dir;
        private readonly StreamWriter _log;
        private readonly GlobalHotkeys _keys;
        private readonly System.Threading.Timer _cleanup;
        private readonly object _cleanupGate = new();
        public readonly OverlayWindow Overlay;

        public Session(IKitHost host)
        {
            _host = host;
            AppPaths.Init(installed: true);
            var book = File.Exists(AppPaths.Config("opcodes.json")) ? OpcodeBook.Load(AppPaths.Config("opcodes.json")) : OpcodeBook.Empty;
            _settings = RadarSettings.Load(Path.Combine(AppPaths.DataDir, "settings.json"));
            var cfg = RadarConfig.Load(AppPaths.Config("radar.json"), AppPaths.Config("cubes.json"), AppPaths.DataRoot);
            // the kit's one opcode table, also when a newer one comes from GitHub; your own radar.json keeps its opcodes
            if (!AppPaths.IsOwnConfig("radar.json"))
            {
                cfg.FollowShared();
                _cfg = cfg;
                Op.Changed += FollowOpcodes;
            }
            var spots = SpotIndex.TryLoad(cfg.SpotsCsv);
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            _store = new SqliteRadarStore(
                host.Live ? Path.Combine(AppPaths.DataDir, "radar.db") : Path.Combine(Path.GetTempPath(), $"cuberadar_replay_{stamp}.db"),
                (host.Live ? "live_" : "replay_") + stamp);
            _engine = new RadarEngine(cfg, _store, spots);
            _engine.SetExpireMinutes(_settings.CubeExpireMinutes);
            try
            {
                _engine.SetOwnFaction(_settings.OwnFaction);
            }
            catch (FormatException)
            {
                _settings.OwnFaction = "Auto";
            }
            if (_settings.North is { } north)
            {
                try { _engine.SetNorth(north); }
                catch (FormatException) { _settings.North = null; }
            }

            if (host.Live)
            {
                _dir = Path.Combine(AppPaths.Captures, "radar_" + stamp);
                Directory.CreateDirectory(_dir);
            }
            _log = new StreamWriter(_dir is null ? Path.Combine(Path.GetTempPath(), $"cuberadar_replay_{stamp}.log") : Path.Combine(_dir, "radar.log"),
                append: true) { AutoFlush = true };
            _session = new DumpSession(book, new DumpOptions(), jsonlPath: null,
                pcapngPath: _dir is null ? null : Path.Combine(_dir, "raw.pcapng"),
                markerLogPath: _dir is null ? null : Path.Combine(_dir, "markers.jsonl"));
            _session.Tap = (GameFlow f, in FrameMeta m, ReadOnlySpan<byte> body) => _engine.OnFrame(f.TimeMs, m.Opcode, body);
            _session.FlowLocked += f => Log($"game stream {f.Id}: {f.Key}");

            CubeSound.Prepare(); // listed in the Windows volume mixer before the first cube
            _engine.CubeAppeared += c =>
            {
                Log($"CUBE {c.ObjectId} template {c.Template} {c.Zone} at ({c.X:0}, {c.Y:0}, {c.Z:0})" +
                    (c.FirstDistance is { } d ? $" · {d / Units.PerMetre:0} m away" : "") +
                    (c.CreatedMs > 0 ? $" · exists for {Math.Max(0, (c.FirstSeenMs - c.CreatedMs) / 1000)} s" : ""));
                if (_settings.SoundEnabled) PlaySound();
            };
            _engine.CubeChanged += c =>
                Log($"cube {c.ObjectId}: {c.Status}{(c.OpenedBy is { } by ? $" by {by}{(c.OpenedBySelf ? " (you)" : "")}" : "")}{(c.Note is null ? "" : $" · {c.Note}")}");
            _engine.TemplateLearned += t => Log($"learned cube template {t.Template} ({t.Zone}, via {t.Status})");
            _engine.CubeExpired += c =>
                Log($"cube {c.ObjectId}: no news for {_engine.ExpireMinutes:0.#} min ({c.Status}{(c.Hidden ? ", hidden" : "")}), dropped");

            var actions = new OverlayActions(
                Quit: () => _host.Disable("radar"),
                TestSound: PlaySound,
                GetNorth: () => _engine.North,
                SetNorth: SetNorth,
                OpenCaptures: () =>
                {
                    Directory.CreateDirectory(AppPaths.Captures);
                    KitText.Open(AppPaths.Captures);
                },
                GetFaction: () => _engine.Snapshot().FactionSetting,
                SetFaction: SetFaction,
                Cubes: new CubeActions(HideCube, HideTarget, UnhideCubes, () => _engine.Snapshot().HiddenCubes, SetExpireMinutes),
                SetCaptureKeepDays: host.Live ? SetCaptureKeepDays : null);
            Overlay = OverlayWindow.Start(_engine.Snapshot, _settings, actions);
            _keys = new GlobalHotkeys(
                GlobalHotkeys.Parse("ctrl+shift+F10=overlay on/off,ctrl+shift+F11=overlay settings,ctrl+shift+F12=overlay range," +
                                    "ctrl+shift+DEL=hide nearest cube"),
                b =>
                {
                    switch (b.Label)
                    {
                        case "overlay on/off": Overlay.ToggleVisible(); break;
                        case "overlay settings": Overlay.ToggleSettings(); break;
                        case "overlay range": Overlay.CycleRange(); break;
                        default: Overlay.HideTarget(); break;
                    }
                });
            foreach (var (b, ok, err) in _keys.Results)
                if (!ok) Log($"hotkey {b.Display} ({b.Label}) not registered (error {err})");

            // old sessions in captures\ go after CaptureKeepDays: at start and every 6 hours
            _cleanup = new System.Threading.Timer(_ => CleanCaptures(), null, host.Live ? TimeSpan.FromSeconds(30) : Timeout.InfiniteTimeSpan,
                TimeSpan.FromHours(6));
            Log($"radar started · admin rights: {(Elevation.IsElevated ? "yes" : "no")} · cube templates: " +
                string.Join(", ", _engine.Templates.Select(t => $"{t.Template} {t.Zone} ({t.Status})")));
        }

        public void OnPacket(RawCapture raw, string iface, string? desc) => _session.OnPacket(raw, iface, desc);

        /// <summary>The line on the module card.</summary>
        public string StatusLine()
        {
            var s = _engine.Snapshot();
            var visible = s.Cubes.Count(c => c.Status == nameof(CubeStatus.Visible));
            var enemies = s.Players.Count(p => p.IsEnemy == true);
            var parts = new List<string>
            {
                visible == 1 ? "1 cube in sight" : $"{visible} cubes in sight",
                $"{s.Cubes.Count} listed",
                enemies == 1 ? "1 enemy" : $"{enemies} enemies",
            };
            if (s.Warnings.Count > 0) parts.Add("⚠ " + s.Warnings[0]);
            return string.Join(" · ", parts);
        }

        private void Log(string message)
        {
            try
            {
                _log.WriteLine($"[{DateTime.Now:HH:mm:ss}] {message}");
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
        }

        private void PlaySound()
        {
            if (CubeSound.Play(_settings.SoundFile, _settings.SoundStyle, _settings.SoundVolumePct) is { } note) Log(note);
        }

        private void SetNorth(string north)
        {
            _engine.SetNorth(north); // throws FormatException for anything but -y, +y, +x, -x
            _settings.North = _engine.North;
            _settings.Save();
            Log($"north = {_engine.North}");
        }

        private void SetFaction(string faction)
        {
            _engine.SetOwnFaction(faction);
            _settings.OwnFaction = _engine.Snapshot().FactionSetting;
            _settings.Save();
        }

        private bool HideCube(uint id)
        {
            if (!_engine.Hide(id)) return false;
            Log($"cube {id}: hidden by you");
            return true;
        }

        private void HideTarget()
        {
            if (_engine.HideTarget() is { } id) Log($"cube {id}: hidden by you (nearest)");
        }

        private int UnhideCubes()
        {
            var n = _engine.UnhideAll();
            if (n > 0) Log($"{n} hidden cube(s) shown again");
            return n;
        }

        private void SetExpireMinutes(int minutes)
        {
            _settings.CubeExpireMinutes = Math.Max(0, minutes);
            _settings.Save();
            _engine.SetExpireMinutes(_settings.CubeExpireMinutes);
            Log($"cubes without news are dropped after: {(minutes > 0 ? $"{minutes} min" : "never")}");
        }

        private void SetCaptureKeepDays(int days)
        {
            _settings.CaptureKeepDays = Math.Max(0, days);
            _settings.Save();
            Log($"captures are kept: {(days > 0 ? $"{days} days" : "forever")}");
            Task.Run(CleanCaptures);
        }

        private void CleanCaptures()
        {
            lock (_cleanupGate)
            {
                try
                {
                    var keep = _settings.CaptureKeepDays;
                    var r = CaptureRetention.Run(AppPaths.Captures, keep, _dir, DateTime.UtcNow);
                    if (r.Deleted > 0 || r.Skipped > 0)
                        Log($"captures older than {keep} days: {r.Deleted} session(s) deleted ({r.Bytes / 1048576.0:0} MB)" +
                            (r.Skipped > 0 ? $", {r.Skipped} in use, kept for now" : ""));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log("cleanup: " + ex.Message);
                }
            }
        }

        public void FillMenu(ToolStripItemCollection items)
        {
            items.Clear();
            items.Add(new ToolStripMenuItem("Settings …", null, (_, _) => Overlay.OpenSettings()) { ShortcutKeyDisplayString = "Ctrl+Shift+F11" });
            items.Add(new ToolStripMenuItem("Overlay on/off", null, (_, _) => Overlay.ToggleVisible()) { ShortcutKeyDisplayString = "Ctrl+Shift+F10" });
            var mode = new ToolStripMenuItem("Display");
            foreach (var (value, text) in OverlayWindow.Modes)
                mode.DropDownItems.Add(new ToolStripMenuItem(text, null, (_, _) => Overlay.SetMode(value)) { Checked = value == _settings.OverlayMode });
            items.Add(mode);
            items.Add(new ToolStripMenuItem("Change zoom", null, (_, _) => Overlay.CycleRange()) { ShortcutKeyDisplayString = "Ctrl+Shift+F12" });
            items.Add(new ToolStripMenuItem("Hide nearest cube", null, (_, _) => Overlay.HideTarget()) { ShortcutKeyDisplayString = "Ctrl+Shift+Del" });
            var hidden = _engine.Snapshot().HiddenCubes;
            items.Add(new ToolStripMenuItem(hidden > 0 ? $"Show hidden cubes again ({hidden})" : "No cubes hidden", null,
                (_, _) => UnhideCubes()) { Enabled = hidden > 0 });
            items.Add(new ToolStripMenuItem("Open recordings folder", null, (_, _) =>
            {
                Directory.CreateDirectory(AppPaths.Captures);
                KitText.Open(AppPaths.Captures);
            }));
        }

        private readonly RadarConfig? _cfg;

        private void FollowOpcodes()
        {
            if (_cfg is null) return;
            _cfg.FollowShared();
            Log($"opcode table {Op.Version} ({Op.Source}) taken over");
        }

        public void Dispose()
        {
            Op.Changed -= FollowOpcodes;
            _cleanup.Dispose();
            _keys.Dispose();
            Overlay.Shutdown();
            CubeSound.Close();
            try
            {
                _session.Finish(_dir is null ? null : Path.Combine(_dir, "census.json"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log("finish: " + ex.Message);
            }
            _session.Dispose();
            _store.Dispose();
            Log("radar stopped");
            _log.Dispose();
        }
    }
}
