using System.Drawing;
using System.Drawing.Imaging;
using CubeRadar.Core.Capture;
using DpsMeter.Meter;

namespace DpsMeter.App;

/// <summary><c>DpsMeter vorschau &lt;file.pcapng&gt; [--kampf N] [--spieler Name] [--buffer Name] [--bei s] [--out folder]</c>:
/// replays a recording and draws the meter and the details of a fight into PNG files (no window opens). <c>--bei</c> stops
/// the replay that many seconds into the fight (a running fight: boss bar with the time to kill).</summary>
public static class PreviewCommand
{
    public static int Run(string[] args, TextWriter w)
    {
        string? file = null, player = null, buffer = null, outDir = null;
        var fightId = 0;
        var at = 0;
        var anonymous = false;
        var test = 0;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] is "--anonym" or "--anonymous") anonymous = true;
            else if (args[i] is "--kampf" or "--fight" && i + 1 < args.Length) fightId = int.Parse(args[++i]);
            else if (args[i] is "--spieler" or "--player" && i + 1 < args.Length) player = args[++i];
            else if (args[i] == "--out" && i + 1 < args.Length) outDir = args[++i];
            else if (args[i] == "--buffer" && i + 1 < args.Length) buffer = args[++i];
            else if (args[i] is "--bei" or "--at" && i + 1 < args.Length) at = int.Parse(args[++i]);
            else if (args[i] == "--test" && i + 1 < args.Length) test = int.Parse(args[++i]); // DPS test from the first own hit
            else if (args[i] == "--global") { }
            else file ??= args[i];
        }
        if (file is null || !File.Exists(file))
        {
            w.WriteLine(L.T("Usage: DpsMeter preview <file.pcapng> [--fight N] [--player name] [--out folder] [--anonymous]",
                "Aufruf: DpsMeter vorschau <datei.pcapng> [--kampf N] [--spieler Name] [--out ordner] [--anonym]"));
            return 2;
        }
        outDir ??= Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!, "vorschau");
        Directory.CreateDirectory(outDir);
        var engine = new MeterEngine(GameData.Load()) { MaxFights = 10_000, MaxBossFights = 10_000 };
        if (test > 0) engine.StartTest(test);
        using (var pipe = new Pipeline(engine, tickWithPackets: true))
            CaptureFileSource.ReadAll(file, raw => pipe.OnPacket(raw, "replay"));
        engine.Split();
        var fights = engine.Fights();
        if (fights.Count == 0)
        {
            w.WriteLine(L.T("No fight in the recording.", "Kein Kampf in der Aufnahme."));
            return 1;
        }
        var fight = fightId > 0 ? fights.FirstOrDefault(f => f.Id == fightId)
                    : fights.Where(f => f.Boss).OrderByDescending(f => f.Damage).FirstOrDefault() ?? fights[0];
        if (fight is null)
        {
            w.WriteLine(L.T($"No fight #{fightId}.", $"Kein Kampf #{fightId}."));
            return 1;
        }
        if (at > 0)
        {
            // again, up to that moment of the fight
            var stop = fight.StartMs + at * 1000L;
            engine = new MeterEngine(GameData.Load()) { MaxFights = 10_000, MaxBossFights = 10_000 };
            if (test > 0) engine.StartTest(test);
            using var cut = new CancellationTokenSource();
            using (var pipe = new Pipeline(engine, tickWithPackets: true))
                CaptureFileSource.ReadAll(file, raw =>
                {
                    if ((long)raw.Timeval.Seconds * 1000 + (long)raw.Timeval.MicroSeconds / 1000 > stop) cut.Cancel();
                    else pipe.OnPacket(raw, "replay");
                }, cut.Token);
        }
        var view = engine.View(fight.Id, Mode.Damage)!;
        var row = view.Rows.FirstOrDefault(r => player is not null && r.Name.Equals(player, StringComparison.OrdinalIgnoreCase))
                  ?? view.Rows.FirstOrDefault(r => r.IsSelf) ?? view.Rows[0];
        // the details of the buff tab: a given name, else the one who covered most of the party's damage
        var buffs = engine.View(fight.Id, Mode.Buffs)!;
        var buffRow = buffs.Rows.FirstOrDefault(r => buffer is not null && r.Name.Equals(buffer, StringComparison.OrdinalIgnoreCase))
                      ?? buffs.Rows.FirstOrDefault() ?? row;
        // the debuffs tab: whoever kept their debuffs on the boss the longest
        var debuffRow = engine.View(fight.Id, Mode.Debuffs)!.Rows.FirstOrDefault() ?? row;
        if (anonymous)
        {
            Anonymize(engine);
            row = engine.View(fight.Id, Mode.Damage)!.Rows.First(r => r.Entity == row.Entity);
            buffRow = engine.View(fight.Id, Mode.Buffs)!.Rows.FirstOrDefault(r => r.Entity == buffRow.Entity) ?? row;
            debuffRow = engine.View(fight.Id, Mode.Debuffs)!.Rows.FirstOrDefault(r => r.Entity == debuffRow.Entity) ?? row;
        }

        // the death tab: the chosen player if they died, else whoever died most
        var deathRow = row.Deaths > 0 ? row : engine.View(fight.Id, Mode.Damage)!.Rows.OrderByDescending(r => r.Deaths).First();

        var settings = new Settings();
        // --global: the ranks among all players worldwide (NotMeter; fetched now)
        IDpsBenchmarks? world = null;
        if (args.Contains("--global"))
        {
            NotMeterData.Shared.Prepare(engine.KillsForBenchmarks(), TimeSpan.FromSeconds(60));
            world = NotMeterData.Shared;
        }
        using var meter = new MeterForm(engine, settings, () => null) { FightId = fight.Id, Worldwide = world };
        meter.Size = new Size(340, 300);
        meter.Refresh(force: true);
        Save(meter, meter.Draw, Path.Combine(outDir, "meter.png"), w);
        meter.Mode = Mode.Buffs;
        meter.Refresh(force: true);
        Save(meter, meter.Draw, Path.Combine(outDir, "meter-buffs.png"), w);
        meter.Mode = Mode.Debuffs;
        meter.Refresh(force: true);
        Save(meter, meter.Draw, Path.Combine(outDir, "meter-debuffs.png"), w);
        meter.Mode = Mode.Healing;
        meter.Refresh(force: true);
        Save(meter, meter.Draw, Path.Combine(outDir, "meter-healing.png"), w);

        using var icons = new SkillIcons(enabled: true);
        using var detail = new DetailForm(engine, settings, icons) { Size = new Size(920, 560), Worldwide = world };
        foreach (var (mode, name, who) in new[]
                 {
                     (Mode.Damage, "details.png", row), (Mode.Taken, "details-taken.png", row),
                     (Mode.Buffs, "details-buffs.png", buffRow), (Mode.BuffsReceived, "details-buffs-received.png", row),
                     (Mode.Debuffs, "details-debuffs.png", debuffRow),
                     (Mode.Rotation, "details-rotation.png", row), (Mode.Deaths, "details-deaths.png", deathRow),
                 })
        {
            if (engine.Detail(fight.Id, who.Entity, who.Name, mode) is { } d)
                icons.FetchAsync(d.Skills.Select(s => s.Code).Concat(d.Effects.Select(e => e.Code)).Concat(d.CastRows.Select(c => c.Code))
                    .Concat(d.RecapRows.Select(r => r.Code))).Wait(TimeSpan.FromSeconds(60));
            detail.ShowForPreview(fight.Id, who.Entity, who.Name, mode);
            Save(detail, detail.Draw, Path.Combine(outDir, name), w);
        }
        w.WriteLine($"#{fight.Id} {fight.Title}, {row.Name}, buffs: {buffRow.Name}");
        return 0;
    }

    private static readonly string[] Pseudonyms =
    [
        "Aerin", "Borka", "Cyrel", "Dravin", "Elyssa", "Faron", "Galen", "Hesra", "Ivor", "Jolan", "Kaelis", "Lyra", "Mirel",
        "Noxa", "Orin", "Pira", "Quell", "Rhea", "Soren", "Tavi", "Ulric", "Vela", "Wren", "Xara", "Yorin", "Zeph",
    ];

    /// <summary>Invented names for every player (for images that are shown to others); the same player keeps the same
    /// name in every fight.</summary>
    private static void Anonymize(MeterEngine engine)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var f in engine.AllFights(end: false))
            foreach (var c in f.Everyone)
            {
                // unnamed ones ("Sorcerer #123") keep their label and stay in the "others" group; a running fight has
                // the names only in the entity table, so they are looked up there
                if (engine.KnownName(c) is not { } real) continue;
                if (!names.TryGetValue(real, out var fake))
                    names[real] = fake = names.Count < Pseudonyms.Length ? Pseudonyms[names.Count] : $"{Pseudonyms[names.Count % Pseudonyms.Length]} {names.Count}";
                c.Name = fake;
            }
    }

    private static void Save(System.Windows.Forms.Form form, Action<Graphics> draw, string path, TextWriter w)
    {
        using var bmp = new Bitmap(form.ClientSize.Width, form.ClientSize.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) draw(g);
        bmp.Save(path, ImageFormat.Png);
        w.WriteLine(path);
    }
}
