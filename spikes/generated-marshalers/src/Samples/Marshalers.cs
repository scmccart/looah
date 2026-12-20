using System.Globalization;
using System.Numerics;
using Looah.Spikes.Interop;
using Looah.Spikes.Samples;

[assembly: LuaMarshaler(typeof(Vector3Marshaler))]

namespace Looah.Spikes.Samples;

[LuaEnumAsName]
public enum Rarity
{
    Common,
    Rare,
    Epic,
}

/// <summary>Precise conversions (design D4): every member here needs more than the default rules.</summary>
[LuaTable]
public partial class Transaction
{
    [LuaMarshal(typeof(DecimalMarshaler))]
    public decimal Amount { get; set; }

    [LuaMarshal(typeof(GuidMarshaler))]
    public Guid Id { get; set; }

    [LuaMarshal(typeof(DateTimeMarshaler))]
    public DateTime At { get; set; }

    /// <summary>Beyond 2^53: kept exact by marshalling as a string.</summary>
    [LuaMarshal(typeof(Int64AsStringMarshaler))]
    public long AccountId { get; set; }

    /// <summary>Default rules: must be within ±2^53.</summary>
    public long Sequence { get; set; }

    /// <summary>Default rules: must be integral.</summary>
    public int Quantity { get; set; }

    public Rarity Rarity { get; set; }

    /// <summary>Uses the assembly-wide <see cref="Vector3Marshaler"/>.</summary>
    public Vector3 Position { get; set; }
}

/// <summary>decimal ↔ string, so no precision is lost to doubles.</summary>
public struct DecimalMarshaler : ILuaMarshaler<decimal>
{
    public static LuaValue ToLua(decimal value) => LuaValue.FromString(value.ToString(CultureInfo.InvariantCulture));

    public static bool TryFromLua(in LuaValue value, out decimal result, ref MarshalError error)
    {
        if (value.TryGetString(out var s) && decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out result))
            return true;
        if (value.TryGetNumber(out var d) && double.IsFinite(d))
        {
            result = (decimal)d;
            return true;
        }

        result = 0;
        return error.Mismatch("decimal string", value);
    }
}

public struct GuidMarshaler : ILuaMarshaler<Guid>
{
    public static LuaValue ToLua(Guid value) => LuaValue.FromString(value.ToString("D"));

    public static bool TryFromLua(in LuaValue value, out Guid result, ref MarshalError error)
    {
        if (value.TryGetString(out var s) && Guid.TryParseExact(s, "D", out result)) return true;
        result = default;
        return error.Mismatch("GUID string", value);
    }
}

/// <summary>DateTime ↔ ISO 8601 UTC string.</summary>
public struct DateTimeMarshaler : ILuaMarshaler<DateTime>
{
    public static LuaValue ToLua(DateTime value) =>
        LuaValue.FromString(value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));

    public static bool TryFromLua(in LuaValue value, out DateTime result, ref MarshalError error)
    {
        if (value.TryGetString(out var s) &&
            DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out result))
            return true;
        result = default;
        return error.Mismatch("ISO 8601 date string", value);
    }
}

public struct Int64AsStringMarshaler : ILuaMarshaler<long>
{
    public static LuaValue ToLua(long value) => LuaValue.FromString(value.ToString(CultureInfo.InvariantCulture));

    public static bool TryFromLua(in LuaValue value, out long result, ref MarshalError error)
    {
        if (value.TryGetString(out var s) && long.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out result))
            return true;
        if (value.TryGetNumber(out _)) return LuaConvert.TryToInt64(value, out result, ref error);
        result = 0;
        return error.Mismatch("integer string", value);
    }
}

/// <summary>Vector3 ↔ <c>{x = …, y = …, z = …}</c>.</summary>
public struct Vector3Marshaler : ILuaMarshaler<Vector3>
{
    private static readonly LuaValue X = "x";
    private static readonly LuaValue Y = "y";
    private static readonly LuaValue Z = "z";

    public static LuaValue ToLua(Vector3 value)
    {
        var t = new LuaTable(0, 3);
        t.Set(X, value.X);
        t.Set(Y, value.Y);
        t.Set(Z, value.Z);
        return t;
    }

    public static bool TryFromLua(in LuaValue value, out Vector3 result, ref MarshalError error)
    {
        result = default;
        if (!value.TryGetTable(out var t)) return error.Mismatch("{x, y, z} table", value);
        if (!LuaConvert.TryToSingle(t.Get(X), out var x, ref error)) return error.AtKey("x");
        if (!LuaConvert.TryToSingle(t.Get(Y), out var y, ref error)) return error.AtKey("y");
        if (!LuaConvert.TryToSingle(t.Get(Z), out var z, ref error)) return error.AtKey("z");
        result = new Vector3(x, y, z);
        return true;
    }
}

// Instance-based equivalents, for the static-abstract vs instance benchmark (task 5.2).

public sealed class DecimalInstanceMarshaler : IInstanceMarshaler<decimal>
{
    public LuaValue ToLua(decimal value) => DecimalMarshaler.ToLua(value);

    public bool TryFromLua(in LuaValue value, out decimal result, ref MarshalError error) =>
        DecimalMarshaler.TryFromLua(value, out result, ref error);
}

public sealed class Vector3InstanceMarshaler : IInstanceMarshaler<Vector3>
{
    public LuaValue ToLua(Vector3 value) => Vector3Marshaler.ToLua(value);

    public bool TryFromLua(in LuaValue value, out Vector3 result, ref MarshalError error) =>
        Vector3Marshaler.TryFromLua(value, out result, ref error);
}
