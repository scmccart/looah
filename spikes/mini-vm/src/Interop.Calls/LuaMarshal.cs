using System.Runtime.CompilerServices;

namespace MiniVm.Interop;

/// <summary>Raised when a Lua value can't become the .NET type a typed call asked for.</summary>
public sealed class LuaConversionException(string message) : InvalidCastException(message);

/// <summary>
/// A user-supplied marshaler, written by hand or generated (the generated-marshalers spike). Static abstract
/// members, so a call through <see cref="LuaMarshal{T}"/> binds to it at compile time with no boxing.
/// </summary>
public interface ILuaMarshaler<T>
{
    static abstract Value ToLua(LuaEngine engine, T value);

    static abstract T FromLua(in Value value);
}

/// <summary>Registration point for marshalers of types the call API doesn't know; generated code fills it from a module initialiser.</summary>
public abstract class LuaConverter<T>
{
    public abstract Value ToLua(LuaEngine engine, T value);

    public abstract T FromLua(in Value value);
}

/// <summary>A <see cref="LuaConverter{T}"/> over a static-abstract marshaler.</summary>
public sealed class StaticConverter<T, TMarshaler> : LuaConverter<T>
    where TMarshaler : ILuaMarshaler<T>
{
    public override Value ToLua(LuaEngine engine, T value) => TMarshaler.ToLua(engine, value);

    public override T FromLua(in Value value) => TMarshaler.FromLua(value);
}

/// <summary>
/// Converts between <typeparamref name="T"/> and <see cref="Value"/>. The <c>typeof</c> tests fold away per
/// instantiation (value types under JIT and NativeAOT; shared reference-type code keeps a cheap type test), so the
/// primitive paths compile to the conversion alone. Anything else goes through <see cref="Converter"/>.
/// </summary>
public static class LuaMarshal<T>
{
    public static LuaConverter<T>? Converter;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Value ToLua(LuaEngine e, T v)
    {
        if (typeof(T) == typeof(double)) return Value.FromNumber(Unsafe.As<T, double>(ref v));
        if (typeof(T) == typeof(int)) return Value.FromNumber(Unsafe.As<T, int>(ref v));
        if (typeof(T) == typeof(long)) return Value.FromNumber(Unsafe.As<T, long>(ref v));
        if (typeof(T) == typeof(float)) return Value.FromNumber(Unsafe.As<T, float>(ref v));
        if (typeof(T) == typeof(bool)) return Value.FromBool(Unsafe.As<T, bool>(ref v));
        if (typeof(T) == typeof(Value)) return Unsafe.As<T, Value>(ref v);
        if (typeof(T) == typeof(string)) return Value.FromObject(Unsafe.As<T, string?>(ref v));
        return Slow(e, v);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T FromLua(in Value v)
    {
        if (typeof(T) == typeof(double))
        {
            var d = v.IsNumber ? v.Number : Fail<double>(v, "number");
            return Unsafe.As<double, T>(ref d);
        }

        if (typeof(T) == typeof(int))
        {
            var i = v.IsNumber ? ToInt(v.Number) : Fail<int>(v, "number");
            return Unsafe.As<int, T>(ref i);
        }

        if (typeof(T) == typeof(long))
        {
            var l = v.IsNumber ? (long)v.Number : Fail<long>(v, "number");
            return Unsafe.As<long, T>(ref l);
        }

        if (typeof(T) == typeof(float))
        {
            var f = v.IsNumber ? (float)v.Number : Fail<float>(v, "number");
            return Unsafe.As<float, T>(ref f);
        }

        if (typeof(T) == typeof(bool))
        {
            var b = v.IsTruthy;
            return Unsafe.As<bool, T>(ref b);
        }

        if (typeof(T) == typeof(Value))
        {
            var copy = v;
            return Unsafe.As<Value, T>(ref copy);
        }

        if (typeof(T) == typeof(string))
        {
            var s = v.Ref as string ?? (v.IsNil ? null : Fail<string>(v, "string"));
            return Unsafe.As<string?, T>(ref s);
        }

        return SlowFrom(v);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Value Slow(LuaEngine e, T v)
    {
        if (Converter is { } c) return c.ToLua(e, v);
        if (v is null) return default;
        if (v is LuaTable or LuaFunction) return Value.FromObject(v);
        throw new LuaConversionException($"no Lua marshaler for {typeof(T).Name}");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static T SlowFrom(in Value v)
    {
        if (Converter is { } c) return c.FromLua(v);
        if (v.Ref is T t) return t;
        if (v.IsNil && default(T) is null) return default!;
        throw new LuaConversionException($"no Lua marshaler for {typeof(T).Name} (value is a {v.TypeName})");
    }

    private static int ToInt(double d)
    {
        var i = (int)d;
        return i == d ? i : throw new LuaConversionException($"number {d} has no integer representation");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static TOut Fail<TOut>(in Value v, string expected) =>
        throw new LuaConversionException($"{expected} expected, got {v.TypeName}");
}
