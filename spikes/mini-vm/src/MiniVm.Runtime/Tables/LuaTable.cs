using System.Runtime.CompilerServices;

namespace MiniVm;

/// <summary>The table layouts the table spike compares (design D1).</summary>
public enum TableLayout
{
    /// <summary>A: array part plus .NET <see cref="Dictionary{TKey,TValue}"/> (the baseline).</summary>
    Dictionary,
    /// <summary>B: array part plus a Lua-style node array (chained scatter, free-slot pointer, rehash on growth).</summary>
    Node,
    /// <summary>C: array part plus open addressing (linear probing) with stored hashes.</summary>
    Open,
    /// <summary>Flyweights spike F1: string-keyed tables share a <see cref="Shape"/>; tables with an array part, and any table that outgrows a shape, use B.</summary>
    Shaped,
}

/// <summary>
/// A Lua table. Each layout derives from it; the interpreter calls the sealed layout directly through an
/// <see cref="ITableOps"/> struct, while the library and slow paths use these virtual members.
/// The members here are <b>raw</b> (no metamethods) and ignore weak mode, which <see cref="Ops"/> handles.
/// </summary>
public abstract class LuaTable
{
    /// <summary>Set on a table once it has been used as a metatable; any raw write then clears <see cref="MetaFlags"/>.</summary>
    internal bool IsMetatable;

    /// <summary>Metamethod cache, meaningful only while <see cref="IsMetatable"/> (design D3).</summary>
    internal byte MetaFlags;

    internal Value CachedIndex;
    internal Value CachedNewIndex;

    internal const byte IndexCached = 1;
    internal const byte NewIndexCached = 2;

    private LuaTable? _metatable;

    /// <summary>Non-null when the metatable's <c>__mode</c> made this table weak; the layout's own parts are then empty.</summary>
    public WeakStore? Weak { get; private set; }

    public LuaTable? Metatable
    {
        get => _metatable;
        set
        {
            if (value is not null) value.IsMetatable = true;
            _metatable = value;
            var mode = value?.Get(ModeKey).Ref as string;
            var weakK = mode is not null && mode.Contains('k');
            var weakV = mode is not null && mode.Contains('v');
            if (weakK || weakV) MakeWeak(weakK, weakV);
        }
    }

    internal static readonly Value IndexKey = string.Intern("__index");
    internal static readonly Value NewIndexKey = string.Intern("__newindex");
    internal static readonly Value ModeKey = string.Intern("__mode");

    public abstract TableLayout Layout { get; }

    /// <summary>Raw get; nil when absent.</summary>
    public abstract Value Get(in Value key);

    /// <summary>Raw set; nil value removes. Throws for a nil or NaN key.</summary>
    public abstract void Set(in Value key, in Value value);

    /// <summary>A border (<c>#t</c>).</summary>
    public abstract int Length { get; }

    /// <summary>Lua's <c>next</c>: advances <paramref name="key"/> (nil starts); false at the end. Throws for a key not in the table.</summary>
    public abstract bool Next(ref Value key, out Value value);

    /// <summary>Removes everything (used when a table turns weak).</summary>
    protected abstract void Clear();

    public Value this[string key]
    {
        get => Get(key);
        set => Set(key, value);
    }

    /// <summary>Clears the metamethod cache when this table is someone's metatable. Layouts call it on every raw write.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected void OnWrite()
    {
        if (IsMetatable) MetaFlags = 0;
    }

    private void MakeWeak(bool weakK, bool weakV)
    {
        if (Weak is not null) return;
        var store = new WeakStore(weakK, weakV);
        Value k = default;
        while (Next(ref k, out var v)) store.Set(k, v);
        Clear();
        Weak = store;
    }

    public static LuaException NilIndex() => new("table index is nil");

    public static LuaException NaNIndex() => new("table index is NaN");

    public static LuaException InvalidNext() => new("invalid key to 'next'");

    public static LuaTable Create(TableLayout layout, int narr = 0, int nhash = 0) => layout switch
    {
        TableLayout.Dictionary => new DictTable(narr, nhash),
        TableLayout.Node => new NodeTable(narr, nhash),
        TableLayout.Shaped => narr > 0 ? new NodeTable(narr, nhash) : new ShapedTable(nhash),
        _ => new OpenTable(narr, nhash),
    };

    /// <summary>
    /// Lua 5.1's array-size rule, shared by layouts B and C at rehash: the largest power of two <c>n</c> such that
    /// more than half of the slots <c>1..n</c> would be in use. <paramref name="nums"/>[i] counts integer keys in
    /// <c>(2^(i-1), 2^i]</c>; returns the array size and sets <paramref name="inArray"/> to the keys it takes.
    /// </summary>
    internal static int ComputeArraySize(Span<int> nums, int totalIntKeys, out int inArray)
    {
        int a = 0, na = 0, n = 0;
        for (int i = 0, twoToI = 1; i < nums.Length && twoToI / 2 < totalIntKeys; i++, twoToI *= 2)
        {
            if (nums[i] <= 0) continue;
            a += nums[i];
            if (a > twoToI / 2)
            {
                n = twoToI;
                na = a;
            }
        }

        inArray = na;
        return n;
    }

    /// <summary>The <c>nums</c> slot for integer key <paramref name="k"/> (≥ 1): <c>ceil(log2(k))</c>.</summary>
    internal static int CeilLog2(int k) => k <= 1 ? 0 : 32 - System.Numerics.BitOperations.LeadingZeroCount((uint)(k - 1));

    /// <summary>True when <paramref name="key"/> is a number with an integer value in <c>1..int.MaxValue</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool AsArrayIndex(in Value key, out int i)
    {
        if (key.IsNumber)
        {
            var d = key.Number;
            i = (int)d;
            return i == d && i >= 1;
        }

        i = 0;
        return false;
    }

    /// <summary>Unbounded border search past the array part (Lua 5.1's <c>unbound_search</c>).</summary>
    protected int UnboundSearch(int j)
    {
        var i = j;
        j++;
        while (!Get(j).IsNil)
        {
            i = j;
            if (j > int.MaxValue / 2)
            {
                // Pathological table: linear search.
                var n = 1;
                while (!Get(n).IsNil) n++;
                return n - 1;
            }

            j *= 2;
        }

        while (j - i > 1)
        {
            var m = (int)(((long)i + j) / 2);
            if (Get(m).IsNil) j = m;
            else i = m;
        }

        return i;
    }
}
