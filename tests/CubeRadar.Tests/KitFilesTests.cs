using DaevaKit.Kit;
using Xunit;

namespace CubeRadar.Tests;

/// <summary>The one-time move of the former German data names (einstellungen.json, kaempfe …) to English ones.</summary>
public sealed class KitFilesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "kitfiles_" + Guid.NewGuid().ToString("N"));

    public KitFilesTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
    }

    private string P(string name) => Path.Combine(_root, name);

    [Fact]
    public void MovesFilesAndFoldersWithTheirContent()
    {
        File.WriteAllText(P("einstellungen.json"), "{\"a\":1}");
        Directory.CreateDirectory(P("kaempfe"));
        File.WriteAllText(Path.Combine(P("kaempfe"), "pull.jsonl"), "x");

        KitFiles.MoveOld(_root, ("einstellungen.json", "settings.json"), ("kaempfe", "fights"));

        Assert.False(File.Exists(P("einstellungen.json")));
        Assert.Equal("{\"a\":1}", File.ReadAllText(P("settings.json")));
        Assert.False(Directory.Exists(P("kaempfe")));
        Assert.Equal("x", File.ReadAllText(Path.Combine(P("fights"), "pull.jsonl")));
    }

    [Fact]
    public void NeverOverwritesWhatIsThereAlready()
    {
        File.WriteAllText(P("einstellungen.json"), "old");
        File.WriteAllText(P("settings.json"), "new");
        Directory.CreateDirectory(P("verlauf"));
        Directory.CreateDirectory(P("history"));
        File.WriteAllText(Path.Combine(P("history"), "fights.jsonl"), "kept");

        KitFiles.MoveOld(_root, ("einstellungen.json", "settings.json"), ("verlauf", "history"));

        Assert.Equal("new", File.ReadAllText(P("settings.json")));
        Assert.Equal("old", File.ReadAllText(P("einstellungen.json")));
        Assert.True(Directory.Exists(P("verlauf")));
        Assert.Equal("kept", File.ReadAllText(Path.Combine(P("history"), "fights.jsonl")));
    }

    [Fact]
    public void MissingRootOrNamesAreNoError()
    {
        KitFiles.MoveOld(P("does-not-exist"), ("a", "b"));
        KitFiles.MoveOld(_root, ("fehler.log", "errors.log"));
        Assert.False(File.Exists(P("errors.log")));
    }

    [Fact]
    public void AFileInUseStaysUntilTheNextStart()
    {
        File.WriteAllText(P("fehler.log"), "x");
        using (new FileStream(P("fehler.log"), FileMode.Open, FileAccess.Read, FileShare.Read))
            KitFiles.MoveOld(_root, ("fehler.log", "errors.log"));
        Assert.True(File.Exists(P("fehler.log")));
        Assert.False(File.Exists(P("errors.log")));

        KitFiles.MoveOld(_root, ("fehler.log", "errors.log"));
        Assert.True(File.Exists(P("errors.log")));
    }
}
