using System.Runtime.CompilerServices;

namespace MiniVm;

/// <summary>
/// Table access for the interpreter, implemented by a struct per layout so each interpreter instantiation is
/// specialised (design D1). Generic code shares one body for reference-type arguments, so the layout must be a
/// struct argument; the struct tests for and calls the sealed layout class, which the JIT devirtualises.
/// </summary>
public interface ITableOps
{
    /// <summary>True when <paramref name="r"/> is this layout's table.</summary>
    static abstract bool Is(object? r);

    /// <summary>Raw get on an object for which <see cref="Is"/> returned true.</summary>
    static abstract Value Get(object t, in Value key);

    /// <summary>Raw set on an object for which <see cref="Is"/> returned true.</summary>
    static abstract void Set(object t, in Value key, in Value value);

    static abstract LuaTable New(LuaEngine e, int narr, int nhash);
}

public struct DictOps : ITableOps
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool Is(object? r) => r is DictTable;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Value Get(object t, in Value key) => Unsafe.As<DictTable>(t).Get(key);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Set(object t, in Value key, in Value value) => Unsafe.As<DictTable>(t).Set(key, value);

    public static LuaTable New(LuaEngine e, int narr, int nhash) => new DictTable(narr, nhash);
}

public struct NodeOps : ITableOps
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool Is(object? r) => r is NodeTable;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Value Get(object t, in Value key) => Unsafe.As<NodeTable>(t).Get(key);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Set(object t, in Value key, in Value value) => Unsafe.As<NodeTable>(t).Set(key, value);

    public static LuaTable New(LuaEngine e, int narr, int nhash) => new NodeTable(narr, nhash);
}

public struct OpenOps : ITableOps
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool Is(object? r) => r is OpenTable;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Value Get(object t, in Value key) => Unsafe.As<OpenTable>(t).Get(key);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Set(object t, in Value key, in Value value) => Unsafe.As<OpenTable>(t).Set(key, value);

    public static LuaTable New(LuaEngine e, int narr, int nhash) => new OpenTable(narr, nhash);
}

/// <summary>Any layout through virtual calls: the unspecialised comparison point, and what the other interpreter variants use.</summary>
public struct AnyOps : ITableOps
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool Is(object? r) => r is LuaTable;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Value Get(object t, in Value key) => Unsafe.As<LuaTable>(t).Get(key);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Set(object t, in Value key, in Value value) => Unsafe.As<LuaTable>(t).Set(key, value);

    public static LuaTable New(LuaEngine e, int narr, int nhash) => e.NewTable(narr, nhash);
}
