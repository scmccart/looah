using System.Globalization;
using Microsoft.Extensions.ObjectPool;

namespace MiniVm;

/// <summary>How finished coroutines are reused (flyweights spike, F4).</summary>
public enum PoolKind
{
    /// <summary>Every coroutine is a new <see cref="LuaThread"/>.</summary>
    None,
    /// <summary><see cref="DefaultObjectPool{T}"/> from Microsoft.Extensions.ObjectPool (thread-safe).</summary>
    ObjectPool,
    /// <summary>An engine-owned array stack with no locking: the VM runs on one thread (D-028).</summary>
    FreeList,
}

/// <summary>The flyweights spike's candidates (design D2). All off by default.</summary>
public sealed record EngineOptions
{
    public static EngineOptions Default { get; } = new();

    /// <summary>F1: tables created without an array part start as <see cref="ShapedTable"/>s.</summary>
    public bool TableShapes { get; init; }

    /// <summary>F2: short strings made by <c>..</c> and <c>tostring</c> come from a bounded cache.</summary>
    public bool StringFlyweights { get; init; }

    /// <summary>F4: reuse the threads of coroutines that died unseen (<c>coroutine.wrap</c>, scheduler jobs).</summary>
    public PoolKind CoroutinePool { get; init; }
}

/// <summary>
/// F2: a direct-mapped cache of short strings. A concatenation is built in a stack buffer and looked up by
/// content; only a miss allocates. The cache is bounded (4,096 entries of at most 40 characters), so it needs no
/// weak references to stay small; a colliding string simply replaces the entry.
/// </summary>
public sealed class StringCache
{
    public const int MaxLength = 40;
    private const int Size = 4096;
    private const int SmallMin = -1024;
    private const int SmallMax = 1024;

    private static readonly string[] SmallInts = CreateSmallInts();

    private readonly string?[] _slots = new string?[Size];

    public long Hits;
    public long Misses;

    private static string[] CreateSmallInts()
    {
        var a = new string[SmallMax - SmallMin + 1];
        for (var i = 0; i < a.Length; i++) a[i] = (i + SmallMin).ToString(CultureInfo.InvariantCulture);
        return a;
    }

    public string Get(ReadOnlySpan<char> s)
    {
        var slot = string.GetHashCode(s) & (Size - 1);
        var c = _slots[slot];
        if (c is not null && s.SequenceEqual(c))
        {
            Hits++;
            return c;
        }

        Misses++;
        c = new string(s);
        _slots[slot] = c;
        return c;
    }

    /// <summary><c>tostring</c> of a number: cached for small integers, from the cache for other short results.</summary>
    public string FromNumber(double d)
    {
        Span<char> buf = stackalloc char[32];
        return NumberSpan(d, buf, out var s) is { } str ? str : Get(s);
    }

    /// <summary>F2's <c>..</c>: same result as <see cref="Ops.Concat"/>, without allocating when the result is cached.</summary>
    public Value Concat(in Value a, in Value b)
    {
        if (!((a.Ref is string || a.IsNumber) && (b.Ref is string || b.IsNumber))) return Ops.Concat(a, b);
        Span<char> ba = stackalloc char[32];
        Span<char> bb = stackalloc char[32];
        var sa = Text(a, ba);
        var sb = Text(b, bb);
        var len = sa.Length + sb.Length;
        if (len > MaxLength) return string.Concat(sa, sb);
        Span<char> r = stackalloc char[MaxLength];
        sa.CopyTo(r);
        sb.CopyTo(r[sa.Length..]);
        return Get(r[..len]);
    }

    private static ReadOnlySpan<char> Text(in Value v, Span<char> buf)
    {
        if (v.Ref is string s) return s;
        return NumberSpan(v.Number, buf, out var span) is { } str ? str : span;
    }

    /// <summary>A number's <c>%.14g</c> text: a cached string, or characters in <paramref name="buf"/> (returns null).</summary>
    private static string? NumberSpan(double d, Span<char> buf, out ReadOnlySpan<char> span)
    {
        span = default;
        if (d == Math.Floor(d) && !(d == 0 && double.IsNegative(d)))
        {
            if (d >= SmallMin && d <= SmallMax) return SmallInts[(int)d - SmallMin];
            if (Math.Abs(d) < 1e14 && ((long)d).TryFormat(buf, out var n, default, CultureInfo.InvariantCulture))
            {
                span = buf[..n];
                return null;
            }
        }

        return Value.FormatNumber(d);
    }
}

/// <summary>F4: where finished coroutine threads go to be reused.</summary>
public interface ICoroutinePool
{
    LuaThread? Rent();

    void Return(LuaThread t);
}

/// <summary>F4 with Microsoft.Extensions.ObjectPool's <see cref="DefaultObjectPool{T}"/>.</summary>
public sealed class ObjectPoolCoroutines(int maxDepth, int capacity = 64) : ICoroutinePool
{
    private readonly DefaultObjectPool<LuaThread> _pool = new(new Policy(maxDepth), capacity);

    public LuaThread? Rent() => _pool.Get();

    public void Return(LuaThread t) => _pool.Return(t);

    private sealed class Policy(int maxDepth) : PooledObjectPolicy<LuaThread>
    {
        public override LuaThread Create() => new(maxDepth, LuaEngine.CoroutineStack, LuaEngine.CoroutineFrames);

        // The engine resets a thread before returning it.
        public override bool Return(LuaThread obj) => true;
    }
}

/// <summary>F4 with an engine-owned free list: no locking, because one engine runs on one thread at a time.</summary>
public sealed class FreeListCoroutines(int capacity = 64) : ICoroutinePool
{
    private readonly LuaThread?[] _items = new LuaThread?[capacity];
    private int _count;

    public LuaThread? Rent()
    {
        if (_count == 0) return null;
        var t = _items[--_count];
        _items[_count] = null;
        return t;
    }

    public void Return(LuaThread t)
    {
        if (_count < _items.Length) _items[_count++] = t;
    }
}

/// <summary>
/// A host object that Lua indexes directly (flyweights spike, interop workload): what a generated userdata view's
/// <c>__index</c>/<c>__newindex</c> amount to (D-016). mini-vm has no userdata metatables, so this stands in for them.
/// </summary>
public interface ILuaIndexable
{
    Value Index(in Value key);

    void NewIndex(in Value key, in Value value);
}
