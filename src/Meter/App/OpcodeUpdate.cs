using CubeRadar.Core.Protocol;

namespace DpsMeter.App;

/// <summary>
/// Keeps the opcode table current without a new version of the meter: a game patch often only moves the opcodes. Order:
/// built in → the table from GitHub (<c>src/Meter/opcodes.json</c> in the kit's repository; fetched at the start and every
/// 6 hours while the kit's automatic updates are on, used when its version is newer) → the user's own %APPDATA%\DpsMeter\opcodes.json (always
/// wins, for trying out a fix before it is published).
/// </summary>
public sealed class OpcodeUpdate : IDisposable
{
    public const string Url = "https://raw.githubusercontent.com/dr89mh/errors-daeva-kit/main/src/Meter/opcodes.json";

    private readonly Func<bool> _enabled;
    private readonly System.Threading.Timer _timer;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(20) };

    public OpcodeUpdate(Func<bool> enabled)
    {
        _enabled = enabled;
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"DpsMeter/{Program.Version}");
        ApplyLocal();
        _timer = new System.Threading.Timer(_ => _ = FetchAsync(), null, TimeSpan.FromSeconds(20), TimeSpan.FromHours(6));
    }

    /// <summary>The cached GitHub table (if newer) and the user's own one.</summary>
    public static void ApplyLocal()
    {
        try
        {
            if (File.Exists(AppPaths.OpcodesOnline) && OpcodeTable.Parse(File.ReadAllText(AppPaths.OpcodesOnline)) is { } online &&
                string.CompareOrdinal(online.Version, Op.Version) > 0)
                Op.Apply(online.Opcodes, online.Version, "GitHub");
            if (File.Exists(AppPaths.OpcodesOwn))
            {
                if (OpcodeTable.Parse(File.ReadAllText(AppPaths.OpcodesOwn)) is { } own)
                {
                    if (!Op.Apply(own.Opcodes, own.Version.Length > 0 ? own.Version : Op.Version, AppPaths.OpcodesOwn))
                        ErrorLog.Write("opcodes", new InvalidDataException("opcodes.json: two frames share an opcode or a value is no opcode"));
                }
                else ErrorLog.Write("opcodes", new InvalidDataException("opcodes.json cannot be read"));
            }
        }
        catch (IOException ex)
        {
            ErrorLog.Write("opcodes", ex);
        }
    }

    private async Task FetchAsync()
    {
        if (!_enabled()) return;
        try
        {
            var text = await _http.GetStringAsync(Url).ConfigureAwait(false);
            if (OpcodeTable.Parse(text) is not { } table) return;
            // with an own table in use, the GitHub one is only kept for later (the own one wins)
            var own = File.Exists(AppPaths.OpcodesOwn);
            var current = own ? CachedVersion() : Op.Version;
            if (string.CompareOrdinal(table.Version, current) <= 0) return;
            if (!own && !Op.Apply(table.Opcodes, table.Version, "GitHub")) return;
            Directory.CreateDirectory(AppPaths.Root);
            await File.WriteAllTextAsync(AppPaths.OpcodesOnline, text).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            // offline, or the file is not on GitHub yet: the table in use stays
        }
    }

    private static string CachedVersion()
    {
        var builtIn = OpcodeTable.Embedded()?.Version ?? "";
        try
        {
            if (File.Exists(AppPaths.OpcodesOnline) && OpcodeTable.Parse(File.ReadAllText(AppPaths.OpcodesOnline)) is { } t &&
                string.CompareOrdinal(t.Version, builtIn) > 0) return t.Version;
        }
        catch (IOException) { }
        return builtIn;
    }

    public void Dispose()
    {
        _timer.Dispose();
        _http.Dispose();
    }
}
