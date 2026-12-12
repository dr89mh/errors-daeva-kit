using System.Reflection;
using System.Text.Json;
using DaevaKit.Kit;

namespace DaevaKit;

/// <summary>What the kit knows about a pet beyond its id: its name, its genus and where its souls come from.</summary>
internal sealed record PetInfo(string Name, string Genus, string From);

/// <summary>
/// Names of the pets by id. The game sends only ids; the names come from a table built into the kit
/// (<c>data/pets.json</c>, if there is one) and from <c>%APPDATA%\DaevaKit\pets.json</c>, which wins: a guild can fill in
/// or correct names without a new kit. Both look like
/// <c>{ "pets": { "1002": { "name": "…", "genus": "…", "from": "…" } } }</c>.
/// </summary>
internal static class PetData
{
    private static Dictionary<uint, PetInfo>? _all;

    public static IReadOnlyDictionary<uint, PetInfo> All => _all ??= Load();

    public static string NameOf(uint id) => All.TryGetValue(id, out var p) && p.Name.Length > 0 ? p.Name : $"Pet {id}";

    /// <summary>Read the tables again (the own file may have changed).</summary>
    public static void Reload() => _all = null;

    private static Dictionary<uint, PetInfo> Load()
    {
        var all = new Dictionary<uint, PetInfo>();
        try
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("pets.json");
            if (s is not null) Read(JsonDocument.Parse(s), all);
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            KitLog.Write("pets built in", ex);
        }
        var own = Path.Combine(KitPaths.Root, "pets.json");
        try
        {
            if (File.Exists(own)) Read(JsonDocument.Parse(File.ReadAllText(own)), all);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            KitLog.Write("pets " + own, ex);
        }
        return all;
    }

    private static void Read(JsonDocument doc, Dictionary<uint, PetInfo> into)
    {
        using (doc)
        {
            if (!doc.RootElement.TryGetProperty("pets", out var pets) || pets.ValueKind != JsonValueKind.Object) return;
            foreach (var p in pets.EnumerateObject())
            {
                if (!uint.TryParse(p.Name, out var id) || p.Value.ValueKind != JsonValueKind.Object) continue;
                into[id] = new PetInfo(Text(p.Value, "name"), Text(p.Value, "genus"), Text(p.Value, "from"));
            }
        }
    }

    private static string Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}
