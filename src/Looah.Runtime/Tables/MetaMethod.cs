using Looah.Frontend.Ir;

namespace Looah;

/// <summary>The events Lua 5.1 looks up in a metatable (§2.8), in the order of its event list.</summary>
internal enum MetaMethod : byte
{
    Index,
    NewIndex,
    Gc,
    Mode,
    Eq,
    Add,
    Sub,
    Mul,
    Div,
    Mod,
    Pow,
    Unm,
    Len,
    Lt,
    Le,
    Concat,
    Call,
}

/// <summary>
/// The cached result of each metamethod lookup on a table used as a metatable (design D4, D-023). A bit says the
/// cached value, which may be nil, is current. Any raw write to the table clears every bit.
/// </summary>
internal sealed class MetaCache
{
    public const int Count = (int)MetaMethod.Call + 1;

    /// <summary>The events' names, <c>__index</c> and so on.</summary>
    public static readonly LuaString[] Names =
    [
        Name("__index"), Name("__newindex"), Name("__gc"), Name("__mode"), Name("__eq"), Name("__add"), Name("__sub"),
        Name("__mul"), Name("__div"), Name("__mod"), Name("__pow"), Name("__unm"), Name("__len"), Name("__lt"),
        Name("__le"), Name("__concat"), Name("__call"),
    ];

    /// <summary>The event an instruction raises for operands it can't handle itself, or null if it raises none.</summary>
    public static MetaMethod? EventOf(OpCode op) => op switch
    {
        OpCode.Add => MetaMethod.Add,
        OpCode.Sub => MetaMethod.Sub,
        OpCode.Mul => MetaMethod.Mul,
        OpCode.Div => MetaMethod.Div,
        OpCode.Mod => MetaMethod.Mod,
        OpCode.Pow => MetaMethod.Pow,
        OpCode.Unm => MetaMethod.Unm,
        OpCode.Len => MetaMethod.Len,
        OpCode.Concat => MetaMethod.Concat,
        OpCode.Eq => MetaMethod.Eq,
        OpCode.Lt => MetaMethod.Lt,
        OpCode.Le => MetaMethod.Le,
        OpCode.GetTable or OpCode.GetGlobal or OpCode.Self => MetaMethod.Index,
        OpCode.SetTable or OpCode.SetGlobal => MetaMethod.NewIndex,
        _ => null,
    };

    /// <summary>The cached values, made by the first lookup: a bit of <see cref="Valid"/> is only set once it exists.</summary>
    public LuaValue[]? Values;

    public uint Valid;

    /// <summary>The table's weak store, kept here because few tables have one and every table has a budget.</summary>
    public WeakStore? Weak;

    /// <summary>
    /// Once the table's keys have collided too often (D-082): for each bucket of the keyed hash, one more than the index
    /// of its first node, or 0. As long as the node array. Here for the same reason.
    /// </summary>
    public int[]? Buckets;

    private static LuaString Name(string name) => LuaString.FromString(name);
}
