using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using DaevaKit.Kit;

namespace DaevaKit;

/// <summary>
/// <c>DaevaKit shared</c> (the guild's admin, after <c>DaevaKit ansager collect</c>): what members shared. The problem
/// reports with their code, and the DPS test results per test length, class and CP band (count, median, best).
/// </summary>
internal static class SharedCommand
{
    private const long Band = 20_000;

    public static int Run(TextWriter con) => Run(KitShare.SharedFolder, con);

    public static int Run(string root, TextWriter con)
    {
        if (!Directory.Exists(root))
        {
            con.WriteLine($"Nothing collected yet ({root}). First: DaevaKit ansager collect");
            return 0;
        }

        var reports = Zips(Path.Combine(root, "report"));
        con.WriteLine($"Problem reports: {reports.Count}   ({Path.Combine(root, "report")})");
        foreach (var (file, zip) in reports.OrderByDescending(r => r.File))
        {
            var (version, time) = Manifest(zip);
            var note = Entry(zip, "report.txt") is { } text ? Note(text) : "";
            con.WriteLine($"  {Code(file),-10} {time,-20} v{version,-7} {note}");
            zip.Dispose();
        }

        var tests = new HashSet<string>();
        foreach (var (_, zip) in Zips(Path.Combine(root, "dps-tests")))
        {
            if (Entry(zip, "dps-tests.jsonl") is { } text)
                foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    tests.Add(line); // the same result shared twice counts once
            zip.Dispose();
        }
        var results = tests.Select(Parse).OfType<Test>().ToList();
        con.WriteLine();
        con.WriteLine($"DPS test results: {results.Count}   (CP bands of {Band / 1000}k)");
        foreach (var length in results.GroupBy(t => t.Seconds).OrderBy(g => g.Key))
        {
            con.WriteLine($"  {length.Key} s:");
            foreach (var row in length.GroupBy(t => (t.Class, Band: t.Power / Band)).OrderBy(g => g.Key.Class).ThenBy(g => g.Key.Band))
            {
                var dps = row.Select(t => t.Dps).Order().ToList();
                var cp = row.Key.Band == 0 && row.All(t => t.Power == 0) ? "CP unknown" : $"CP {row.Key.Band * Band / 1000}k–{(row.Key.Band + 1) * Band / 1000}k";
                con.WriteLine($"    {row.Key.Class,-13} {cp,-14} {dps.Count,3}×   median {Median(dps),9:#,0}   best {dps[^1],9:#,0} DPS");
            }
        }
        return 0;
    }

    private sealed record Test(int Seconds, string Class, long Power, double Dps);

    private static Test? Parse(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var r = doc.RootElement;
            var cls = r.GetProperty("class").GetString();
            return new Test(r.GetProperty("seconds").GetInt32(), string.IsNullOrEmpty(cls) ? "?" : cls,
                r.GetProperty("cp").GetInt64(), r.GetProperty("dps").GetDouble());
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private static double Median(List<double> sorted) =>
        sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2;

    private static List<(string File, ZipArchive Zip)> Zips(string dir)
    {
        var list = new List<(string, ZipArchive)>();
        if (!Directory.Exists(dir)) return list;
        foreach (var file in Directory.EnumerateFiles(dir, "*.zip"))
        {
            try
            {
                list.Add((file, ZipFile.OpenRead(file)));
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException) { }
        }
        return list;
    }

    private static string? Entry(ZipArchive zip, string name)
    {
        if (zip.GetEntry(name) is not { } e) return null;
        using var r = new StreamReader(e.Open());
        return r.ReadToEnd();
    }

    private static (string Version, string Time) Manifest(ZipArchive zip)
    {
        try
        {
            if (Entry(zip, KitShare.Manifest) is not { } text) return ("?", "?");
            using var doc = JsonDocument.Parse(text);
            var r = doc.RootElement;
            return (r.GetProperty("version").GetString() ?? "?", r.GetProperty("time").GetString() ?? "?");
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return ("?", "?");
        }
    }

    /// <summary>The code the member was told: the end of the upload's name ("…_4f2a1b9c.zip").</summary>
    private static string Code(string file)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        var at = name.LastIndexOf('_');
        return at >= 0 ? name[(at + 1)..] : name;
    }

    /// <summary>The first line of what the member wrote, shortened.</summary>
    private static string Note(string report)
    {
        var at = report.IndexOf("What went wrong:", StringComparison.Ordinal);
        if (at < 0) return "";
        var first = report[(at + "What went wrong:".Length)..].Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault() ?? "";
        return first.Length > 70 ? first[..69] + "…" : first;
    }
}
