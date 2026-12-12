using System.Reflection;
using System.Text.Json;
using DaevaKit.Kit;

namespace DaevaKit;

/// <summary>What the kit knows about a pet beyond its id: its name, its genus, where its souls come from and the item
/// "Pet: …" that shops sell for it (0: none known).</summary>
internal sealed record PetInfo(string Name, string Genus, string From, uint Item = 0);

/// <summary>
/// Names of the pets by id. The game sends only ids; the names come from a table built into the kit
/// (<c>data/pets.json</c>, if there is one) and from <c>%APPDATA%\DaevaKit\pets.json</c>, which wins: a guild can fill in
/// or correct names without a new kit. Both look like
/// <c>{ "pets": { "1002": { "name": "…", "genus": "…", "from": "…", "item": 534760001 } } }</c>.
/// </summary>
internal static class PetData
{
    private static Dictionary<uint, PetInfo>? _all;
    private static Dictionary<uint, uint>? _byItem;

    public static IReadOnlyDictionary<uint, PetInfo> All => _all ??= Load();

    /// <summary>The pet a shop's item "Pet: …" is for, 0 if it is no pet.</summary>
    public static uint PetOfItem(uint item)
    {
        var map = _byItem ??= All.Where(p => p.Value.Item != 0).GroupBy(p => p.Value.Item).ToDictionary(g => g.Key, g => g.First().Key);
        return map.GetValueOrDefault(item);
    }

    public static string NameOf(uint id) => All.TryGetValue(id, out var p) && p.Name.Length > 0 ? p.Name : $"Pet {id}";

    /// <summary>Read the tables again (the own file may have changed).</summary>
    public static void Reload()
    {
        _all = null;
        _byItem = null;
    }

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
                // an own file may name only some fields: the others stay as built in
                into.TryGetValue(id, out var was);
                var item = p.Value.TryGetProperty("item", out var it) && it.ValueKind == JsonValueKind.Number &&
                           it.TryGetUInt32(out var n) ? n : was?.Item ?? 0;
                into[id] = new PetInfo(Or(Text(p.Value, "name"), was?.Name), Or(Text(p.Value, "genus"), was?.Genus),
                    Or(Text(p.Value, "from"), was?.From), item);
            }
        }
    }

    private static string Or(string value, string? was) => value.Length > 0 ? value : was ?? "";

    private static string Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}
