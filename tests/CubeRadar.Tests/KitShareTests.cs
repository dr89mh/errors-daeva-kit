using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using DaevaKit;
using DaevaKit.Kit;

namespace CubeRadar.Tests;

/// <summary>Sharing results and logs with the guild's admin: the zip, what is removed from texts, the upload and the
/// admin's summary.</summary>
public class KitShareTests
{
    private static (string Name, byte[] Data) F(string name, string text) => (name, Encoding.UTF8.GetBytes(text));

    [Fact]
    public void AShareSaysWhatItIs()
    {
        var zip = KitShare.Pack("dps-tests", "abc123def456", new DateTime(2026, 12, 7, 16, 0, 0, DateTimeKind.Utc), [F("dps-tests.jsonl", "{}\n")]);
        Assert.Equal("dps-tests", KitShare.KindOf(zip));
        using var archive = new ZipArchive(new MemoryStream(zip));
        Assert.Equal([KitShare.Manifest, "dps-tests.jsonl"], archive.Entries.Select(e => e.FullName));
        using var manifest = JsonDocument.Parse(archive.GetEntry(KitShare.Manifest)!.Open());
        Assert.Equal("2026-12-07T16:00:00Z", manifest.RootElement.GetProperty("time").GetString());
        Assert.Equal("abc123def456", manifest.RootElement.GetProperty("pc").GetString());
    }

    [Fact]
    public void FightLogUploadsAndStrangeKindsAreToldApart()
    {
        using var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        using (var w = new StreamWriter(z.CreateEntry("fight.jsonl").Open())) w.Write("{}");
        Assert.Null(KitShare.KindOf(ms.ToArray())); // the announcer's fight logs: no manifest
        Assert.Null(KitShare.KindOf([1, 2, 3]));
        Assert.Equal("other", KitShare.KindOf(KitShare.Pack("..\\evil", "x", DateTime.UtcNow, []))); // never a path
    }

    [Fact]
    public void TextsLoseTheUserNameAndThePcName()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var text = $"at {profile}\\DaevaKit\\x.cs: user {Environment.UserName.ToUpperInvariant()} on {Environment.MachineName}";
        var clean = KitShare.Scrub(text);
        Assert.DoesNotContain(Environment.UserName, clean, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Environment.MachineName, clean, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("%USERPROFILE%\\DaevaKit\\x.cs", clean);
    }

    [Fact]
    public void ALongLogIsCutAtALineStart()
    {
        var path = Path.Combine(Path.GetTempPath(), "share-tail-" + Guid.NewGuid().ToString("N") + ".log");
        try
        {
            File.WriteAllText(path, string.Join("\n", Enumerable.Range(1, 1000).Select(i => $"line {i}")));
            var tail = KitShare.Tail(path, 100);
            Assert.StartsWith("…\nline ", tail);
            Assert.EndsWith("line 1000", tail);
            Assert.Equal("", KitShare.Tail(path + ".missing", 100));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void TheCodeIsTheEndOfTheUploadName()
    {
        Assert.Equal("4f2a1b9c", KitShare.CodeOf("{\"ok\":true,\"key\":\"u/2026-12-07T16-00-00-000Z_4f2a1b9c.zip\",\"size\":10}"));
        Assert.Equal("?", KitShare.CodeOf("not json"));
    }

    [Fact]
    public async Task AShareIsUploadedLikeTheFightLogs()
    {
        var port = Random.Shared.Next(41000, 49000);
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://localhost:{port}/");
        try
        {
            listener.Start();
        }
        catch (HttpListenerException)
        {
            return; // no local port on this machine: nothing to test
        }
        var old = Environment.GetEnvironmentVariable("RAIDANSAGER_UPLOAD_URL");
        Environment.SetEnvironmentVariable("RAIDANSAGER_UPLOAD_URL", $"http://localhost:{port}");
        try
        {
            var server = Task.Run(async () =>
            {
                var ctx = await listener.GetContextAsync();
                using var body = new MemoryStream();
                await ctx.Request.InputStream.CopyToAsync(body);
                var seen = (ctx.Request.Url!.AbsolutePath, ctx.Request.Headers["X-Upload-Token"], ctx.Request.Headers["X-Client-Id"],
                    ctx.Request.ContentType, KitShare.KindOf(body.ToArray()));
                var answer = Encoding.UTF8.GetBytes("{\"ok\":true,\"key\":\"u/2026-12-07T16-00-00-000Z_c0ffee12.zip\",\"size\":1}");
                ctx.Response.ContentType = "application/json";
                await ctx.Response.OutputStream.WriteAsync(answer);
                ctx.Response.Close();
                return seen;
            });
            var result = await KitShare.SendAsync("report", [F("report.txt", "hello")], "testpc000000", CancellationToken.None);
            Assert.Equal(new KitShare.Result("c0ffee12", null), result);
            Assert.Equal(("/upload", KitShare.UploadToken, "report", "application/zip", "report"), await server);
        }
        finally
        {
            Environment.SetEnvironmentVariable("RAIDANSAGER_UPLOAD_URL", old);
            listener.Stop();
        }
    }

    [Fact]
    public void TheAdminSeesReportsAndTestResultsByClassAndCp()
    {
        var root = Path.Combine(Path.GetTempPath(), "shared-" + Guid.NewGuid().ToString("N"));
        try
        {
            void Put(string kind, string name, params (string, byte[])[] files)
            {
                Directory.CreateDirectory(Path.Combine(root, kind));
                File.WriteAllBytes(Path.Combine(root, kind, name), KitShare.Pack(kind, "pc", new DateTime(2026, 12, 7, 16, 0, 0, DateTimeKind.Utc), files));
            }
            string T(string cls, long cp, double dps) =>
                $"{{\"time\":\"2026-12-07T16:00:00Z\",\"seconds\":60,\"class\":\"{cls}\",\"classId\":13,\"cp\":{cp},\"dps\":{dps},\"version\":\"1.0.5\"}}";
            Put("report", "2026-12-07T16-00-00-000Z_aa11bb22.zip", F("report.txt", "Errors Daeva Kit 1.0.5\n\nWhat went wrong:\nThe radar shows nothing\n"));
            Put("dps-tests", "2026-12-07T16-01-00-000Z_cc33dd44.zip", F("dps-tests.jsonl", T("Assassin", 232_900, 100_000) + "\n" + T("Assassin", 238_000, 120_000) + "\n"));
            // the same result shared again (another share) counts once; another CP band is a row of its own
            Put("dps-tests", "2026-12-07T16-02-00-000Z_ee55ff66.zip", F("dps-tests.jsonl", T("Assassin", 232_900, 100_000) + "\n" + T("Assassin", 255_000, 150_000) + "\n"));
            var output = new StringWriter();
            Assert.Equal(0, SharedCommand.Run(root, output));
            var text = output.ToString();
            Assert.Contains("Problem reports: 1", text);
            Assert.Contains("aa11bb22", text);
            Assert.Contains("The radar shows nothing", text);
            Assert.Contains("DPS test results: 3", text);
            var rows = text.Split('\n').Where(l => l.Contains("Assassin")).ToList();
            Assert.Equal(2, rows.Count);
            Assert.Contains("CP 220k–240k", rows[0]);
            Assert.Contains("2×", rows[0]);
            Assert.Contains("CP 240k–260k", rows[1]);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
