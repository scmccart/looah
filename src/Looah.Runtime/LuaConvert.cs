using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;

namespace Looah;

/// <summary>
/// What an engine keeps to convert a type registered with it: a marshaler (<see cref="LuaEngine.RegisterMarshaler"/>) or a
/// binding (<see cref="LuaEngine.RegisterBinding"/>), behind a virtual call.
/// </summary>
/// <typeparam name="T">The host's type.</typeparam>
internal abstract class LuaConverter<T>
{
    /// <summary>The Lua value for <paramref name="value"/>. Not called for a null reference, which is always nil.</summary>
    public abstract LuaValue ToLua(LuaEngine engine, T value);

    /// <summary>Converts a Lua value, or returns false if it has no <typeparamref name="T"/> form.</summary>
    public abstract bool TryFromLua(LuaEngine engine, LuaValue value, [MaybeNullWhen(false)] out T result);

    /// <summary>
    /// What a value must be, for messages: "result #1 of 'f' is a table where <i>this</i> was expected".
    /// </summary>
    public abstract string Expected(LuaEngine engine);

    /// <summary>Why a value that didn't convert didn't, or null.</summary>
    internal virtual ReadingFailure? Explain(LuaEngine engine, LuaValue value) => null;

    /// <summary>Converts a value that is part of a larger conversion.</summary>
    internal virtual bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out T result) =>
        TryFromLua(reading.Engine, value, out result);
}

/// <summary>
/// Converts <typeparamref name="T"/> to and from <see cref="LuaValue"/>, for typed calls (<see cref="LuaEngine.Invoke{TResult}(LuaValue)"/>)
/// and hosts' own code.
/// </summary>
/// <remarks>
/// <para>
/// Built in: <see cref="bool"/>; every numeric type (<see cref="sbyte"/> to <see cref="ulong"/>, <see cref="nint"/>,
/// <see cref="nuint"/>, <see cref="float"/>, <see cref="double"/>, <see cref="decimal"/>); <see cref="char"/> and
/// <see cref="string"/> as UTF-8 strings; enums, as numbers of their underlying type; <see cref="Nullable{T}"/> of
/// each of these value types, with null as nil; and looah's own <see cref="LuaValue"/>, <see cref="LuaString"/>,
/// <see cref="LuaTable"/>, <see cref="LuaFunction"/>, <see cref="LuaThread"/>, <see cref="LuaUserdata"/> and
/// <see cref="LuaObject"/>. So is a class marked <see cref="LuaObjectAttribute"/>, whose objects know their binding. Other types
/// convert as the engine was told to with <see cref="LuaEngine.RegisterMarshaler"/> or
/// <see cref="LuaEngine.RegisterBinding"/>.
/// </para>
/// <para>
/// From Lua, a value must already be of the type's kind: a number for a number, a string for a string. Nothing is
/// coerced. A number converts to an integer type only if it is whole and in range: nothing is rounded or wrapped. nil
/// converts only to <see cref="LuaValue"/> and nullable value types; a reference type, whose nullability .NET can't
/// see at run time, needs a value (use <see cref="LuaValue"/> for an optional one). To Lua, a null reference is nil,
/// and a 64-bit integer or <see cref="decimal"/> beyond a double's precision becomes the nearest double, as Lua's
/// <c>lua_pushinteger</c> does.
/// </para>
/// <para>No reflection or dynamic code is used.</para>
/// </remarks>
// D-027. The built-in checks are typeof(T) == tests that the JIT and the NativeAOT compiler fold for value types, so a
// double conversion compiles to the conversion alone.
public static class LuaConvert<T>
{
    // Enums and nullable enums, by underlying type: computed once, then read as a constant by optimised code.
    private static readonly NumberKind EnumKind = LuaConversion.EnumKindOf(typeof(T), Unsafe.SizeOf<T>(), out EnumIsNullable);
    private static readonly bool EnumIsNullable;
    private static readonly bool BuiltIn = IsBuiltInType() || EnumKind != NumberKind.None;

    /// <summary>Whether the type converts without a registered converter.</summary>
    internal static bool IsBuiltIn => BuiltIn;
    private static readonly bool IsNullable = System.Nullable.GetUnderlyingType(typeof(T)) is not null;
    private static string? s_expected;

    /// <summary>Whether <typeparamref name="T"/> converts in <paramref name="engine"/>: a built-in type, or one registered with it.</summary>
    public static bool IsSupported(LuaEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        return BuiltIn || engine.Converter<T>() is not null;
    }

    /// <summary>Throws unless <typeparamref name="T"/> converts in <paramref name="engine"/>. Folds to nothing for a built-in type.</summary>
    /// <exception cref="InvalidOperationException">The type has no conversion.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Require(LuaEngine engine)
    {
        if (!BuiltIn && engine.Converter<T>() is null)
        {
            LuaConversion.NoConversion(typeof(T));
        }
    }

    /// <summary>The Lua value for <paramref name="value"/>.</summary>
    /// <exception cref="InvalidOperationException">The type has no conversion.</exception>
    /// <exception cref="LuaException">A string is longer than the engine allows.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static LuaValue ToLua(LuaEngine engine, T value)
    {
        if (typeof(T).IsValueType)
        {
            // Sound: each Unsafe.As below reads T as the type it was just compared equal to.
            if (typeof(T) == typeof(double)) return new LuaValue(Unsafe.As<T, double>(ref value));
            if (typeof(T) == typeof(int)) return new LuaValue(Unsafe.As<T, int>(ref value));
            if (typeof(T) == typeof(bool)) return new LuaValue(Unsafe.As<T, bool>(ref value));
            if (typeof(T) == typeof(LuaValue)) return Unsafe.As<T, LuaValue>(ref value);
            if (typeof(T) == typeof(float)) return new LuaValue(Unsafe.As<T, float>(ref value));
            if (typeof(T) == typeof(long)) return new LuaValue(Unsafe.As<T, long>(ref value));
            if (typeof(T) == typeof(uint)) return new LuaValue(Unsafe.As<T, uint>(ref value));
            if (typeof(T) == typeof(ulong)) return new LuaValue(Unsafe.As<T, ulong>(ref value));
            if (typeof(T) == typeof(short)) return new LuaValue(Unsafe.As<T, short>(ref value));
            if (typeof(T) == typeof(ushort)) return new LuaValue(Unsafe.As<T, ushort>(ref value));
            if (typeof(T) == typeof(sbyte)) return new LuaValue(Unsafe.As<T, sbyte>(ref value));
            if (typeof(T) == typeof(byte)) return new LuaValue(Unsafe.As<T, byte>(ref value));
            if (typeof(T) == typeof(nint)) return new LuaValue(Unsafe.As<T, nint>(ref value));
            if (typeof(T) == typeof(nuint)) return new LuaValue(Unsafe.As<T, nuint>(ref value));
            if (typeof(T) == typeof(decimal)) return new LuaValue((double)Unsafe.As<T, decimal>(ref value));
            if (typeof(T) == typeof(char)) return LuaConversion.CharToLua(engine, Unsafe.As<T, char>(ref value));
            if (typeof(T) == typeof(double?)) return OrNil(Unsafe.As<T, double?>(ref value));
            if (typeof(T) == typeof(int?)) return OrNil(Unsafe.As<T, int?>(ref value));
            if (typeof(T) == typeof(bool?)) return Unsafe.As<T, bool?>(ref value) is { } b ? new LuaValue(b) : default;
            if (typeof(T) == typeof(float?)) return OrNil(Unsafe.As<T, float?>(ref value));
            if (typeof(T) == typeof(long?)) return OrNil(Unsafe.As<T, long?>(ref value));
            if (typeof(T) == typeof(uint?)) return OrNil(Unsafe.As<T, uint?>(ref value));
            if (typeof(T) == typeof(ulong?)) return OrNil(Unsafe.As<T, ulong?>(ref value));
            if (typeof(T) == typeof(short?)) return OrNil(Unsafe.As<T, short?>(ref value));
            if (typeof(T) == typeof(ushort?)) return OrNil(Unsafe.As<T, ushort?>(ref value));
            if (typeof(T) == typeof(sbyte?)) return OrNil(Unsafe.As<T, sbyte?>(ref value));
            if (typeof(T) == typeof(byte?)) return OrNil(Unsafe.As<T, byte?>(ref value));
            if (typeof(T) == typeof(nint?)) return OrNil(Unsafe.As<T, nint?>(ref value));
            if (typeof(T) == typeof(nuint?)) return OrNil(Unsafe.As<T, nuint?>(ref value));
            if (typeof(T) == typeof(decimal?)) return Unsafe.As<T, decimal?>(ref value) is { } m ? new LuaValue((double)m) : default;
            if (typeof(T) == typeof(char?)) return Unsafe.As<T, char?>(ref value) is { } c ? LuaConversion.CharToLua(engine, c) : default;
            if (EnumKind != NumberKind.None) return EnumToLua(ref value);
            if (IsNullable && value is null) return default; // a registered nullable type's null
        }
        else
        {
            if (value is null) return default;
            if (typeof(T) == typeof(string)) return new LuaValue(engine.CreateString(Unsafe.As<string>(value)));
            if (typeof(T) == typeof(LuaString) || typeof(T) == typeof(LuaTable) || typeof(T) == typeof(LuaFunction)
                || typeof(T) == typeof(LuaThread) || typeof(T) == typeof(LuaUserdata) || typeof(T) == typeof(LuaObject))
            {
                return new LuaValue(Unsafe.As<LuaObject>(value));
            }
        }

        return Registered(engine).ToLua(engine, value);
    }

    /// <summary>Converts a Lua value, or returns false if it has no <typeparamref name="T"/> form.</summary>
    /// <exception cref="InvalidOperationException">The type has no conversion.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryFromLua(LuaEngine engine, LuaValue value, [MaybeNullWhen(false)] out T result)
    {
        if (typeof(T).IsValueType)
        {
            double d;
            if (typeof(T) == typeof(double)) return value.IsNumber ? Set(value.NumberUnchecked, out result) : Fail(out result);
            if (typeof(T) == typeof(int)) return LuaConversion.Whole(value, -2147483648.0, 2147483648.0, out d) ? Set((int)d, out result) : Fail(out result);
            if (typeof(T) == typeof(bool)) return value.IsBoolean ? Set(value.IsTruthy, out result) : Fail(out result);
            if (typeof(T) == typeof(LuaValue)) return Set(value, out result);
            if (typeof(T) == typeof(float)) return LuaConversion.Single(value, out var f) ? Set(f, out result) : Fail(out result);
            if (typeof(T) == typeof(long)) return LuaConversion.Whole(value, -9223372036854775808.0, 9223372036854775808.0, out d) ? Set((long)d, out result) : Fail(out result);
            if (typeof(T) == typeof(uint)) return LuaConversion.Whole(value, 0, 4294967296.0, out d) ? Set((uint)d, out result) : Fail(out result);
            if (typeof(T) == typeof(ulong)) return LuaConversion.Whole(value, 0, 18446744073709551616.0, out d) ? Set((ulong)d, out result) : Fail(out result);
            if (typeof(T) == typeof(short)) return LuaConversion.Whole(value, short.MinValue, 32768.0, out d) ? Set((short)d, out result) : Fail(out result);
            if (typeof(T) == typeof(ushort)) return LuaConversion.Whole(value, 0, 65536.0, out d) ? Set((ushort)d, out result) : Fail(out result);
            if (typeof(T) == typeof(sbyte)) return LuaConversion.Whole(value, sbyte.MinValue, 128.0, out d) ? Set((sbyte)d, out result) : Fail(out result);
            if (typeof(T) == typeof(byte)) return LuaConversion.Whole(value, 0, 256.0, out d) ? Set((byte)d, out result) : Fail(out result);
            if (typeof(T) == typeof(nint)) return LuaConversion.Whole(value, nint.MinValue, -(double)nint.MinValue, out d) ? Set((nint)d, out result) : Fail(out result);
            if (typeof(T) == typeof(nuint)) return LuaConversion.Whole(value, 0, (double)nuint.MaxValue + 1, out d) ? Set((nuint)d, out result) : Fail(out result);
            if (typeof(T) == typeof(decimal)) return LuaConversion.Decimal(value, out var m) ? Set(m, out result) : Fail(out result);
            if (typeof(T) == typeof(char)) return LuaConversion.Char(value, out var c) ? Set(c, out result) : Fail(out result);
            if (IsNullable) return FromNullable(engine, value, out result);
            if (EnumKind != NumberKind.None) return EnumFromLua(value, out result);
        }
        else
        {
            if (typeof(T) == typeof(string))
            {
                return value.TryGetString(out var s) ? SetReference(s.ToString(), out result) : Fail(out result);
            }

            if (typeof(T) == typeof(LuaString)) return value.TryGetString(out var s2) ? SetReference(s2, out result) : Fail(out result);
            if (typeof(T) == typeof(LuaTable)) return value.TryGetTable(out var t) ? SetReference(t, out result) : Fail(out result);
            if (typeof(T) == typeof(LuaFunction)) return value.TryGetFunction(out var fn) ? SetReference(fn, out result) : Fail(out result);
            if (typeof(T) == typeof(LuaThread)) return value.TryGetThread(out var th) ? SetReference(th, out result) : Fail(out result);
            if (typeof(T) == typeof(LuaUserdata)) return value.TryGetUserdata(out var u) ? SetReference(u, out result) : Fail(out result);
            if (typeof(T) == typeof(LuaObject)) return value.AsObject() is { } o ? SetReference(o, out result) : Fail(out result);
        }

        return Registered(engine).TryFromLua(engine, value, out result);
    }

    /// <summary>As <see cref="Expected"/>, for a built-in type, which needs no engine.</summary>
    internal static string ExpectedText =>
        BuiltIn ? s_expected ??= LuaConversion.ExpectedFor(typeof(T), EnumKind, EnumIsNullable) : "a " + typeof(T).Name;

    /// <summary>Why a value that didn't convert didn't, if its converter can say more than <see cref="Expected"/>.</summary>
    internal static ReadingFailure? Explain(LuaEngine engine, LuaValue value) =>
        BuiltIn ? null : engine.Converter<T>()?.Explain(engine, value);

    /// <summary>
    /// As <see cref="TryFromLua(LuaEngine, LuaValue, out T)"/>, as part of a larger conversion, whose limits go on for a
    /// type registered with a marshaler.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out T result) =>
        typeof(T).IsPrimitive || BuiltIn // the first folds away everywhere
            ? TryFromLua(reading.Engine, value, out result)
            : Registered(reading.Engine).TryFromLua(ref reading, value, out result);

    /// <summary>What a value must be to convert, for messages: "a number", "a whole number that fits int", "a string or nil".</summary>
    internal static string Expected(LuaEngine engine) => BuiltIn ? ExpectedText : Registered(engine).Expected(engine);

    /// <summary>Whether <typeparamref name="T"/> is built in (not counting enums).</summary>
    private static bool IsBuiltInType() =>
        typeof(T) == typeof(double) || typeof(T) == typeof(int) || typeof(T) == typeof(bool) || typeof(T) == typeof(LuaValue)
        || typeof(T) == typeof(float) || typeof(T) == typeof(long) || typeof(T) == typeof(uint) || typeof(T) == typeof(ulong)
        || typeof(T) == typeof(short) || typeof(T) == typeof(ushort) || typeof(T) == typeof(sbyte) || typeof(T) == typeof(byte)
        || typeof(T) == typeof(nint) || typeof(T) == typeof(nuint) || typeof(T) == typeof(decimal) || typeof(T) == typeof(char)
        || typeof(T) == typeof(double?) || typeof(T) == typeof(int?) || typeof(T) == typeof(bool?) || typeof(T) == typeof(float?)
        || typeof(T) == typeof(long?) || typeof(T) == typeof(uint?) || typeof(T) == typeof(ulong?) || typeof(T) == typeof(short?)
        || typeof(T) == typeof(ushort?) || typeof(T) == typeof(sbyte?) || typeof(T) == typeof(byte?) || typeof(T) == typeof(nint?)
        || typeof(T) == typeof(nuint?) || typeof(T) == typeof(decimal?) || typeof(T) == typeof(char?)
        || typeof(T) == typeof(string) || typeof(T) == typeof(LuaString) || typeof(T) == typeof(LuaTable)
        || typeof(T) == typeof(LuaFunction) || typeof(T) == typeof(LuaThread) || typeof(T) == typeof(LuaUserdata)
        || typeof(T) == typeof(LuaObject);

    private static LuaConverter<T> Registered(LuaEngine engine)
    {
        var converter = engine.Converter<T>();
        if (converter is null)
        {
            LuaConversion.NoConversion(typeof(T));
        }

        return converter;
    }

    // The nullable forms of the built-in value types (enums' come after, through EnumKind).
    private static bool FromNullable(LuaEngine engine, LuaValue value, [MaybeNullWhen(false)] out T result)
    {
        if (value.IsNil)
        {
            result = default!; // null
            return true;
        }

        if (typeof(T) == typeof(double?)) return LuaConvert<double>.TryFromLua(engine, value, out var a) ? Set<double?>(a, out result) : Fail(out result);
        if (typeof(T) == typeof(int?)) return LuaConvert<int>.TryFromLua(engine, value, out var b) ? Set<int?>(b, out result) : Fail(out result);
        if (typeof(T) == typeof(bool?)) return LuaConvert<bool>.TryFromLua(engine, value, out var c) ? Set<bool?>(c, out result) : Fail(out result);
        if (typeof(T) == typeof(float?)) return LuaConvert<float>.TryFromLua(engine, value, out var d) ? Set<float?>(d, out result) : Fail(out result);
        if (typeof(T) == typeof(long?)) return LuaConvert<long>.TryFromLua(engine, value, out var e) ? Set<long?>(e, out result) : Fail(out result);
        if (typeof(T) == typeof(uint?)) return LuaConvert<uint>.TryFromLua(engine, value, out var f) ? Set<uint?>(f, out result) : Fail(out result);
        if (typeof(T) == typeof(ulong?)) return LuaConvert<ulong>.TryFromLua(engine, value, out var g) ? Set<ulong?>(g, out result) : Fail(out result);
        if (typeof(T) == typeof(short?)) return LuaConvert<short>.TryFromLua(engine, value, out var h) ? Set<short?>(h, out result) : Fail(out result);
        if (typeof(T) == typeof(ushort?)) return LuaConvert<ushort>.TryFromLua(engine, value, out var i) ? Set<ushort?>(i, out result) : Fail(out result);
        if (typeof(T) == typeof(sbyte?)) return LuaConvert<sbyte>.TryFromLua(engine, value, out var j) ? Set<sbyte?>(j, out result) : Fail(out result);
        if (typeof(T) == typeof(byte?)) return LuaConvert<byte>.TryFromLua(engine, value, out var k) ? Set<byte?>(k, out result) : Fail(out result);
        if (typeof(T) == typeof(nint?)) return LuaConvert<nint>.TryFromLua(engine, value, out var l) ? Set<nint?>(l, out result) : Fail(out result);
        if (typeof(T) == typeof(nuint?)) return LuaConvert<nuint>.TryFromLua(engine, value, out var n) ? Set<nuint?>(n, out result) : Fail(out result);
        if (typeof(T) == typeof(decimal?)) return LuaConvert<decimal>.TryFromLua(engine, value, out var o) ? Set<decimal?>(o, out result) : Fail(out result);
        if (typeof(T) == typeof(char?)) return LuaConvert<char>.TryFromLua(engine, value, out var p) ? Set<char?>(p, out result) : Fail(out result);
        if (EnumKind != NumberKind.None) return EnumFromLua(value, out result);
        return Registered(engine).TryFromLua(engine, value, out result);
    }

    // Enums through their underlying type. Sound: EnumKindOf checked that T is an enum (or a nullable one) whose
    // underlying type is the kind's, and that T's size is that type's (or that of its nullable form). An enum has its
    // underlying type's layout, and Nullable<E> the layout of Nullable<U>, since a generic struct's layout depends only
    // on the size and alignment of its type argument.
    private static LuaValue EnumToLua(ref T value)
    {
        if (EnumIsNullable)
        {
            return EnumKind switch
            {
                NumberKind.SByte => OrNil(Unsafe.As<T, sbyte?>(ref value)),
                NumberKind.Byte => OrNil(Unsafe.As<T, byte?>(ref value)),
                NumberKind.Int16 => OrNil(Unsafe.As<T, short?>(ref value)),
                NumberKind.UInt16 => OrNil(Unsafe.As<T, ushort?>(ref value)),
                NumberKind.Int32 => OrNil(Unsafe.As<T, int?>(ref value)),
                NumberKind.UInt32 => OrNil(Unsafe.As<T, uint?>(ref value)),
                NumberKind.Int64 => OrNil(Unsafe.As<T, long?>(ref value)),
                _ => OrNil(Unsafe.As<T, ulong?>(ref value)),
            };
        }

        return EnumKind switch
        {
            NumberKind.SByte => new LuaValue(Unsafe.As<T, sbyte>(ref value)),
            NumberKind.Byte => new LuaValue(Unsafe.As<T, byte>(ref value)),
            NumberKind.Int16 => new LuaValue(Unsafe.As<T, short>(ref value)),
            NumberKind.UInt16 => new LuaValue(Unsafe.As<T, ushort>(ref value)),
            NumberKind.Int32 => new LuaValue(Unsafe.As<T, int>(ref value)),
            NumberKind.UInt32 => new LuaValue(Unsafe.As<T, uint>(ref value)),
            NumberKind.Int64 => new LuaValue(Unsafe.As<T, long>(ref value)),
            _ => new LuaValue(Unsafe.As<T, ulong>(ref value)),
        };
    }

    private static bool EnumFromLua(LuaValue value, [MaybeNullWhen(false)] out T result)
    {
        result = default!;
        if (EnumIsNullable && value.IsNil)
        {
            return true; // null
        }

        var (min, maxExclusive) = LuaConversion.Range(EnumKind);
        if (!LuaConversion.Whole(value, min, maxExclusive, out var d))
        {
            return false;
        }

        // The same layout argument as EnumToLua. Writing through the nullable form sets its flag as well.
        if (EnumIsNullable)
        {
            switch (EnumKind)
            {
                case NumberKind.SByte: Unsafe.As<T, sbyte?>(ref result) = (sbyte)d; break;
                case NumberKind.Byte: Unsafe.As<T, byte?>(ref result) = (byte)d; break;
                case NumberKind.Int16: Unsafe.As<T, short?>(ref result) = (short)d; break;
                case NumberKind.UInt16: Unsafe.As<T, ushort?>(ref result) = (ushort)d; break;
                case NumberKind.Int32: Unsafe.As<T, int?>(ref result) = (int)d; break;
                case NumberKind.UInt32: Unsafe.As<T, uint?>(ref result) = (uint)d; break;
                case NumberKind.Int64: Unsafe.As<T, long?>(ref result) = (long)d; break;
                default: Unsafe.As<T, ulong?>(ref result) = (ulong)d; break;
            }

            return true;
        }

        switch (EnumKind)
        {
            case NumberKind.SByte: Unsafe.As<T, sbyte>(ref result) = (sbyte)d; break;
            case NumberKind.Byte: Unsafe.As<T, byte>(ref result) = (byte)d; break;
            case NumberKind.Int16: Unsafe.As<T, short>(ref result) = (short)d; break;
            case NumberKind.UInt16: Unsafe.As<T, ushort>(ref result) = (ushort)d; break;
            case NumberKind.Int32: Unsafe.As<T, int>(ref result) = (int)d; break;
            case NumberKind.UInt32: Unsafe.As<T, uint>(ref result) = (uint)d; break;
            case NumberKind.Int64: Unsafe.As<T, long>(ref result) = (long)d; break;
            default: Unsafe.As<T, ulong>(ref result) = (ulong)d; break;
        }

        return true;
    }

    private static LuaValue OrNil<TNumber>(TNumber? number)
        where TNumber : struct, System.Numerics.INumberBase<TNumber> =>
        number is { } n ? new LuaValue(double.CreateTruncating(n)) : default;

    // Sound only where TValue is T, as every caller has just compared.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Set<TValue>(TValue value, out T result)
    {
        result = Unsafe.As<TValue, T>(ref value);
        return true;
    }

    // Sound only where TValue is T, or a base of it that the value's runtime type is T: every caller has just compared T.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool SetReference<TValue>(TValue value, out T result)
        where TValue : class
    {
        result = Unsafe.As<TValue, T>(ref value);
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Fail(out T result)
    {
        result = default!;
        return false;
    }
}

/// <summary>The underlying integer type of an enum that <see cref="LuaConvert{T}"/> converts.</summary>
internal enum NumberKind : byte
{
    None,
    SByte,
    Byte,
    Int16,
    UInt16,
    Int32,
    UInt32,
    Int64,
    UInt64,
}

/// <summary>The non-generic parts of <see cref="LuaConvert{T}"/>.</summary>
internal static class LuaConversion
{
    /// <summary>Whether the value is a whole number in [<paramref name="min"/>, <paramref name="maxExclusive"/>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool Whole(LuaValue value, double min, double maxExclusive, out double number)
    {
        if (value.IsNumber)
        {
            number = value.NumberUnchecked;
            // NaN fails both comparisons; infinities fail the range.
            if (number >= min && number < maxExclusive && Math.Truncate(number) == number)
            {
                return true;
            }
        }

        number = 0;
        return false;
    }

    /// <summary>A number as a float: rounded to the nearest, but not past float's range to an infinity.</summary>
    public static bool Single(LuaValue value, out float result)
    {
        if (value.IsNumber)
        {
            var d = value.NumberUnchecked;
            result = (float)d;
            return !float.IsInfinity(result) || double.IsInfinity(d);
        }

        result = 0;
        return false;
    }

    /// <summary>A number as a decimal: exactly if it is a whole number of 64 bits, else only if it reads back the same.</summary>
    public static bool Decimal(LuaValue value, out decimal result)
    {
        if (Whole(value, -9223372036854775808.0, 9223372036854775808.0, out var whole))
        {
            result = (long)whole;
            return true;
        }

        if (value.IsNumber)
        {
            var d = value.NumberUnchecked;
            if (double.IsFinite(d) && Math.Abs(d) < 7.9e28)
            {
                result = (decimal)d;
                return (double)result == d;
            }
        }

        result = 0;
        return false;
    }

    /// <summary>A string of one UTF-16 character, decoded from UTF-8.</summary>
    public static bool Char(LuaValue value, out char result)
    {
        result = '\0';
        if (!value.TryGetString(out var s) || s.Length is 0 or > 4)
        {
            return false;
        }

        Span<char> chars = stackalloc char[4];
        var count = Encoding.UTF8.GetChars(s.AsSpan(), chars);
        if (count != 1)
        {
            return false;
        }

        result = chars[0];
        return true;
    }

    public static LuaValue CharToLua(LuaEngine engine, char c)
    {
        Span<byte> bytes = stackalloc byte[3];
        var count = Encoding.UTF8.GetBytes(new ReadOnlySpan<char>(in c), bytes);
        return new LuaValue(engine.CreateString(bytes[..count]));
    }

    public static (double Min, double MaxExclusive) Range(NumberKind kind) => kind switch
    {
        NumberKind.SByte => (sbyte.MinValue, 128.0),
        NumberKind.Byte => (0, 256.0),
        NumberKind.Int16 => (short.MinValue, 32768.0),
        NumberKind.UInt16 => (0, 65536.0),
        NumberKind.Int32 => (int.MinValue, 2147483648.0),
        NumberKind.UInt32 => (0, 4294967296.0),
        NumberKind.Int64 => (-9223372036854775808.0, 9223372036854775808.0),
        _ => (0, 18446744073709551616.0),
    };

    /// <summary>
    /// The kind of an enum, or of a nullable enum (<paramref name="nullable"/>); None for any other type, or an enum
    /// whose size isn't its underlying type's. Reflection-free: <see cref="Type.IsEnum"/> and
    /// <see cref="Type.GetTypeCode"/> read the type handle.
    /// </summary>
    public static NumberKind EnumKindOf(Type type, int size, out bool nullable)
    {
        var underlying = System.Nullable.GetUnderlyingType(type);
        nullable = underlying is not null;
        var enumType = underlying ?? type;
        if (!enumType.IsEnum)
        {
            nullable = false;
            return NumberKind.None;
        }

        var (kind, width) = Type.GetTypeCode(enumType) switch
        {
            TypeCode.SByte => (NumberKind.SByte, 1),
            TypeCode.Byte => (NumberKind.Byte, 1),
            TypeCode.Int16 => (NumberKind.Int16, 2),
            TypeCode.UInt16 => (NumberKind.UInt16, 2),
            TypeCode.Int32 => (NumberKind.Int32, 4),
            TypeCode.UInt32 => (NumberKind.UInt32, 4),
            TypeCode.Int64 => (NumberKind.Int64, 8),
            TypeCode.UInt64 => (NumberKind.UInt64, 8),
            _ => (NumberKind.None, 0), // enums over char or bool, which C# can't declare
        };

        // A nullable's flag is padded to its value's alignment, which for these is its size.
        var expected = nullable ? width * 2 : width;
        return size == expected ? kind : NumberKind.None;
    }

    public static string ExpectedFor(Type type, NumberKind enumKind, bool enumNullable)
    {
        var underlying = System.Nullable.GetUnderlyingType(type);
        var core = underlying ?? type;
        string text;
        if (enumKind != NumberKind.None)
        {
            text = "a whole number that fits " + core.Name;
        }
        else if (core == typeof(double) || core == typeof(float))
        {
            text = "a number";
        }
        else if (core == typeof(decimal))
        {
            text = "a number that fits decimal";
        }
        else if (core == typeof(bool))
        {
            text = "a boolean";
        }
        else if (core == typeof(char))
        {
            text = "a one-character string";
        }
        else if (core == typeof(string) || core == typeof(LuaString))
        {
            text = "a string";
        }
        else if (core == typeof(LuaTable))
        {
            text = "a table";
        }
        else if (core == typeof(LuaFunction))
        {
            text = "a function";
        }
        else if (core == typeof(LuaThread))
        {
            text = "a thread";
        }
        else if (core == typeof(LuaUserdata))
        {
            text = "a userdata";
        }
        else if (core == typeof(LuaObject))
        {
            text = "a string, table, function, thread or userdata";
        }
        else if (core == typeof(LuaValue))
        {
            text = "any value";
        }
        else
        {
            text = "a whole number that fits " + IntegerName(core);
        }

        return underlying is not null || enumNullable ? text + " or nil" : text;
    }

    private static string IntegerName(Type type) =>
        type == typeof(sbyte) ? "sbyte"
        : type == typeof(byte) ? "byte"
        : type == typeof(short) ? "short"
        : type == typeof(ushort) ? "ushort"
        : type == typeof(int) ? "int"
        : type == typeof(uint) ? "uint"
        : type == typeof(long) ? "long"
        : type == typeof(ulong) ? "ulong"
        : type == typeof(nint) ? "nint"
        : type == typeof(nuint) ? "nuint"
        : type.Name;

    /// <summary>How a value that didn't convert is described: "nil", "a table", "the number 1.5".</summary>
    public static string Describe(LuaValue value) => value.Type switch
    {
        LuaType.Nil => "nil",
        LuaType.Number => "the number " + value,
        LuaType.Boolean => value.IsTruthy ? "true" : "false",
        _ => "a " + value.TypeName,
    };

    /// <summary>A type with no conversion: the host left it out, so this is host misuse, not a Lua error (design D7).</summary>
    [DoesNotReturn]
    public static void NoConversion(Type type)
    {
        var name = type.FullName ?? type.Name;
        throw new InvalidOperationException(
            $"looah has no conversion between {name} and Lua values. Before using the type in a call, register its marshaler with " +
            $"LuaEngine.RegisterMarshaler<{type.Name}, TMarshaler>(), or the binding of a class with RegisterBinding.");
    }
}
