using System.Numerics;
using Looah.Spikes.Interop;

namespace Looah.Spikes.Samples.HandWritten;

/// <summary>Hand-written <see cref="Transaction"/> marshaler (task 3.2), calling the static-abstract marshalers directly.</summary>
public static class HandTransaction
{
    private static readonly LuaValue KAmount = "Amount";
    private static readonly LuaValue KId = "Id";
    private static readonly LuaValue KAt = "At";
    private static readonly LuaValue KAccountId = "AccountId";
    private static readonly LuaValue KSequence = "Sequence";
    private static readonly LuaValue KQuantity = "Quantity";
    private static readonly LuaValue KRarity = "Rarity";
    private static readonly LuaValue KPosition = "Position";

    public static string RarityName(Rarity r) => r switch
    {
        Rarity.Common => "Common",
        Rarity.Rare => "Rare",
        Rarity.Epic => "Epic",
        _ => throw new LuaMarshalException($"{r} is not a Rarity"),
    };

    public static bool TryRarity(in LuaValue v, out Rarity r, ref MarshalError e)
    {
        r = default;
        if (!v.TryGetString(out var s)) return e.Mismatch("Rarity name", v);
        switch (s)
        {
            case "Common": r = Rarity.Common; return true;
            case "Rare": r = Rarity.Rare; return true;
            case "Epic": r = Rarity.Epic; return true;
            default: return e.Fail($"'{s}' is not a Rarity");
        }
    }

    public static LuaValue ToLua(Transaction v)
    {
        if (v is null) return default;
        var t = new LuaTable(0, 8);
        t.Set(KAmount, DecimalMarshaler.ToLua(v.Amount));
        t.Set(KId, GuidMarshaler.ToLua(v.Id));
        t.Set(KAt, DateTimeMarshaler.ToLua(v.At));
        t.Set(KAccountId, Int64AsStringMarshaler.ToLua(v.AccountId));
        t.Set(KSequence, LuaConvert.FromInt64(v.Sequence));
        t.Set(KQuantity, v.Quantity);
        t.Set(KRarity, RarityName(v.Rarity));
        t.Set(KPosition, Vector3Marshaler.ToLua(v.Position));
        return t;
    }

    public static bool TryFromLua(in LuaValue value, out Transaction result, ref MarshalError e)
    {
        result = null!;
        if (!value.TryGetTable(out var t)) return e.Mismatch("table", value);
        var r = new Transaction();
        var v = t.Get(KAmount);
        if (!v.IsNil)
        {
            if (!DecimalMarshaler.TryFromLua(v, out var amount, ref e)) return e.AtKey("Amount");
            r.Amount = amount;
        }

        v = t.Get(KId);
        if (!v.IsNil)
        {
            if (!GuidMarshaler.TryFromLua(v, out var id, ref e)) return e.AtKey("Id");
            r.Id = id;
        }

        v = t.Get(KAt);
        if (!v.IsNil)
        {
            if (!DateTimeMarshaler.TryFromLua(v, out var at, ref e)) return e.AtKey("At");
            r.At = at;
        }

        v = t.Get(KAccountId);
        if (!v.IsNil)
        {
            if (!Int64AsStringMarshaler.TryFromLua(v, out var acct, ref e)) return e.AtKey("AccountId");
            r.AccountId = acct;
        }

        v = t.Get(KSequence);
        if (!v.IsNil)
        {
            if (!LuaConvert.TryToInt64(v, out var seq, ref e)) return e.AtKey("Sequence");
            r.Sequence = seq;
        }

        v = t.Get(KQuantity);
        if (!v.IsNil)
        {
            if (!LuaConvert.TryToInt32(v, out var q, ref e)) return e.AtKey("Quantity");
            r.Quantity = q;
        }

        v = t.Get(KRarity);
        if (!v.IsNil)
        {
            if (!TryRarity(v, out var rarity, ref e)) return e.AtKey("Rarity");
            r.Rarity = rarity;
        }

        v = t.Get(KPosition);
        if (!v.IsNil)
        {
            if (!Vector3Marshaler.TryFromLua(v, out var pos, ref e)) return e.AtKey("Position");
            r.Position = pos;
        }

        result = r;
        return true;
    }
}

/// <summary>The same marshaler through instance interfaces held in static fields (benchmark comparison).</summary>
public static class HandTransactionInstance
{
    private static readonly IInstanceMarshaler<decimal> Decimal = new DecimalInstanceMarshaler();
    private static readonly IInstanceMarshaler<Vector3> Vector = new Vector3InstanceMarshaler();
    private static readonly LuaValue KAmount = "Amount";
    private static readonly LuaValue KPosition = "Position";

    /// <summary>Only the members whose marshalers differ between the two styles, so the comparison isolates dispatch.</summary>
    public static LuaValue ToLua(Transaction v)
    {
        var t = new LuaTable(0, 2);
        t.Set(KAmount, Decimal.ToLua(v.Amount));
        t.Set(KPosition, Vector.ToLua(v.Position));
        return t;
    }

    public static bool TryFromLua(in LuaValue value, out Transaction result, ref MarshalError e)
    {
        result = null!;
        if (!value.TryGetTable(out var t)) return e.Mismatch("table", value);
        var r = new Transaction();
        if (!Decimal.TryFromLua(t.Get(KAmount), out var amount, ref e)) return e.AtKey("Amount");
        if (!Vector.TryFromLua(t.Get(KPosition), out var pos, ref e)) return e.AtKey("Position");
        r.Amount = amount;
        r.Position = pos;
        result = r;
        return true;
    }
}

/// <summary>The static-abstract counterpart of <see cref="HandTransactionInstance"/>, same two members.</summary>
public static class HandTransactionStatic
{
    private static readonly LuaValue KAmount = "Amount";
    private static readonly LuaValue KPosition = "Position";

    public static LuaValue ToLua(Transaction v)
    {
        var t = new LuaTable(0, 2);
        t.Set(KAmount, DecimalMarshaler.ToLua(v.Amount));
        t.Set(KPosition, Vector3Marshaler.ToLua(v.Position));
        return t;
    }

    public static bool TryFromLua(in LuaValue value, out Transaction result, ref MarshalError e)
    {
        result = null!;
        if (!value.TryGetTable(out var t)) return e.Mismatch("table", value);
        var r = new Transaction();
        if (!DecimalMarshaler.TryFromLua(t.Get(KAmount), out var amount, ref e)) return e.AtKey("Amount");
        if (!Vector3Marshaler.TryFromLua(t.Get(KPosition), out var pos, ref e)) return e.AtKey("Position");
        r.Amount = amount;
        r.Position = pos;
        result = r;
        return true;
    }
}
