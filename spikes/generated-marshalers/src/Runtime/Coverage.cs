using System.Buffers;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace Looah.Spikes.Interop;

// ---------------------------------------------------------------------------
// Type-coverage spike: runtime support the generated stubs call into.
// ---------------------------------------------------------------------------

/// <summary>Exposes an enum to Lua as a table of its names (design: class tables, task 3.1).</summary>
[AttributeUsage(AttributeTargets.Enum)]
public sealed class LuaEnumAttribute : Attribute;

/// <summary>Lists one instantiation of a generic <c>[LuaMember]</c> method Lua may call (design D2). Lua passes the type first.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class LuaGenericAttribute(params Type[] typeArguments) : Attribute
{
    public Type[] TypeArguments { get; } = typeArguments;
}

/// <summary>Pass this collection to and from Lua as a live view (userdata) instead of a copied table (design D3).</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.ReturnValue)]
public sealed class LuaCollectionViewAttribute : Attribute;

/// <summary>Converts one element type, so the generic collection views need no reflection. Generated per element type.</summary>
public interface ILuaElement<T>
{
    static abstract LuaValue ToLua(T value);

    static abstract bool TryFromLua(in LuaValue value, out T result, ref MarshalError error);
}

/// <summary>Helpers the generated stubs use.</summary>
public static class LuaInterop
{
    /// <summary>
    /// The name a type argument from Lua stands for: a string (<c>"int"</c>, <c>"string"</c>, a class name) or a class
    /// table, which carries its name in <c>__type</c>.
    /// </summary>
    public static string? TypeArg(in LuaValue v)
    {
        if (v.TryGetString(out var s)) return s;
        if (v.TryGetTable(out var t) && t["__type"].TryGetString(out var n)) return n;
        return null;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsInt32(in LuaValue v) => v.TryGetNumber(out var d) && d >= int.MinValue && d <= int.MaxValue && Math.Floor(d) == d;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsInt53(in LuaValue v) => v.TryGetNumber(out var d) && Math.Abs(d) <= 9007199254740992 && Math.Floor(d) == d;

    public static bool IsChar(in LuaValue v) => v.TryGetString(out var s) && s.Length == 1;

    public static bool TryToChar(in LuaValue v, out char c, ref MarshalError e)
    {
        if (v.TryGetString(out var s) && s.Length == 1)
        {
            c = s[0];
            return true;
        }

        c = default;
        return v.TryGetString(out _) ? e.Fail("expected a one-character string") : e.Mismatch("string", v);
    }

    /// <summary>The Lua types of <c>args[first..]</c>, for "no overload matches" errors (cold path).</summary>
    public static string TypeList(ReadOnlySpan<LuaValue> args, int first)
    {
        var parts = new List<string>();
        for (var i = first; i < args.Length; i++) parts.Add(args[i].Type.ToString().ToLowerInvariant());
        return string.Join(", ", parts);
    }

    /// <summary>Writes result <paramref name="i"/> if the caller asked for that many.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Put(Span<LuaValue> r, int i, in LuaValue v)
    {
        if (i < r.Length) r[i] = v;
    }

    /// <summary>
    /// Fills a pooled buffer from a table's array part, for a <c>Span&lt;T&gt;</c>/<c>ReadOnlySpan&lt;T&gt;</c> parameter.
    /// The caller returns it with <see cref="ReturnSpan{T}"/>.
    /// </summary>
    public static T[] RentFromTable<T, TElem>(in LuaValue v, out int length, string fn, int arg)
        where TElem : ILuaElement<T>
    {
        var e = default(MarshalError);
        if (!v.TryGetTable(out var t)) throw new LuaRuntimeException($"bad argument #{arg} to '{fn}': expected table, got {v.Type.ToString().ToLowerInvariant()}");
        var src = t.ArrayPart;
        length = src.Length;
        var buffer = ArrayPool<T>.Shared.Rent(Math.Max(1, length));
        for (var i = 0; i < length; i++)
        {
            if (!TElem.TryFromLua(src[i], out buffer[i], ref e))
            {
                ArrayPool<T>.Shared.Return(buffer);
                throw new LuaRuntimeException($"bad argument #{arg} to '{fn}': [{i + 1}]: {e}");
            }
        }

        return buffer;
    }

    /// <summary>Rents a buffer for <c>params ReadOnlySpan&lt;T&gt;</c> from the remaining arguments.</summary>
    public static T[] RentFromArgs<T, TElem>(ReadOnlySpan<LuaValue> args, int first, out int length, string fn)
        where TElem : ILuaElement<T>
    {
        var e = default(MarshalError);
        length = Math.Max(0, args.Length - first);
        var buffer = ArrayPool<T>.Shared.Rent(Math.Max(1, length));
        for (var i = 0; i < length; i++)
        {
            if (!TElem.TryFromLua(args[first + i], out buffer[i], ref e))
            {
                ArrayPool<T>.Shared.Return(buffer);
                throw new LuaRuntimeException($"bad argument #{first + i} to '{fn}': {e}");
            }
        }

        return buffer;
    }

    /// <summary>Allocates the array for a <c>params T[]</c> parameter: the callee may keep it, so it can't be pooled.</summary>
    public static T[] ArrayFromArgs<T, TElem>(ReadOnlySpan<LuaValue> args, int first, string fn)
        where TElem : ILuaElement<T>
    {
        var e = default(MarshalError);
        var n = Math.Max(0, args.Length - first);
        if (n == 0) return [];
        var result = new T[n];
        for (var i = 0; i < n; i++)
            if (!TElem.TryFromLua(args[first + i], out result[i], ref e)) throw new LuaRuntimeException($"bad argument #{first + i} to '{fn}': {e}");
        return result;
    }

    /// <summary>Writes a <c>Span&lt;T&gt;</c> argument's contents back into the Lua table; the stub returns the buffer in a finally.</summary>
    public static void CopyBack<T, TElem>(T[] buffer, int length, in LuaValue table)
        where TElem : ILuaElement<T>
    {
        table.TryGetTable(out var t);
        for (var i = 0; i < length; i++) t.Set(i + 1, TElem.ToLua(buffer[i]));
    }

    public static void ReturnSpan<T>(T[] buffer) =>
        ArrayPool<T>.Shared.Return(buffer, RuntimeHelpers.IsReferenceOrContainsReferences<T>());

    /// <summary>
    /// Lua 5.1's generic <c>for</c> (§2.4.5): calls <c>f(s, control)</c> until its first result is nil. A stand-in for
    /// the VM, so tests can run the iteration protocol the views implement.
    /// </summary>
    public static int ForIn(in LuaValue f, in LuaValue s, in LuaValue init, Func<LuaValue, LuaValue, bool> body)
    {
        var control = init;
        Span<LuaValue> args = new LuaValue[2];
        Span<LuaValue> results = new LuaValue[2];
        var n = 0;
        while (true)
        {
            args[0] = s;
            args[1] = control;
            results.Clear();
            LuaOps.Call(f, args, results);
            if (results[0].IsNil) return n;
            control = results[0];
            n++;
            if (!body(results[0], results[1])) return n;
        }
    }
}

/// <summary>
/// Maps each .NET object to one userdata (design D5): the same object always crosses as the same userdata, so
/// <c>rawequal</c> holds and anything stored on the userdata (its metatable) survives round trips. The table is
/// weak on the object, and an entry keeps its userdata alive only while the object lives.
/// </summary>
/// <remarks>
/// One cache per wrapper (each generated object or view type, each collection view), never one shared cache: the
/// same object may cross under two wrappers with different metatables, and a shared cache would hand the second
/// wrapper the first one's userdata, exposing members it hides. In M1 the caches belong to the Lua state too,
/// so userdata never leaks between states.
/// </remarks>
public sealed class LuaIdentity
{
    private readonly ConditionalWeakTable<object, LuaUserData> _cache = new();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public LuaValue Wrap(object target, LuaTable metatable)
    {
        if (_cache.TryGetValue(target, out var u)) return LuaValue.FromUserData(u);
        return WrapSlow(target, metatable, gc: false);
    }

    /// <summary><see cref="Wrap"/> for a type with <c>__gc</c>: the userdata queues itself for the host when it's collected.</summary>
    public LuaValue WrapWithGc(object target, LuaTable metatable)
    {
        if (_cache.TryGetValue(target, out var u)) return LuaValue.FromUserData(u);
        return WrapSlow(target, metatable, gc: true);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private LuaValue WrapSlow(object target, LuaTable metatable, bool gc)
    {
        var fresh = gc ? new LuaGcUserData(target, metatable) : new LuaUserData(target, metatable);
        return LuaValue.FromUserData(_cache.TryAdd(target, fresh) ? fresh : _cache.TryGetValue(target, out var won) ? won : fresh);
    }
}

/// <summary>A userdata whose finalizer only queues it: <c>__gc</c> runs when the host pumps <see cref="LuaFinalizers.Run"/>.</summary>
public sealed class LuaGcUserData(object target, LuaTable? metatable) : LuaUserData(target, metatable)
{
    ~LuaGcUserData() => LuaFinalizers.Enqueue(this);
}

/// <summary>
/// Pending <c>__gc</c> calls (design D5). The finalizer thread only enqueues; the host runs the handlers on its own
/// thread, at a time it chooses, which is all Lua 5.1 promises about <c>__gc</c> timing.
/// </summary>
public static class LuaFinalizers
{
    private static readonly ConcurrentQueue<LuaUserData> Pending = new();

    public static int Count => Pending.Count;

    internal static void Enqueue(LuaUserData u) => Pending.Enqueue(u);

    /// <summary>Runs every queued <c>__gc</c>; returns how many ran. Errors from a handler propagate after the queue entry is consumed.</summary>
    public static int Run()
    {
        var n = 0;
        while (Pending.TryDequeue(out var u))
        {
            if (u.Metatable?["__gc"].TryGetFunction(out var f) != true) continue;
            Span<LuaValue> args = [LuaValue.FromUserData(u)];
            f.Callback(args, []);
            n++;
        }

        return n;
    }
}

/// <summary>
/// One .NET delegate per Lua function and delegate type, so passing the same Lua function twice gives the same
/// delegate and <c>event -= handler</c> works (task 3.3). Weak on the function.
/// </summary>
public static class LuaDelegates<TDelegate>
    where TDelegate : Delegate
{
    // object, not TDelegate: ConditionalWeakTable's TValue carries a trimming annotation a delegate type can't meet.
    private static readonly ConditionalWeakTable<LuaFunction, object> Cache = new();

    public static TDelegate Get(LuaFunction f, Func<LuaFunction, TDelegate> create)
    {
        if (Cache.TryGetValue(f, out var d)) return (TDelegate)d;
        var fresh = create(f);
        return Cache.TryAdd(f, fresh) ? fresh : Cache.TryGetValue(f, out var won) ? (TDelegate)won : fresh;
    }
}

/// <summary>
/// A live view of a list as userdata (design D3): <c>v[i]</c> is 1-based, <c>v[#v + 1] = x</c> appends, <c>#v</c> is
/// the count, and <c>v:iter()</c> returns a stateless iterator for a generic <c>for</c>. One metatable per closed type.
/// </summary>
public static class LuaListView<T, TElem>
    where TElem : ILuaElement<T>
{
    private static readonly LuaFunction IterNext = new("list.iter.next", static (a, r) =>
    {
        var list = Self(a);
        var i = (int)a[1].AsNumber;
        if (i >= list.Count)
        {
            r[0] = default;
            return 1;
        }

        r[0] = i + 1;
        LuaInterop.Put(r, 1, TElem.ToLua(list[i]));
        return 2;
    });

    private static readonly LuaFunction Iter = new("list.iter", static (a, r) =>
    {
        r[0] = IterNext;
        LuaInterop.Put(r, 1, a[0]);
        LuaInterop.Put(r, 2, 0);
        return 3;
    });

    public static readonly LuaTable Metatable = Build();

    private static readonly LuaIdentity Identity = new();

    public static LuaValue ToLua(IList<T>? list) => list is null ? default : Identity.Wrap(list, Metatable);

    public static bool TryFromLua(in LuaValue v, out IList<T> list, ref MarshalError e)
    {
        if (v.TryGetUserData(out var u) && u.Target is IList<T> l)
        {
            list = l;
            return true;
        }

        list = null!;
        return e.Mismatch("list view", v);
    }

    private static IList<T> Self(ReadOnlySpan<LuaValue> a) =>
        a.Length > 0 && a[0].TryGetUserData(out var u) && u.Target is IList<T> l ? l : throw new LuaRuntimeException("expected a list view");

    private static LuaTable Build()
    {
        var mt = new LuaTable();
        mt["__index"] = new LuaFunction("list.__index", static (a, r) =>
        {
            var list = Self(a);
            if (a[1].TryGetNumber(out var d))
            {
                var i = (int)d;
                r[0] = i == d && i >= 1 && i <= list.Count ? TElem.ToLua(list[i - 1]) : default;
                return 1;
            }

            r[0] = a[1].TryGetString(out var s) && s == "iter" ? Iter : default;
            return 1;
        });
        mt["__newindex"] = new LuaFunction("list.__newindex", static (a, r) =>
        {
            var list = Self(a);
            var e = default(MarshalError);
            if (!a[1].TryGetNumber(out var d) || d != Math.Floor(d)) throw new LuaRuntimeException("list views take integer keys");
            var i = (int)d;
            if (!TElem.TryFromLua(a[2], out var x, ref e)) throw new LuaRuntimeException($"[{i}]: {e}");
            if (i >= 1 && i <= list.Count) list[i - 1] = x;
            else if (i == list.Count + 1) list.Add(x);
            else throw new LuaRuntimeException($"index {i} out of range for a list of {list.Count}");
            return 0;
        });
        mt["__len"] = new LuaFunction("list.__len", static (a, r) =>
        {
            r[0] = Self(a).Count;
            return 1;
        });
        return mt;
    }
}

/// <summary>A live view of a string-keyed dictionary: <c>v.key</c>, <c>v.key = x</c> (nil removes), and <c>v:iter()</c> over its pairs.</summary>
public static class LuaDictView<T, TElem>
    where TElem : ILuaElement<T>
{
    // The iterator snapshot lives in the control variable's slot as a userdata wrapping an enumerator: the
    // stateless protocol can't resume a Dictionary enumerator from a key, so this view is "stateful" (one alloc per loop).
    private static readonly LuaFunction IterNext = new("dict.iter.next", static (a, r) =>
    {
        var cursor = (Cursor)((LuaUserData)a[0].RawRef!).Target;
        if (!cursor.Enumerator.MoveNext())
        {
            r[0] = default;
            return 1;
        }

        var kv = cursor.Enumerator.Current;
        r[0] = kv.Key;
        LuaInterop.Put(r, 1, TElem.ToLua(kv.Value));
        return 2;
    });

    private static readonly LuaFunction Iter = new("dict.iter", static (a, r) =>
    {
        r[0] = IterNext;
        LuaInterop.Put(r, 1, LuaValue.FromUserData(new LuaUserData(new Cursor(Self(a).GetEnumerator()), null)));
        LuaInterop.Put(r, 2, default);
        return 3;
    });

    public static readonly LuaTable Metatable = Build();

    private static readonly LuaIdentity Identity = new();

    public static LuaValue ToLua(IDictionary<string, T>? d) => d is null ? default : Identity.Wrap(d, Metatable);

    public static bool TryFromLua(in LuaValue v, out IDictionary<string, T> d, ref MarshalError e)
    {
        if (v.TryGetUserData(out var u) && u.Target is IDictionary<string, T> x)
        {
            d = x;
            return true;
        }

        d = null!;
        return e.Mismatch("dictionary view", v);
    }

    private static IDictionary<string, T> Self(ReadOnlySpan<LuaValue> a) =>
        a.Length > 0 && a[0].TryGetUserData(out var u) && u.Target is IDictionary<string, T> d ? d : throw new LuaRuntimeException("expected a dictionary view");

    private sealed class Cursor(IEnumerator<KeyValuePair<string, T>> e)
    {
        public IEnumerator<KeyValuePair<string, T>> Enumerator { get; } = e;
    }

    private static LuaTable Build()
    {
        var mt = new LuaTable();
        mt["__index"] = new LuaFunction("dict.__index", static (a, r) =>
        {
            var d = Self(a);
            if (!a[1].TryGetString(out var k))
            {
                r[0] = default;
                return 1;
            }

            r[0] = d.TryGetValue(k, out var v) ? TElem.ToLua(v) : k == "iter" ? Iter : default;
            return 1;
        });
        mt["__newindex"] = new LuaFunction("dict.__newindex", static (a, r) =>
        {
            var d = Self(a);
            if (!a[1].TryGetString(out var k)) throw new LuaRuntimeException("dictionary views take string keys");
            if (a[2].IsNil)
            {
                d.Remove(k);
                return 0;
            }

            var e = default(MarshalError);
            if (!TElem.TryFromLua(a[2], out var x, ref e)) throw new LuaRuntimeException($"{k}: {e}");
            d[k] = x;
            return 0;
        });
        mt["__len"] = new LuaFunction("dict.__len", static (a, r) =>
        {
            r[0] = Self(a).Count;
            return 1;
        });
        return mt;
    }
}
