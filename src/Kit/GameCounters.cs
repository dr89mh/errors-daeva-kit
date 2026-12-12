using System.Buffers.Binary;

namespace DaevaKit.Kit;

/// <summary>One of the game's counters (entries left, tickets, Odyle energy, time budgets) as the game sent it.
/// <paramref name="Bonus"/> comes on top of the count (e.g. crafted Odyle energy); the times are in ms.</summary>
public readonly record struct KitCounter(uint Id, long Count, long Bonus, long TimeMs, long BonusTimeMs);

/// <summary>The counters of a character as last sent (<see cref="SeenMs"/>: unix ms of the last change).
/// <see cref="Version"/> grows with every change. <see cref="Complete"/>: the game's whole list came for this log-in
/// (false when the kit started in the middle of the game: then only the changes since are in it). <see cref="Pets"/>:
/// the pet collection from the log-in (null if the kit did not see one), <see cref="PetsMs"/> when it came.
/// <see cref="Shop"/>: the pages of a shop opened (the Black Cloud Merchant). <see cref="Daily"/>: Kinah today, Abyss
/// points, duty missions and supply as last sent.</summary>
public sealed record KitCounters(string Character, IReadOnlyDictionary<uint, KitCounter> Values, long SeenMs, int Version,
    bool Complete = true, KitPets? Pets = null, long PetsMs = 0, IReadOnlyList<KitShop>? Shop = null, long ShopMs = 0,
    KitDaily? Daily = null);

/// <summary>
/// The game's counter frames, found in our own captures and checked against what the game showed at the same time:
/// <list type="bullet">
/// <item><c>0B 61</c>: all counters of the character, sent whenever a connection to a game server starts (log-in,
/// entering an instance), shortly before the own info. The number of entries (varint), then the entries.</item>
/// <item><c>0C 61</c>: one counter changed. A byte (1: an amount u32 follows at the end), the entry, the reason
/// (1 refilled, 2 regenerated or reset, 3 used) and the amount.</item>
/// </list>
/// An entry: flags u8, the id u32, then by flag 0x01 a time u64 (ms), 0x02 a second time u64 (ms), 0x04 the count
/// (varint), 0x08 the bonus (varint). A missing count or bonus is 0.
/// </summary>
public static class CounterFrames
{
    /// <summary>All counters from a <c>0B 61</c> frame; false (and nothing in <paramref name="into"/>) if it does not
    /// read as one.</summary>
    public static bool TryParseList(ReadOnlySpan<byte> b, List<KitCounter> into)
    {
        into.Clear();
        var i = 0;
        if (!Varint(b, ref i, out var n) || n is < 1 or > 4096) return false;
        for (var k = 0; k < n; k++)
        {
            if (!Entry(b, ref i, out var c))
            {
                into.Clear();
                return false;
            }
            into.Add(c);
        }
        return true;
    }

    /// <summary>The counter from a <c>0C 61</c> frame.</summary>
    public static bool TryParseUpdate(ReadOnlySpan<byte> b, out KitCounter counter)
    {
        counter = default;
        if (b.Length < 7 || b[0] > 1) return false;
        var i = 1;
        return Entry(b, ref i, out counter) && i < b.Length;
    }

    private static bool Entry(ReadOnlySpan<byte> b, ref int i, out KitCounter counter)
    {
        counter = default;
        if (i + 5 > b.Length) return false;
        var flags = b[i];
        if ((flags & ~0x0F) != 0) return false;
        var id = BinaryPrimitives.ReadUInt32LittleEndian(b[(i + 1)..]);
        i += 5;
        long time = 0, time2 = 0, count = 0, bonus = 0;
        if ((flags & 0x01) != 0 && !Long(b, ref i, out time)) return false;
        if ((flags & 0x02) != 0 && !Long(b, ref i, out time2)) return false;
        if ((flags & 0x04) != 0 && !Varint(b, ref i, out count)) return false;
        if ((flags & 0x08) != 0 && !Varint(b, ref i, out bonus)) return false;
        counter = new KitCounter(id, count, bonus, time, time2);
        return true;
    }

    private static bool Long(ReadOnlySpan<byte> b, ref int i, out long v)
    {
        v = 0;
        if (i + 8 > b.Length) return false;
        v = BinaryPrimitives.ReadInt64LittleEndian(b[i..]);
        i += 8;
        return true;
    }

    private static bool Varint(ReadOnlySpan<byte> b, ref int i, out long v)
    {
        v = 0;
        for (var shift = 0; shift < 63; shift += 7)
        {
            if (i >= b.Length) return false;
            var x = b[i++];
            v |= (long)(x & 0x7F) << shift;
            if (x < 0x80) return true;
        }
        return false;
    }
}

/// <summary>
/// Whose counters: a whole list comes just before the own info (log-in, a new server) and waits for it; a change goes to
/// the character logged in. When the kit starts in the middle of the game, changes count from the first own info on.
/// Frames come on the capture thread, <see cref="Current"/> is read on the UI thread.
/// </summary>
public sealed class CounterTracker
{
    private readonly object _gate = new();
    private readonly List<KitCounter> _list = new();
    private readonly Dictionary<string, KitCounters> _byCharacter = new(StringComparer.Ordinal);
    private Dictionary<uint, KitCounter>? _pending;
    private Dictionary<uint, KitCounter> _values = new();
    private KitPets? _pendingPets, _pets;
    private long _pendingPetsMs, _petsMs;
    private readonly Dictionary<byte, KitShop> _shop = new();
    private long _shopMs;
    private KitDaily _daily = new();
    private KitDaily? _pendingDaily;
    /// <summary>Frames of the day that came outside a log-in: they wait <see cref="HoldMs"/> for a whole list, which
    /// would make them the next character's (the Abyss points come just before it).</summary>
    private readonly List<(DailyKind Kind, byte[] Body, long Ms)> _held = new();
    private volatile int _heldCount;
    private string? _owner;
    private bool _complete;
    private int _version;
    private volatile KitCounters? _current;

    /// <summary>The counters of the character logged in as last known, null before any.</summary>
    public KitCounters? Current => _current;

    /// <summary>The last counters of every character seen since the start (a quick change of characters loses none).</summary>
    public IReadOnlyList<KitCounters> All
    {
        get
        {
            lock (_gate) return _byCharacter.Values.ToList();
        }
    }

    /// <summary>A <c>0B 61</c> (<paramref name="whole"/>) or <c>0C 61</c> frame.</summary>
    public void OnFrame(bool whole, ReadOnlySpan<byte> body, long nowMs)
    {
        lock (_gate)
        {
            if (whole)
            {
                if (!CounterFrames.TryParseList(body, _list)) return;
                Release(nowMs);
                _pending = _list.ToDictionary(c => c.Id);
                // what came just before belongs to this log-in
                foreach (var (kind, held, ms) in _held)
                    if (DailyFrames.TryApply(kind, held, ms, _pendingDaily ?? new KitDaily(), out var d)) _pendingDaily = d;
                _held.Clear();
                _heldCount = 0;
                return;
            }
            if (!CounterFrames.TryParseUpdate(body, out var c)) return;
            if (_pending is { } pending) pending[c.Id] = c;
            else if (_owner is not null)
            {
                _values[c.Id] = c;
                Publish(nowMs);
            }
        }
    }

    /// <summary>A frame of the day (<see cref="DailyFrames"/>): during a log-in it is the next character's, else the
    /// character's logged in, after a short wait (<see cref="Flush"/>).</summary>
    public void OnDaily(DailyKind kind, ReadOnlySpan<byte> body, long nowMs)
    {
        lock (_gate)
        {
            Release(nowMs);
            if (_pending is not null)
            {
                if (DailyFrames.TryApply(kind, body, nowMs, _pendingDaily ?? new KitDaily(), out var d)) _pendingDaily = d;
                return;
            }
            _held.Add((kind, body.ToArray(), nowMs));
            _heldCount = _held.Count;
        }
    }

    /// <summary>Call with every frame (cheap): frames of the day that waited long enough go to the character logged in.</summary>
    public void Flush(long nowMs)
    {
        if (_heldCount == 0) return;
        lock (_gate) Release(nowMs);
    }

    private const long HoldMs = 1500;

    private void Release(long nowMs)
    {
        if (_held.Count == 0) return;
        var changed = false;
        for (var i = 0; i < _held.Count; i++)
        {
            var (kind, body, ms) = _held[i];
            if (nowMs - ms < HoldMs) continue;
            if (_owner is not null && DailyFrames.TryApply(kind, body, ms, _daily, out var d))
            {
                _daily = d;
                changed = true;
            }
            _held.RemoveAt(i--);
        }
        _heldCount = _held.Count;
        if (changed) Publish(nowMs);
    }

    /// <summary>A <c>00 90</c> frame: the pet collection, which comes just before the own info of the log-in and waits
    /// for it.</summary>
    public void OnPets(ReadOnlySpan<byte> body, long nowMs)
    {
        if (!PetFrames.TryParse(body, out var pets)) return;
        lock (_gate)
        {
            _pendingPets = pets;
            _pendingPetsMs = nowMs;
        }
    }

    /// <summary>A pet frame while playing (souls, a level, souls used up): changes the collection of this log-in. Without
    /// one (the kit started in the middle of the game) there is nothing to change; the next log-in brings it whole.</summary>
    public void OnPetChange(PetChange kind, ReadOnlySpan<byte> body, long nowMs)
    {
        if (!PetFrames.TryParseChange(kind, body, out var id, out var value)) return;
        lock (_gate)
        {
            if (_pets is not { } pets || _owner is null) return;
            _pets = PetFrames.Apply(pets, kind, id, value);
            _petsMs = nowMs;
            Publish(nowMs);
        }
    }

    /// <summary>A <c>91 56</c> frame: a page of a shop the character logged in opened. Pages whose products changed since
    /// are dropped.</summary>
    public void OnShop(ReadOnlySpan<byte> body, long nowMs)
    {
        if (!ShopFrames.TryParse(body, out var shop)) return;
        lock (_gate)
        {
            if (_owner is null) return;
            foreach (var old in _shop.Where(p => p.Value.RefreshMs <= nowMs).Select(p => p.Key).ToList()) _shop.Remove(old);
            _shop[shop.Page] = shop;
            _shopMs = nowMs;
            Publish(nowMs);
        }
    }

    /// <summary>The own info: who is logged in.</summary>
    public void OnSelf(string name, long nowMs)
    {
        if (name.Length == 0) return;
        lock (_gate)
        {
            var publish = false;
            if (_pending is { } list)
            {
                _pending = null;
                _values = list;
                if (_owner != name)
                {
                    _pets = null; // entering an instance brings the counters again, not the pets
                    _shop.Clear(); // every character has its own shop
                    _daily = new KitDaily();
                }
                if (_pendingDaily is { } daily) _daily = Merge(_daily, daily);
                _pendingDaily = null;
                _owner = name;
                _complete = true;
                publish = true;
            }
            else if (_owner != name)
            {
                _owner = name;
                _complete = false;
                _values = new Dictionary<uint, KitCounter>();
                _pets = null;
                _shop.Clear();
                _daily = new KitDaily();
            }
            // the pets of this log-in (an old one, e.g. from before a missed own info, is not this character's)
            if (_pendingPets is { } pets)
            {
                if (Math.Abs(nowMs - _pendingPetsMs) <= PetsWaitMs)
                {
                    _pets = pets;
                    _petsMs = _pendingPetsMs;
                    publish = true;
                }
                _pendingPets = null;
            }
            if (publish) Publish(nowMs);
        }
    }

    /// <summary>How long a pet collection waits for the own info (they come together).</summary>
    private const long PetsWaitMs = 120_000;

    /// <summary>The parts of <paramref name="news"/> that came, over <paramref name="old"/>.</summary>
    private static KitDaily Merge(KitDaily old, KitDaily news) => old with
    {
        KinahToday = news.KinahMs > 0 ? news.KinahToday : old.KinahToday, KinahMs = Math.Max(old.KinahMs, news.KinahMs),
        AbyssGained = news.AbyssMs > 0 ? news.AbyssGained : old.AbyssGained,
        AbyssLimit = news.AbyssMs > 0 ? news.AbyssLimit : old.AbyssLimit, AbyssMs = Math.Max(old.AbyssMs, news.AbyssMs),
        DutyDone = news.DutyMs > 0 ? news.DutyDone : old.DutyDone, DutyMs = Math.Max(old.DutyMs, news.DutyMs),
        Supply = news.SupplyMs > 0 ? news.Supply : old.Supply, SupplyMs = Math.Max(old.SupplyMs, news.SupplyMs),
    };

    private void Publish(long nowMs)
    {
        if (_owner is not { } owner) return;
        var now = new KitCounters(owner, new Dictionary<uint, KitCounter>(_values), nowMs, ++_version, _complete,
            _pets, _pets is null ? 0 : _petsMs, _shop.Count == 0 ? null : _shop.Values.OrderBy(p => p.Page).ToList(), _shopMs,
            _daily);
        _byCharacter[owner] = now;
        _current = now;
    }
}
