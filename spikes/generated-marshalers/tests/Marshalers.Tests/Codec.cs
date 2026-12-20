using Looah.Spikes.Interop;
using Looah.Spikes.Reflection;

namespace Looah.Spikes.Tests;

public delegate bool TryFrom<T>(in LuaValue value, out T result, ref MarshalError error);

/// <summary>One implementation's pair of conversions, so the same test cases run against hand-written, generated and reflection code.</summary>
public sealed record Codec<T>(Func<T, LuaValue> To, TryFrom<T> From)
{
    public T RoundTrip(T value) => Read(To(value));

    public T Read(LuaValue v)
    {
        var e = default(MarshalError);
        Assert.True(From(v, out var r, ref e), e.ToString());
        return r;
    }

    public MarshalError Fail(LuaValue v)
    {
        var e = default(MarshalError);
        Assert.False(From(v, out _, ref e), "expected the conversion to fail");
        Assert.True(e.HasError);
        return e;
    }
}

public static class Codecs
{
    public static Codec<T> Generated<T>()
        where T : ILuaShape<T> => new(T.ToLua, T.TryFromLua);

    public static Codec<T> Reflection<T>() => new(ReflectionMarshal.ToLua, ReflectionMarshal.TryFromLua);
}

public static class Lua
{
    public static LuaTable Table(params (string Key, LuaValue Value)[] entries)
    {
        var t = new LuaTable();
        foreach (var (k, v) in entries) t[k] = v;
        return t;
    }

    public static LuaTable Array(params LuaValue[] items)
    {
        var t = new LuaTable();
        foreach (var x in items) t.Add(x);
        return t;
    }

    public static LuaValue Call(LuaValue fn, params LuaValue[] args)
    {
        Span<LuaValue> r = [default];
        return LuaOps.Call(fn, args, r) > 0 ? r[0] : default;
    }

    public static LuaValue Invoke(LuaValue obj, string method, params LuaValue[] args)
    {
        Span<LuaValue> r = [default];
        return LuaOps.Invoke(obj, method, args, r) > 0 ? r[0] : default;
    }
}
