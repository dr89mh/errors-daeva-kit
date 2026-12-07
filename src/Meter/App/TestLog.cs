using System.Globalization;
using System.Text.Json;
using DaevaKit.Kit;
using DpsMeter.Meter;

namespace DpsMeter.App;

/// <summary>
/// The finished DPS tests on a dummy (<c>%APPDATA%\DpsMeter\tests.jsonl</c>): time, length, class, CP and DPS, no names.
/// They can be shared with the guild's admin (<see cref="KitShare"/>), e.g. for the DPS of each class at a CP;
/// <c>tests-shared.txt</c> counts the lines already sent.
/// </summary>
public static class TestLog
{
    public static string FilePath => Path.Combine(AppPaths.Root, "tests.jsonl");

    private static string SentPath => Path.Combine(AppPaths.Root, "tests-shared.txt");

    public static void Add(DateTime utc, int seconds, int cls, long power, double dps)
    {
        var line = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["time"] = utc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            ["seconds"] = seconds,
            ["class"] = cls > 0 ? ClassInfo.Name(cls) : "",
            ["classId"] = cls,
            ["cp"] = power,
            ["dps"] = Math.Round(dps),
            ["version"] = KitShare.AppVersion,
        });
        try
        {
            Directory.CreateDirectory(AppPaths.Root);
            File.AppendAllLines(FilePath, [line]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The results not shared yet.</summary>
    public static List<string> Unsent()
    {
        try
        {
            if (!File.Exists(FilePath)) return [];
            var lines = File.ReadAllLines(FilePath).Where(l => l.Length > 0).ToList();
            return lines.Skip(Math.Min(Sent(), lines.Count)).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public static void MarkSent(int count)
    {
        try
        {
            File.WriteAllText(SentPath, (Sent() + count).ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static int Sent() =>
        File.Exists(SentPath) && int.TryParse(File.ReadAllText(SentPath).Trim(), CultureInfo.InvariantCulture, out var n) ? n : 0;
}
