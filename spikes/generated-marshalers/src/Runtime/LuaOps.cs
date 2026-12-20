namespace Looah.Spikes.Interop;

/// <summary>
/// The VM operations the spike needs to exercise metatables from tests and
/// benchmarks: indexing, assignment, calls, <c>tostring</c>, equality,
/// arithmetic and length, following Lua 5.1's metamethod rules (§2.8).
/// </summary>
public static class LuaOps
{
    public static LuaTable? GetMetatable(in LuaValue v) => v.RawRef switch
    {
        LuaTable t => t.Metatable,
        LuaUserData u => u.Metatable,
        _ => null,
    };

    /// <summary><c>v[key]</c>.</summary>
    public static LuaValue Index(in LuaValue v, in LuaValue key)
    {
        LuaValue handler;
        if (v.TryGetTable(out var t))
        {
            var raw = t.Get(key);
            if (!raw.IsNil) return raw;
            var mt = t.Metatable;
            if (mt is null) return default;
            handler = mt["__index"];
            if (handler.IsNil) return default;
        }
        else
        {
            var mt = GetMetatable(v) ?? throw new LuaRuntimeException($"attempt to index a {v.Type} value");
            handler = mt["__index"];
            if (handler.IsNil) throw new LuaRuntimeException($"attempt to index a {v.Type} value");
        }

        if (handler.TryGetFunction(out var f)) return Call1(f, v, key);
        return Index(handler, key);
    }

    /// <summary><c>v[key] = value</c>.</summary>
    public static void NewIndex(in LuaValue v, in LuaValue key, in LuaValue value)
    {
        LuaValue handler;
        if (v.TryGetTable(out var t))
        {
            var mt = t.Metatable;
            if (mt is null || !t.Get(key).IsNil || (handler = mt["__newindex"]).IsNil)
            {
                t.Set(key, value);
                return;
            }
        }
        else
        {
            var mt = GetMetatable(v) ?? throw new LuaRuntimeException($"attempt to index a {v.Type} value");
            handler = mt["__newindex"];
            if (handler.IsNil) throw new LuaRuntimeException($"attempt to index a {v.Type} value");
        }

        if (handler.TryGetFunction(out var f))
        {
            Span<LuaValue> args = [v, key, value];
            Span<LuaValue> none = [];
            f.Callback(args, none);
            return;
        }

        NewIndex(handler, key, value);
    }

    /// <summary><c>obj:method(args...)</c>: look up the method, then call it with <c>obj</c> prepended.</summary>
    public static int Invoke(in LuaValue obj, string method, ReadOnlySpan<LuaValue> args, Span<LuaValue> results)
    {
        var fn = Index(obj, method);
        if (args.Length >= ArgBuffer.Size) return Call(fn, Prepend(obj, args), results);
        var buffer = default(ArgBuffer);
        Span<LuaValue> span = buffer;
        span[0] = obj;
        args.CopyTo(span[1..]);
        return Call(fn, span[..(args.Length + 1)], results);
    }

    /// <summary>Call a value, honouring <c>__call</c>.</summary>
    public static int Call(in LuaValue fn, ReadOnlySpan<LuaValue> args, Span<LuaValue> results)
    {
        if (fn.TryGetFunction(out var f)) return f.Callback(args, results);
        var mt = GetMetatable(fn);
        var handler = mt is null ? default : mt["__call"];
        if (!handler.TryGetFunction(out var h)) throw new LuaRuntimeException($"attempt to call a {fn.Type} value");
        if (args.Length >= ArgBuffer.Size) return h.Callback(Prepend(fn, args), results);
        var buffer = default(ArgBuffer);
        Span<LuaValue> span = buffer;
        span[0] = fn;
        args.CopyTo(span[1..]);
        return h.Callback(span[..(args.Length + 1)], results);
    }

    private static LuaValue[] Prepend(in LuaValue first, ReadOnlySpan<LuaValue> rest)
    {
        var buffer = new LuaValue[rest.Length + 1];
        buffer[0] = first;
        rest.CopyTo(buffer.AsSpan(1));
        return buffer;
    }

    public static LuaValue Call1(LuaFunction f, in LuaValue a, in LuaValue b)
    {
        Span<LuaValue> args = [a, b];
        Span<LuaValue> results = [default];
        return f.Callback(args, results) > 0 ? results[0] : default;
    }

    public static string ToLuaString(in LuaValue v)
    {
        var mt = GetMetatable(v);
        if (mt is not null && mt["__tostring"].TryGetFunction(out var f))
        {
            Span<LuaValue> args = [v];
            Span<LuaValue> results = [default];
            f.Callback(args, results);
            return results[0].TryGetString(out var s) ? s : throw new LuaRuntimeException("'__tostring' must return a string");
        }

        return v.ToString();
    }

    /// <summary><c>a == b</c>: raw equality, then <c>__eq</c> when both are tables or both userdata with the same handler.</summary>
    public static bool Equal(in LuaValue a, in LuaValue b)
    {
        if (a.Equals(b)) return true;
        if (a.Type != b.Type || (a.Type != LuaType.Table && a.Type != LuaType.Userdata)) return false;
        var h1 = GetMetatable(a) is { } m1 ? m1["__eq"] : default;
        var h2 = GetMetatable(b) is { } m2 ? m2["__eq"] : default;
        if (h1.IsNil || !h1.Equals(h2) || !h1.TryGetFunction(out var f)) return false;
        return Call1(f, a, b).IsTruthy;
    }

    /// <summary>Binary arithmetic (<c>__add</c>, <c>__sub</c>, …): numbers directly, else the first operand's handler, then the second's.</summary>
    public static LuaValue Arith(string evt, in LuaValue a, in LuaValue b)
    {
        if (a.TryGetNumber(out var x) && b.TryGetNumber(out var y))
        {
            return evt switch
            {
                "__add" => x + y,
                "__sub" => x - y,
                "__mul" => x * y,
                "__div" => x / y,
                _ => throw new LuaRuntimeException(evt),
            };
        }

        var h = GetMetatable(a) is { } ma ? ma[evt] : default;
        if (h.IsNil && GetMetatable(b) is { } mb) h = mb[evt];
        if (!h.TryGetFunction(out var f)) throw new LuaRuntimeException("attempt to perform arithmetic on a non-number value");
        return Call1(f, a, b);
    }

    /// <summary><c>a &lt; b</c>: numbers and strings directly, else a shared <c>__lt</c> handler.</summary>
    public static bool LessThan(in LuaValue a, in LuaValue b)
    {
        if (a.TryGetNumber(out var x) && b.TryGetNumber(out var y)) return x < y;
        if (a.TryGetString(out var s1) && b.TryGetString(out var s2)) return string.CompareOrdinal(s1, s2) < 0;
        var h1 = GetMetatable(a) is { } m1 ? m1["__lt"] : default;
        var h2 = GetMetatable(b) is { } m2 ? m2["__lt"] : default;
        if (h1.IsNil || !h1.Equals(h2) || !h1.TryGetFunction(out var f)) throw new LuaRuntimeException($"attempt to compare two {a.Type} values");
        return Call1(f, a, b).IsTruthy;
    }

    public static LuaValue Len(in LuaValue v)
    {
        if (v.TryGetString(out var s)) return s.Length;
        if (v.TryGetTable(out var t)) return t.Length; // 5.1: no __len for tables
        var mt = GetMetatable(v);
        if (mt is not null && mt["__len"].TryGetFunction(out var f)) return Call1(f, v, default);
        throw new LuaRuntimeException($"attempt to get length of a {v.Type} value");
    }
}

/// <summary>Stack space for up to eight values: <c>stackalloc</c> can't hold managed references, an inline array can.</summary>
[System.Runtime.CompilerServices.InlineArray(Size)]
public struct ArgBuffer
{
    public const int Size = 8;
    private LuaValue _element;
}
