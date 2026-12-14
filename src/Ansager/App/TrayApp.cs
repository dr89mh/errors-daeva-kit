using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using DaevaKit.Kit;
using RaidAnsager.Analysis;
using RaidAnsager.Engine;
using SharpPcap;

namespace RaidAnsager.App;

internal static class TrayApp
{
    public static string Version =>
        typeof(TrayApp).Assembly.GetName().Version?.ToString(3) ?? "0";

    public static void Open(string target) => KitText.Open(target);

    public static Icon AppIcon(int size)
    {
        using var s = typeof(TrayApp).Assembly.GetManifestResourceStream("ansager.ico");
        return s is null ? SystemIcons.Application : new Icon(s, size, size);
    }
}

/// <summary>
/// The raid announcer as a module of the Daeva Kit: packets → <see cref="Announcer"/> → speech and overlay, fight logs,
/// raw recordings in mod zones. Start builds everything, Stop takes it down again.
/// </summary>
internal sealed class AnsagerModule : IKitModule
{
    private readonly Settings _settings = Settings.Load();
    private Session? _run;

    public AnsagerModule()
    {
        // the kit speaks English only: English callouts, boss names and an English voice
        L.Lang = "en";
        if (_settings.Language == "en") return;
        _settings.Language = "en";
        _settings.Save();
    }

    public string Id => "ansager";

    public string Name => L.T("Raid announcer", "Raid-Ansager");

    public string Description => L.T(
        "Calls out boss attacks with voice and countdown bars (Ludra, Ketu, Rahu, dungeon bosses), records raids for the analysis.",
        "Sagt Boss-Attacken mit Sprache und Countdown-Balken an (Ludra, Ketu, Rahu, Dungeon-Bosse), schneidet Raids für die Auswertung mit.");

    public Image Icon { get; } = TrayApp.AppIcon(48).ToBitmap();

    public bool Running => _run is not null;

    public bool Busy => _run is { } r && (r.Engine.InFight || r.Engine.Zone >= 100_000);

    public string Status => _run is { } r ? r.StatusLine() : L.T("off", "aus");

    public IReadOnlyList<KitAction> Actions => _run is { } r
        ?
        [
            new(L.T("Test callout", "Test-Ansage"), r.Test),
            new(r.MoveMode ? L.T("Done moving", "Verschieben fertig") : L.T("Move overlay", "Overlay verschieben"), r.ToggleMove),
            new(_settings.Muted ? L.T("Sound on", "Ton an") : L.T("Mute", "Stumm"), r.ToggleMute),
        ]
        : [];

    public void Start(IKitHost host)
    {
        if (_run is not null) return;
        _run = new Session(this, _settings, host);
    }

    public void Stop()
    {
        var r = _run;
        _run = null;
        r?.Dispose();
    }

    public void OnPacket(RawCapture raw, string iface, string? desc) => _run?.Pipe.OnPacket(raw, iface, desc);

    /// <summary>Switched on: the commands, the settings, mods and folders; switched off: mute and the settings (saved,
    /// used at the next switch-on).</summary>
    public void FillMenu(ToolStripItemCollection items)
    {
        if (_run is { } r)
        {
            r.FillMenu(items);
            return;
        }
        items.Clear();
        items.Add(Toggle(L.T("Mute", "Stumm"), () => _settings.Muted, v => _settings.Muted = v));
        items.Add(new ToolStripSeparator());
        FillSettings(items, null);
    }

    /// <summary>The announcer's settings, for the running announcer (<paramref name="r"/>: applied at once) or the
    /// switched-off one.</summary>
    private void FillSettings(ToolStripItemCollection items, Session? r)
    {
        var role = new ToolStripMenuItem(L.T("My role", "Meine Rolle"));
        foreach (var (key, label) in new[]
                 {
                     ("alle", L.T("All callouts", "Alle Ansagen")), ("tank", "Tank"), ("heiler", L.T("Healer", "Heiler")),
                     ("dd", L.T("Damage (DPS)", "Schaden (DD)")),
                 })
            role.DropDownItems.Add(new ToolStripMenuItem(label, null, (_, _) =>
            {
                _settings.Role = key;
                if (r is not null) r.Engine.Options.Role = key;
                _settings.Save();
            }) { Checked = _settings.Role == key });
        items.Add(role);
        items.Add(Toggle(L.T("All dungeon bosses (also without a mod)", "Alle Dungeon-Bosse (auch ohne Mod)"),
            () => _settings.AllBosses, v =>
            {
                _settings.AllBosses = v;
                if (r is not null) r.Engine.Options.AllBosses = v;
            }));
        items.Add(Toggle(L.T("Learned countdown timers", "Gelernte Countdown-Timer"), () => _settings.LearnedTimers, v =>
        {
            _settings.LearnedTimers = v;
            if (r is null) return;
            if (v) r.Engine.Options.DisabledMods.Remove("dungeon-timers");
            else r.Engine.Options.DisabledMods.Add("dungeon-timers");
        }));
        items.Add(Toggle(L.T("Read out unknown boss skills", "Unbekannte Boss-Fähigkeiten vorlesen"),
            () => _settings.SayUnknown, v =>
            {
                _settings.SayUnknown = v;
                if (r is not null) r.Engine.Options.SayUnknown = v;
            }));
        items.Add(Toggle(L.T("Warning tones", "Warntöne"), () => _settings.Tones, v => _settings.Tones = v));

        var voice = new ToolStripMenuItem(L.T("Voice", "Stimme"));
        foreach (var name in Speaker.Voices())
            voice.DropDownItems.Add(new ToolStripMenuItem(name, null, (_, _) =>
            {
                _settings.Voice = name;
                _settings.Save();
                r?.Hear(L.T("This is my voice", "So klinge ich"));
            }) { Checked = name == (_settings.Voice ?? r?.VoiceName) });
        items.Add(voice);
        items.Add(Choice(L.T("Volume", "Lautstärke"), [25, 50, 75, 100], v => $"{v} %", () => _settings.Volume, v =>
        {
            _settings.Volume = v;
            r?.Hear(null);
        }));
        items.Add(Choice(L.T("Speech rate", "Sprechtempo"), [0, 2, 4, 6],
            v => v switch
            {
                0 => L.T("normal", "normal"), 2 => L.T("a bit faster", "etwas schneller"), 4 => L.T("fast", "schnell"),
                _ => L.T("very fast", "sehr schnell"),
            },
            () => _settings.Rate, v =>
            {
                _settings.Rate = v;
                r?.Hear(L.T("Spread out, then stack", "Verteilen, dann sammeln"));
            }));
        items.Add(Choice(L.T("Overlay size", "Overlay-Größe"), [80, 100, 125, 150], v => $"{v} %",
            () => (int)Math.Round(_settings.Scale * 100), v =>
            {
                _settings.Scale = v / 100.0;
                r?.Test();
            }));
        items.Add(Toggle(L.T("Save raid recordings (for the analysis)", "Raid-Mitschnitt speichern (für die Auswertung)"),
            () => _settings.RecordRaw, v =>
            {
                _settings.RecordRaw = v;
                r?.RecordRaw(v);
            }));
    }

    private ToolStripMenuItem Toggle(string text, Func<bool> get, Action<bool> set)
    {
        var item = new ToolStripMenuItem(text) { Checked = get() };
        item.Click += (_, _) =>
        {
            set(!get());
            _settings.Save();
        };
        return item;
    }

    private ToolStripMenuItem Choice(string text, int[] values, Func<int, string> label, Func<int> get, Action<int> set)
    {
        var parent = new ToolStripMenuItem(text);
        foreach (var v in values)
            parent.DropDownItems.Add(new ToolStripMenuItem(label(v), null, (_, _) =>
            {
                set(v);
                _settings.Save();
            }) { Checked = get() == v });
        return parent;
    }

    /// <summary>Everything that exists while the announcer is switched on.</summary>
    private sealed class Session : IDisposable
    {
        private readonly AnsagerModule _module;
        private readonly Settings _settings;
        private readonly IKitHost _host;
        private readonly GameData _data = GameData.Load();
        private readonly Speaker _speaker;
        public readonly Announcer Engine;
        public readonly Pipeline Pipe;
        private readonly FightLogWriter _logs;
        private readonly OverlayForm _overlay;
        private readonly HotkeyWindow _hotkeys;
        private readonly System.Windows.Forms.Timer _timer;
        private readonly long _startedMs = Environment.TickCount64;
        private volatile bool _connected;
        private Fight? _lastFight;
        private List<BossMod> _mods;
        private List<string> _modProblems = new();

        public Session(AnsagerModule module, Settings settings, IKitHost host)
        {
            _module = module;
            _settings = settings;
            _host = host;
            _speaker = new Speaker(_settings);
            _mods = LoadMods();
            Engine = new Announcer(_data, _mods, _speaker,
                new AnnouncerOptions
                {
                    Role = _settings.Role, SayUnknown = _settings.SayUnknown, AllBosses = _settings.AllBosses, InstanceBossesOnly = true,
                });
            if (!_settings.LearnedTimers) Engine.Options.DisabledMods.Add("dungeon-timers");
            _logs = new FightLogWriter(host.Live ? AppPaths.Fights : Path.Combine(AppPaths.Fights, "replay"), _data);
            Engine.FightEnded += f =>
            {
                try { _logs.Write(f); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ErrorLog.Write("log", ex); }
                _lastFight = f;
            };
            Pipe = new Pipeline(Engine) { RawFolder = host.Live && _settings.RecordRaw ? AppPaths.Raw : null };
            Pipe.FlowLocked += _ => _connected = true;

            _overlay = new OverlayForm(_settings);
            var o = _overlay;
            KitOverlays.Register(new KitOverlay
            {
                Id = "announcer", Name = "Raid announcer", Form = o, Home = o.Home, Save = o.SavePosition, Shows = () => o.MoveMode,
            });
            _overlay.Show();
            CheckVoice();

            _hotkeys = new HotkeyWindow();
            _hotkeys.Register(1, 'O', ToggleMove);
            _hotkeys.Register(2, 'M', ToggleMute);
            _hotkeys.Register(3, 'T', Test);
            _hotkeys.Register(4, 'K', () => Engine.Mark(_host.Now()));

            _timer = new System.Windows.Forms.Timer { Interval = 50 };
            _timer.Tick += (_, _) => OnTick();
            _timer.Start();
        }

        public bool MoveMode => _overlay.MoveMode;

        private List<BossMod> LoadMods()
        {
            _modProblems = new List<string>();
            return ModLoader.LoadAll(AppPaths.ModFolders, _modProblems);
        }

        private string ModsSummary() => _mods.Count == 0
            ? L.T("No boss mods loaded", "Keine Boss-Mods geladen")
            : "Mods: " + string.Join(", ", _mods.Select(m => $"{m.Id} {m.Version}{(m.Source == "built-in" ? "" : L.T(" (file)", " (Datei)"))}"));

        private void OnTick()
        {
            Engine.Tick(_host.Now());
            var st = Engine.Snapshot();
            string? status = null;
            var early = Environment.TickCount64 - _startedMs < 12_000;
            var problem = _host.CaptureProblem;
            if (problem || early || !_host.Live)
                status = $"{L.AppName}: " + (_connected && !problem && _host.Live ? L.T("connected", "verbunden") : _host.CaptureStatus) +
                         (_modProblems.Count > 0 ? L.T($" · {_modProblems.Count} mod problem(s)", $" · {_modProblems.Count} Mod-Problem(e)") : "");
            if (_settings.Muted) status = (status is null ? "" : status + " · ") + L.T("MUTED", "STUMM");
            _overlay.Render(st, status);
        }

        /// <summary>The line on the module card.</summary>
        public string StatusLine()
        {
            var st = Engine.Snapshot();
            var parts = new List<string>();
            if (Engine.InFight) parts.Add(L.T("boss fight running", "Bosskampf läuft"));
            else if (st.InModZone) parts.Add(L.T($"raid zone {st.Zone}", $"Raid-Zone {st.Zone}"));
            else parts.Add(_connected || !_host.Live ? L.T("ready", "bereit") : _host.CaptureStatus);
            if (_lastFight is { } f)
                parts.Add(L.T("last: ", "zuletzt: ") + $"{FightReport.Boss(f, _data)} {f.Outcome}, {FightReport.Clock((f.EndMs - f.PullMs) / 1000.0)}");
            if (_settings.Muted) parts.Add(L.T("muted", "stumm"));
            if (_modProblems.Count > 0) parts.Add(L.T($"{_modProblems.Count} mod problem(s)", $"{_modProblems.Count} Mod-Problem(e)"));
            return string.Join(" · ", parts);
        }

        public void Test() => Engine.Test(_host.Now());

        public void ToggleMove() => _overlay.MoveMode = !_overlay.MoveMode;

        public void ToggleMute()
        {
            _settings.Muted = !_settings.Muted;
            _settings.Save();
            if (!_settings.Muted) _speaker.Say(L.T("Sound on", "Ton an"), urgent: true);
        }

        /// <summary>The callouts are English: warn once per switch-on if Windows has no English voice.</summary>
        private void CheckVoice()
        {
            if (!Speaker.HasVoiceFor(L.Lang))
                _host.Notify(L.AppName,
                    "No English voice is installed. Windows Settings → Time & language → Speech → Add voices.",
                    ToolTipIcon.Warning);
        }

        // ----- menu --------------------------------------------------------------------------------------------------

        public void FillMenu(ToolStripItemCollection items)
        {
            items.Clear();
            var keys = L.T("Ctrl+Alt+", "Strg+Alt+");
            items.Add(new ToolStripMenuItem(L.T("Move overlay", "Overlay verschieben"), null, (_, _) => ToggleMove())
                { ShortcutKeyDisplayString = keys + "O", Checked = _overlay.MoveMode });
            items.Add(new ToolStripMenuItem(L.T("Mute", "Stumm"), null, (_, _) => ToggleMute())
                { ShortcutKeyDisplayString = keys + "M", Checked = _settings.Muted });
            items.Add(new ToolStripMenuItem(L.T("Test callout", "Test-Ansage"), null, (_, _) => Test()) { ShortcutKeyDisplayString = keys + "T" });
            items.Add(new ToolStripMenuItem(L.T("Mark the last boss attack as important", "Letzte Boss-Attacke als wichtig markieren"),
                null, (_, _) => Engine.Mark(_host.Now())) { ShortcutKeyDisplayString = keys + "K" });
            items.Add(new ToolStripSeparator());

            _module.FillSettings(items, this);
            items.Add(new ToolStripSeparator());
            items.Add(new ToolStripMenuItem(ModsSummary()) { Enabled = false });
            items.Add(new ToolStripMenuItem(L.T("Reload mods", "Mods neu laden"), null, (_, _) => ReloadMods()));
            items.Add(new ToolStripMenuItem(L.T("Open mods folder", "Mods-Ordner öffnen"), null, (_, _) => OpenFolder(AppPaths.Mods, exportMods: true)));
            items.Add(new ToolStripMenuItem(L.T("Open fight logs", "Kampfprotokolle öffnen"), null, (_, _) => OpenFolder(AppPaths.Fights)));
            if (Uploader.Configured)
                items.Add(new ToolStripMenuItem(L.T("Upload logs for the timers", "Protokolle für die Timer hochladen"), null,
                    (_, _) => UploadLogs()));
            items.Add(new ToolStripMenuItem(L.T("Export logs as zip (desktop)", "Protokolle als ZIP exportieren (Desktop)"),
                null, (_, _) => ExportLogs()));
            items.Add(new ToolStripMenuItem(L.T("Open raid recordings", "Raid-Mitschnitte öffnen"), null, (_, _) => OpenFolder(AppPaths.Raw)));
        }

        /// <summary>The voice, volume or rate changed: applied, and a sample (null: the tone).</summary>
        public void Hear(string? sample)
        {
            _speaker.Apply();
            if (sample is null) _speaker.Sound("info");
            else _speaker.Say(sample, urgent: true);
        }

        public string? VoiceName => _speaker.VoiceName;

        public void RecordRaw(bool on)
        {
            if (_host.Live) Pipe.RawFolder = on ? AppPaths.Raw : null;
        }

        private void ReloadMods()
        {
            _mods = LoadMods();
            Engine.SetMods(_mods);
            var msg = _modProblems.Count == 0 ? ModsSummary()
                : ModsSummary() + "\n\n" + L.T("Problems:", "Probleme:") + "\n" + string.Join("\n", _modProblems.Take(12));
            _host.Notify(L.T("Boss mods reloaded", "Boss-Mods neu geladen"), msg,
                _modProblems.Count == 0 ? ToolTipIcon.Info : ToolTipIcon.Warning);
        }

        private bool _uploading;

        private async void UploadLogs()
        {
            if (_uploading) return;
            _uploading = true;
            try
            {
                var pending = Uploader.Pending().Count;
                if (pending == 0)
                {
                    _host.Notify(L.AppName, L.T("No new fight logs since the last upload. Fight a dungeon boss first.",
                        "Keine neuen Kampfprotokolle seit dem letzten Upload. Erst einen Dungeon-Boss bekämpfen."));
                    return;
                }
                _host.Notify(L.AppName, L.T($"Uploading {pending} fight log(s) …", $"Lade {pending} Kampfprotokoll(e) hoch …"));
                var (sent, error) = await Task.Run(() => Uploader.UploadAsync(_settings));
                if (error is null)
                    _host.Notify(L.T("Thank you!", "Danke!"),
                        L.T($"{sent} fight(s) uploaded. They help build the countdown timers for everyone. No player names were sent.",
                            $"{sent} Kampf/Kämpfe hochgeladen. Damit entstehen die Countdown-Timer für alle. Spielernamen wurden nicht übertragen."));
                else
                    _host.Notify(L.T("Upload failed", "Upload fehlgeschlagen"),
                        (sent > 0 ? L.T($"{sent} sent, the rest failed: ", $"{sent} gesendet, der Rest nicht: ") : "") + error, ToolTipIcon.Warning);
            }
            finally
            {
                _uploading = false;
            }
        }

        private void ExportLogs()
        {
            try
            {
                var (path, files) = LogExport.Create();
                if (files == 0)
                {
                    _host.Notify(L.AppName, L.T("No fight logs yet. Fight a dungeon boss first.",
                        "Noch keine Kampfprotokolle. Erst einen Dungeon-Boss bekämpfen."));
                    File.Delete(path);
                    return;
                }
                _host.Notify(L.T("Logs exported", "Protokolle exportiert"),
                    L.T($"{files} fight(s) in {Path.GetFileName(path)} on your desktop. It contains no player names.",
                        $"{files} Kampf/Kämpfe in {Path.GetFileName(path)} auf dem Desktop. Sie enthält keine Spielernamen."));
                Process.Start("explorer.exe", $"/select,\"{path}\"");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                ErrorLog.Write("export", ex);
                _host.Notify(L.AppName, L.T("Export failed: ", "Export fehlgeschlagen: ") + ex.Message, ToolTipIcon.Error);
            }
        }

        private static void OpenFolder(string dir, bool exportMods = false)
        {
            Directory.CreateDirectory(dir);
            if (exportMods)
            {
                // a copy of every built-in mod to edit; a file wins as long as its "version" is not older than the built-in one
                var asm = typeof(AnsagerModule).Assembly;
                foreach (var res in asm.GetManifestResourceNames().Where(n => n.StartsWith("mods/", StringComparison.Ordinal)))
                {
                    var target = Path.Combine(dir, Path.GetFileName(res));
                    if (File.Exists(target)) continue;
                    using var s = asm.GetManifestResourceStream(res)!;
                    using var f = File.Create(target);
                    s.CopyTo(f);
                }
            }
            TrayApp.Open(dir);
        }

        public void Dispose()
        {
            _timer.Stop();
            try
            {
                Engine.Flush(L.T("switched off", "ausgeschaltet"));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                ErrorLog.Write("exit", ex);
            }
            _timer.Dispose();
            _hotkeys.Dispose();
            _overlay.Dispose();
            Pipe.Dispose();
            _speaker.Dispose();
        }
    }
}

/// <summary>Ctrl+Alt+key hotkeys through RegisterHotKey (no keyboard hook; the game is not touched).</summary>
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
