namespace Looah;

/// <summary>
/// An engine's string factory: it shares short strings, so that repeated names and keys are often the same object,
/// and enforces the engine's length limit (design D2, D5). Sharing is only an optimisation. Strings compare by
/// content, so a miss costs time, never correctness.
/// </summary>
/// <remarks>
/// <para>Strings of up to <see cref="LuaString.ShortLength"/> bytes are looked up in two parts:</para>
/// <list type="bullet">
/// <item><b>pinned</b>: constants of loaded functions and names the host registers. A constant is held while its
/// owner is alive. The part holds each owner weakly and drops dead owners' strings when it would otherwise grow, so
/// unloading a mod frees its strings.</item>
/// <item><b>recent</b>: a fixed-size table indexed by hash, in which a new string replaces the one in its slot. It
/// bounds what scripts can make the engine keep, whatever they create (engine R4, R9). A pinned string found on a
/// miss is copied into its slot, so a hot constant costs one probe.</item>
/// </list>
/// <para>Not thread-safe: it belongs to one engine (engine R8).</para>
/// </remarks>
[System.Runtime.CompilerServices.SkipLocalsInit]   // every stackalloc buffer here is written before it is read
internal sealed class StringCache
{
    /// <summary>The recent part's default size, in entries (D-010).</summary>
    public const int DefaultRecentSize = 4096;

    /// <summary>
    /// The default string length limit, 256 MiB (D-050). A script that doubles a string then gets a catchable "string
    /// length overflow" rather than an <see cref="OutOfMemoryException"/>, which <c>pcall</c> can't catch (engine R4).
    /// </summary>
    public const int DefaultMaxLength = 256 * 1024 * 1024;

    private readonly LuaString?[] _recent;
    private readonly int _recentMask;
    private readonly bool _enabled;

    /// <summary>
    /// The places a pinned string may be in, from its hash's own (D-082). A script can load constants whose hashes are
    /// alike or near each other; without this limit every new short string in the engine would search all of them.
    /// </summary>
    internal const int MaxProbes = 32;

    // Pinned part: open addressing with linear probing, at most half full. A null owner pins for the engine's life.
    private LuaString?[] _pinned = new LuaString?[16];
    private WeakReference?[] _owners = new WeakReference?[16];
    private int _pinnedCount;

    // The weak reference made for the last owner, reused while consecutive pins share it.
    private WeakReference? _lastOwner;

    /// <summary>Creates a cache.</summary>
    /// <param name="recentSize">Entries in the recent part: 0, which disables all sharing, or a power of two.</param>
    /// <param name="maxLength">The longest string the engine may create.</param>
    public StringCache(int recentSize = DefaultRecentSize, int maxLength = DefaultMaxLength)
    {
        if (recentSize < 0 || (recentSize & (recentSize - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(recentSize), recentSize, "Must be 0 or a power of two.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(maxLength);
        _enabled = recentSize > 0;
        _recent = new LuaString?[Math.Max(recentSize, 1)];
        _recentMask = recentSize - 1;
        MaxLength = Math.Min(maxLength, Array.MaxLength);
    }

    /// <summary>A cache that shares nothing, for tests that strings behave the same either way.</summary>
    public static StringCache Disabled() => new(recentSize: 0);

    /// <summary>The engine's budget; null in tests of the cache alone.</summary>
    public MemoryBudget? Memory { get; init; }

    /// <summary>The longest string, in bytes, this engine may create (design D5).</summary>
    public int MaxLength { get; }

    /// <summary>How many strings the pinned part holds, live or not yet swept.</summary>
    public int PinnedCount => _pinnedCount;

    /// <summary>Gets a string with these bytes, shared if short.</summary>
    /// <exception cref="LuaException">"string length overflow": the string would pass <see cref="MaxLength"/>.</exception>
    public LuaString Get(ReadOnlySpan<byte> bytes)
    {
        CheckLength(bytes.Length);
        if (Shareable(bytes.Length))
        {
            return GetShort(bytes);
        }

        Memory?.Charge(MemoryBudget.StringBytes(bytes.Length));
        return LuaString.Create(bytes);
    }

    /// <summary>Gets a string holding <paramref name="text"/> as UTF-8, shared if short.</summary>
    /// <exception cref="LuaException">"string length overflow".</exception>
    public LuaString Get(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length <= LuaString.ShortLength)
        {
            // At most three bytes per UTF-16 unit, so 120 bytes always hold a 40-unit string.
            Span<byte> buffer = stackalloc byte[LuaString.ShortLength * 3];
            return Get(buffer[..LuaString.Utf8.GetBytes(text, buffer)]);
        }

        // More than 40 units is more than 40 bytes, so this string is never shared.
        if ((long)text.Length * 3 > MaxLength)   // GetMaxByteCount would overflow for very long text
        {
            CheckLength(LuaString.Utf8.GetByteCount(text));
        }

        Memory?.Charge(MemoryBudget.StringBytes(LuaString.Utf8.GetByteCount(text)));
        return new LuaString(LuaString.Utf8.GetBytes(text));
    }

    /// <summary>Concatenates two strings, as Lua's <c>..</c> does for strings.</summary>
    /// <exception cref="LuaException">"string length overflow".</exception>
    public LuaString Concat(LuaString a, LuaString b)
    {
        if (a.Length == 0)
        {
            return b;
        }

        if (b.Length == 0)
        {
            return a;
        }

        var length = (long)a.Length + b.Length;
        CheckLength(length);
        if (Shareable((int)length))
        {
            Span<byte> buffer = stackalloc byte[LuaString.ShortLength];
            a.AsSpan().CopyTo(buffer);
            b.AsSpan().CopyTo(buffer[a.Length..]);
            return GetShort(buffer[..(int)length]);
        }

        Memory?.Charge(MemoryBudget.StringBytes((int)length));
        var bytes = new byte[length];
        a.AsSpan().CopyTo(bytes);
        b.AsSpan().CopyTo(bytes.AsSpan(a.Length));
        return new LuaString(bytes);
    }

    /// <summary>
    /// Gets a string for a constant and keeps it shared while <paramref name="owner"/> is alive. Pass one owner per
    /// loaded chunk (the loader's root object, not each function's constants), since each distinct owner costs a weak
    /// handle. Pass null to pin for the engine's life, as for names the host registers.
    /// </summary>
    /// <exception cref="LuaException">"string length overflow".</exception>
    public LuaString Pin(ReadOnlySpan<byte> bytes, object? owner)
    {
        CheckLength(bytes.Length);
        if (!Shareable(bytes.Length))
        {
            return LuaString.Create(bytes);
        }

        var hash = LuaString.Hash(bytes);
        var index = FindPinned(bytes, hash);
        if (index >= 0)
        {
            // Keep the entry for whichever owner will live: the engine, or a live owner in place of a dead one.
            var current = _owners[index];
            if (current is not null && (owner is null || !current.IsAlive))
            {
                _owners[index] = OwnerReference(owner);
            }

            return _pinned[index]!;
        }

        if ((_pinnedCount + 1) * 2 > _pinned.Length)
        {
            Rebuild(minimumSize: _pinned.Length);
        }

        // A string the recent part already holds is reused, so a constant and a runtime string can be one object.
        var recent = _recent[hash & _recentMask];
        var str = recent is not null && recent.ContentEquals(bytes, hash) ? recent : LuaString.CreateShort(bytes, hash);
        Insert(str, hash, OwnerReference(owner));
        return str;
    }

    /// <summary>
    /// Drops pinned strings whose owners have died and shrinks the pinned part to fit what is left. The engine calls
    /// it after a full collection, so unloading code frees its constants without waiting for more code to load.
    /// </summary>
    public void Sweep() => Rebuild(minimumSize: 16);

    private bool Shareable(int length) => length <= LuaString.ShortLength && _enabled;

    private void CheckLength(long length)
    {
        if (length > MaxLength)
        {
            LuaThrow.StringLengthOverflow();
        }
    }

    private LuaString GetShort(ReadOnlySpan<byte> bytes)
    {
        var hash = LuaString.Hash(bytes);
        ref var slot = ref _recent[hash & _recentMask];
        var recent = slot;
        if (recent is not null && recent.ContentEquals(bytes, hash))
        {
            return recent;
        }

        // Also for a pinned string: whether one whose owner died is still here depends on .NET's collector, and the
        // charge must not.
        Memory?.Charge(MemoryBudget.StringBytes(bytes.Length));
        if (_pinnedCount > 0)
        {
            var pinned = FindPinned(bytes, hash);
            if (pinned >= 0)
            {
                return slot = _pinned[pinned]!;
            }
        }

        return slot = LuaString.CreateShort(bytes, hash);
    }

    private int FindPinned(ReadOnlySpan<byte> bytes, int hash)
    {
        var mask = _pinned.Length - 1;
        for (var probe = 0; probe < MaxProbes; probe++)
        {
            var i = (hash + probe) & mask;
            var entry = _pinned[i];
            if (entry is null)
            {
                return -1;
            }

            if (entry.ContentEquals(bytes, hash))
            {
                return i;
            }
        }

        return -1;
    }

    // Leaves out a string whose places are all taken: only its sharing is lost.
    private void Insert(LuaString str, int hash, WeakReference? owner)
    {
        var mask = _pinned.Length - 1;
        for (var probe = 0; probe < MaxProbes; probe++)
        {
            var i = (hash + probe) & mask;
            if (_pinned[i] is null)
            {
                _pinned[i] = str;
                _owners[i] = owner;
                _pinnedCount++;
                return;
            }
        }
    }

    // Drops strings whose owners have died, then sizes the table so what is left fills at most a quarter of it.
    private void Rebuild(int minimumSize)
    {
        var oldPinned = _pinned;
        var oldOwners = _owners;
        var live = 0;
        for (var i = 0; i < oldPinned.Length; i++)
        {
            if (oldPinned[i] is not null && (oldOwners[i] is null || oldOwners[i]!.IsAlive))
            {
                live++;
            }
            else
            {
                oldPinned[i] = null;
            }
        }

        var size = minimumSize;
        while ((live + 1) * 4 > size)
        {
            size *= 2;
        }

        _pinned = new LuaString?[size];
        _owners = new WeakReference?[size];
        _pinnedCount = 0;
        for (var i = 0; i < oldPinned.Length; i++)
        {
            if (oldPinned[i] is { } str)
            {
                Insert(str, str.GetHashCode(), oldOwners[i]);
            }
        }
    }

    private WeakReference? OwnerReference(object? owner)
    {
        if (owner is null)
        {
            return null;
        }

        if (_lastOwner is null || !ReferenceEquals(_lastOwner.Target, owner))
        {
            _lastOwner = new WeakReference(owner);
        }

        return _lastOwner;
    }
}
