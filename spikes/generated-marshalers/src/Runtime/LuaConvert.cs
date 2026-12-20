using System.Runtime.CompilerServices;

namespace Looah.Spikes.Interop;

/// <summary>
/// The default numeric and primitive conversions (design D4). Generated code and
/// hand-written baselines both call these, so the rules are identical.
/// <list type="bullet">
/// <item>number → integer type: must be integral and in range; no silent truncation.</item>
/// <item>long/ulong → number: fails above 2^53 in magnitude (not exactly representable).</item>
/// <item>float: precision loss allowed.</item>
/// <item>decimal, Guid, DateTime: no default; they need a marshaler.</item>
/// </list>
/// </summary>
public static class LuaConvert
{
    public const long MaxSafeInteger = 1L << 53;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryToDouble(in LuaValue v, out double d, ref MarshalError e)
    {
        if (v.TryGetNumber(out d)) return true;
        return e.Mismatch("number", v);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryToSingle(in LuaValue v, out float f, ref MarshalError e)
    {
        if (v.TryGetNumber(out var d))
        {
            f = (float)d;
            return true;
        }

        f = 0;
        return e.Mismatch("number", v);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryToInt32(in LuaValue v, out int i, ref MarshalError e)
    {
        if (v.TryGetNumber(out var d))
        {
            i = (int)d;
            if (i == d) return true;
            return e.Fail(double.IsInteger(d) ? $"number {d} is out of range for int" : $"number {d} has no integer representation");
        }

        i = 0;
        return e.Mismatch("number", v);
    }

    public static bool TryToInt64(in LuaValue v, out long l, ref MarshalError e)
    {
        if (v.TryGetNumber(out var d))
        {
            if (double.IsInteger(d) && d >= -MaxSafeInteger && d <= MaxSafeInteger)
            {
                l = (long)d;
                return true;
            }

            l = 0;
            return e.Fail(double.IsInteger(d) ? $"number {d} is beyond 2^53 and may have lost precision" : $"number {d} has no integer representation");
        }

        l = 0;
        return e.Mismatch("number", v);
    }

    public static bool TryToInt16(in LuaValue v, out short s, ref MarshalError e)
    {
        if (TryToInt32(v, out var i, ref e))
        {
            if (i is >= short.MinValue and <= short.MaxValue)
            {
                s = (short)i;
                return true;
            }

            e.Fail($"number {i} is out of range for short");
        }

        s = 0;
        return false;
    }

    public static bool TryToByte(in LuaValue v, out byte b, ref MarshalError e)
    {
        if (TryToInt32(v, out var i, ref e))
        {
            if (i is >= 0 and <= 255)
            {
                b = (byte)i;
                return true;
            }

            e.Fail($"number {i} is out of range for byte");
        }

        b = 0;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryToBoolean(in LuaValue v, out bool b, ref MarshalError e)
    {
        if (v.TryGetBool(out b)) return true;
        return e.Mismatch("boolean", v);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryToString(in LuaValue v, out string s, ref MarshalError e)
    {
        if (v.TryGetString(out s)) return true;
        return e.Mismatch("string", v);
    }

    public static bool TryToTable(in LuaValue v, out LuaTable t, ref MarshalError e)
    {
        if (v.TryGetTable(out t)) return true;
        return e.Mismatch("table", v);
    }

    /// <summary>Raw values pass through unchanged.</summary>
    public static bool TryToValue(in LuaValue v, out LuaValue r, ref MarshalError e)
    {
        r = v;
        return true;
    }

    public static LuaValue FromInt64(long l)
    {
        if (l < -MaxSafeInteger || l > MaxSafeInteger)
            throw new LuaMarshalException($"{l} is beyond 2^53 and can't be represented exactly as a Lua number");
        return LuaValue.FromNumber(l);
    }

    public static LuaValue FromUInt64(ulong l)
    {
        if (l > MaxSafeInteger)
            throw new LuaMarshalException($"{l} is beyond 2^53 and can't be represented exactly as a Lua number");
        return LuaValue.FromNumber(l);
    }

    /// <summary>Used by live views: unwrap a conversion or throw with the message.</summary>
    public static T OrThrow<T>(bool ok, T value, in MarshalError e, string member) =>
        ok ? value : throw new LuaMarshalException($"{member}: {e}");
}
