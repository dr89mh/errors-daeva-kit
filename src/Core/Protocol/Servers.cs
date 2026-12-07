namespace CubeRadar.Core.Protocol;

/// <summary>The Global-EU servers of Aion 2 with the short name the game shows after a player's name (e.g. "[PHE]"):
/// Elyos 1301–1322, Asmodians 2301–2322.</summary>
public static class Servers
{
    private static readonly Dictionary<ushort, (string Short, string Name)> Eu = new()
    {
        [1301] = ("SIE", "Siel"), [1302] = ("NEZ", "Nezekan"), [1303] = ("VAI", "Vaizel"), [1304] = ("KAI", "Kaisinel"),
        [1305] = ("YUS", "Yustiel"), [1306] = ("ARI", "Ariel"), [1307] = ("FRE", "Fregion"), [1308] = ("MES", "Meslamtaeda"),
        [1309] = ("HIT", "Hithanya"), [1310] = ("NAN", "Nania"), [1311] = ("TAH", "Tahavatha"), [1312] = ("LUT", "Luteros"),
        [1313] = ("PHE", "Phernos"), [1314] = ("DAM", "Daminu"), [1315] = ("KAS", "Kasaka"), [1316] = ("BAK", "Bakarma"),
        [1317] = ("TSE", "Tsenka"), [1318] = ("KOC", "Kochi"), [1319] = ("ISH", "Ishtar"), [1320] = ("TIA", "Tiamat"),
        [1321] = ("GAU", "Gauss"), [1322] = ("LAM", "Lamuatan"),
        [2301] = ("ISR", "Israphel"), [2302] = ("ZIK", "Zikel"), [2303] = ("TRI", "Triniel"), [2304] = ("LUM", "Lumiel"),
        [2305] = ("MAR", "Marchutan"), [2306] = ("AZP", "Azphel"), [2307] = ("ERE", "Ereshkigal"), [2308] = ("BER", "Beritra"),
        [2309] = ("NEM", "Nemon"), [2310] = ("HAD", "Hadala"), [2311] = ("LUD", "Ludra"), [2312] = ("ULG", "Ulgorn"),
        [2313] = ("MUN", "Munin"), [2314] = ("ODA", "Odar"), [2315] = ("ZEM", "Zemurru"), [2316] = ("KRO", "Kromede"),
        [2317] = ("QUA", "Quai"), [2318] = ("BAB", "Baba"), [2319] = ("FAF", "Fafnir"), [2320] = ("IND", "Indnath"),
        [2321] = ("AGN", "Agnita"), [2322] = ("ATI", "Atiel"),
    };

    /// <summary>The short name ("PHE"), null for an unknown server.</summary>
    public static string? Short(ushort id) => Eu.TryGetValue(id, out var s) ? s.Short : null;

    /// <summary>The full name ("Phernos"), null for an unknown server.</summary>
    public static string? Name(ushort id) => Eu.TryGetValue(id, out var s) ? s.Name : null;

    /// <summary>A plausible server id (the bands of all regions), for the decoders.</summary>
    public static bool Plausible(ushort id) => id is >= 1000 and <= 2999;
}
