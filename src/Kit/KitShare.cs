using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DaevaKit.Kit;

/// <summary>
/// Shares results and logs with the guild's admin, through the upload service the raid announcer uses for its fight logs
/// (a Cloudflare Worker, <c>server/upload-worker</c>; no change there was needed). A share is a zip with
/// <see cref="Manifest"/> (what it is, the kit version, the time, an anonymous id of this PC) and the files. Nothing goes
/// out without a click, never player names; the Windows user name is removed from texts. The admin collects the shares
/// with <c>DaevaKit ansager collect</c> into <see cref="SharedFolder"/>\&lt;kind&gt;.
/// For tests: RAIDANSAGER_UPLOAD_URL points at another service.
/// </summary>
public static class KitShare
{
    public const string DefaultService = "https://raidansager-upload.raidannouncer.workers.dev";

    /// <summary>Same value as UPLOAD_TOKEN in server/upload-worker/wrangler.toml; not a secret, it only keeps random
    /// scanners away.</summary>
    public const string UploadToken = "ra1-StEqRMONlmt418Gtl69V-g3_";

    /// <summary>The file in a share's zip that says what it is (fight log uploads have none).</summary>
    public const string Manifest = "share.json";

    /// <summary>The service takes up to 20 MB.</summary>
    public const int MaxBytes = 19 * 1024 * 1024;

    public static string Service =>
        (Environment.GetEnvironmentVariable("RAIDANSAGER_UPLOAD_URL") is { Length: > 0 } url ? url : DefaultService).TrimEnd('/');

    private static string KitRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DaevaKit");

    /// <summary>Where the admin's collect puts the shares, one folder per kind.</summary>
    public static string SharedFolder => Path.Combine(KitRoot, "shared");

    /// <summary>The kit's version (of the program that runs).</summary>
    public static string AppVersion =>
        (Assembly.GetEntryAssembly() ?? typeof(KitShare).Assembly).GetName().Version?.ToString(3) ?? "0";

    /// <summary>What came back: the share's code (to tell the admin) or why it failed, in words for the user.</summary>
    public sealed record Result(string? Code, string? Error);

    /// <summary>Sends <paramref name="files"/> as one share of <paramref name="kind"/> ("report", "dps-tests" …).</summary>
    public static Task<Result> SendAsync(string kind, IReadOnlyList<(string Name, byte[] Data)> files, CancellationToken ct = default) =>
        SendAsync(kind, files, PcId(), ct);

    /// <summary>As above, with the id of the PC given (tests).</summary>
    public static async Task<Result> SendAsync(string kind, IReadOnlyList<(string Name, byte[] Data)> files, string pc, CancellationToken ct)
    {
        var zip = Pack(kind, pc, DateTime.UtcNow, files);
        if (zip.Length > MaxBytes) return new Result(null, "Too large to send (more than 19 MB).");
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DaevaKit", AppVersion));
        using var request = new HttpRequestMessage(HttpMethod.Post, Service + "/upload") { Content = new ByteArrayContent(zip) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        request.Headers.Add("X-Upload-Token", UploadToken);
        request.Headers.Add("X-App-Version", AppVersion);
        request.Headers.Add("X-Fights", "0");
        request.Headers.Add("X-Client-Id", kind); // shown in the admin's list next to the upload
        try
        {
            using var response = await http.SendAsync(request, ct);
            var body = (await response.Content.ReadAsStringAsync(ct)).Trim();
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                return new Result(null, "The daily limit of the upload service is reached. Please try again tomorrow.");
            if (!response.IsSuccessStatusCode)
                return new Result(null, $"The upload service refused it ({(int)response.StatusCode} {body}).");
            return new Result(CodeOf(body), null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new Result(null, "No connection to the upload service.");
        }
    }

    /// <summary>The short code of a share from the service's answer (<c>{"key":"u/&lt;time&gt;_&lt;code&gt;.zip"}</c>).</summary>
    public static string CodeOf(string answer)
    {
        try
        {
            using var doc = JsonDocument.Parse(answer);
            var key = doc.RootElement.GetProperty("key").GetString() ?? "";
            var name = Path.GetFileNameWithoutExtension(key);
            var at = name.LastIndexOf('_');
            return at >= 0 ? name[(at + 1)..] : name;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return "?";
        }
    }

    /// <summary>The zip of a share: <see cref="Manifest"/> and the files.</summary>
    public static byte[] Pack(string kind, string pc, DateTime utc, IReadOnlyList<(string Name, byte[] Data)> files)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var manifest = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
            {
                ["kind"] = kind,
                ["version"] = AppVersion,
                ["time"] = utc.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture),
                ["pc"] = pc,
                ["files"] = files.Select(f => f.Name).ToArray(),
            }, new JsonSerializerOptions { WriteIndented = true });
            Add(zip, Manifest, manifest);
            foreach (var (name, data) in files) Add(zip, name, data);
        }
        return ms.ToArray();
    }

    private static void Add(ZipArchive zip, string name, byte[] data)
    {
        using var s = zip.CreateEntry(name, CompressionLevel.SmallestSize).Open();
        s.Write(data);
    }

    /// <summary>The kind of an uploaded zip (from its <see cref="Manifest"/>), null for fight log uploads or anything else.</summary>
    public static string? KindOf(byte[] zip)
    {
        try
        {
            using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
            if (archive.GetEntry(Manifest) is not { } entry) return null;
            using var s = entry.Open();
            using var doc = JsonDocument.Parse(s);
            var kind = doc.RootElement.GetProperty("kind").GetString();
            // a folder name: letters, digits and dashes only
            return kind is { Length: > 0 and <= 32 } && kind.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ? kind : "other";
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or KeyNotFoundException or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    /// <summary>A text without what could tell who you are: the profile folder, the Windows user name and the PC name.</summary>
    public static string Scrub(string text)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (profile.Length > 3) text = text.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        foreach (var (name, by) in new[] { (Environment.UserName, "<user>"), (Environment.MachineName, "<pc>") })
            if (name.Length >= 3) text = Regex.Replace(text, Regex.Escape(name), by, RegexOptions.IgnoreCase);
        return text;
    }

    /// <summary>The end of a text file (logs grow), scrubbed; empty if it is missing.</summary>
    public static string Tail(string path, int maxBytes)
    {
        try
        {
            if (!File.Exists(path)) return "";
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var start = Math.Max(0, f.Length - maxBytes);
            f.Position = start;
            var text = new StreamReader(f, Encoding.UTF8).ReadToEnd();
            if (start > 0 && text.IndexOf('\n') is var nl and >= 0) text = "…\n" + text[(nl + 1)..];
            return Scrub(text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    /// <summary>An anonymous id of this PC (random, kept in %APPDATA%\DaevaKit\share-id.txt): tells the shares of one PC
    /// apart, nothing more.</summary>
    public static string PcId()
    {
        var file = Path.Combine(KitRoot, "share-id.txt");
        try
        {
            if (File.Exists(file) && File.ReadAllText(file).Trim() is { Length: 12 } id) return id;
            var fresh = Guid.NewGuid().ToString("N")[..12];
            Directory.CreateDirectory(KitRoot);
            File.WriteAllText(file, fresh);
            return fresh;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "unknown";
        }
    }
}
