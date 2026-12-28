using System.Globalization;
using Looah.Interop;

namespace Looah;

/// <summary>
/// Lua 5.1's <c>table</c> table (§5.5), on the runtime's public API (host-ports R9), with 5.1.5's compiled-in extras
/// <c>foreach</c>, <c>foreachi</c>, <c>getn</c> and <c>setn</c>. Access is raw, as in PUC-Rio (add-table-and-math-libraries
/// D1). <c>sort</c> is in <c>TableLibrary.Sort.cs</c>, and <c>move</c> in <c>TableLibrary.Move.cs</c>.
/// </summary>
internal sealed partial class TableLibrary : LuaLibrary
{
    private readonly SortProbe? _probe;

    public TableLibrary()
    {
    }

    /// <summary>A library whose <c>sort</c> counts on <paramref name="probe"/> (tests: the differential check of D2).</summary>
    internal TableLibrary(SortProbe probe) => _probe = probe;

    public override string Name => "table";

    public override void Install(LuaEngine engine)
    {
        var t = engine.CreateTable(0, 10);
        void Set(string name, LuaHostFunction body) => t[engine.CreateString(name)] = engine.CreateFunction(name, body);

        Set("concat", ConcatWith(new StringState(engine)));
        Set("foreach", Foreach);
        Set("foreachi", Foreachi);
        Set("getn", static (ref LuaCallContext c) => c.Return(c.CheckTable(0).Length));
        Set("insert", Insert);
        Set("maxn", Maxn);
        Set("move", Move);
        Set("remove", Remove);
        Set("setn", SetN);
        Set("sort", _probe is null ? Sort : SortWith(_probe));

        engine.Globals[engine.CreateString("table")] = t;

        TryAddPreload(engine);
    }

    // The largest sizes table.new presizes to. LuaJIT refuses only an array part over 2^27 + 1 slots or a hash part over
    // 2^26; looah checks those limits for the same "table overflow", but presizes no further than these, so one call
    // can't make the host allocate gigabytes at once (engine R4). Past them the table grows as any other does.
    internal const int MaxPresizedArray = 1 << 20;
    internal const int MaxPresizedHash = 1 << 16;

    /// <summary>
    /// Registers <c>table.new</c> and <c>table.clear</c>, which are reached through <c>require</c>
    /// (add-luajit-extensions D4), in <c>package.preload</c>. This library and the package library both call it when they
    /// open, so that the second to open does it, whichever that is. As in LuaJIT, the loader also sets the field in the
    /// table library's table, and returns the function.
    /// </summary>
    internal static void TryAddPreload(LuaEngine engine)
    {
        if (!engine.Globals.RawGet(engine.CreateString("table")).TryGetTable(out var table)
            || !engine.Globals.RawGet(engine.CreateString("package")).TryGetTable(out var package)
            || !package.RawGet(engine.CreateString("preload")).TryGetTable(out var preload))
        {
            return;
        }

        void Add(string name, LuaHostFunction body)
        {
            var key = engine.CreateString(name);
            preload[engine.CreateString("table." + name)] = engine.CreateFunction("table." + name, (ref LuaCallContext c) =>
            {
                var function = c.Engine.CreateFunction(name, body);
                table[key] = function;
                return c.Return(function);
            });
        }

        Add("new", New);
        Add("clear", static (ref LuaCallContext c) =>
        {
            c.CheckTable(0).Clear();
            return 0;
        });
    }

    // table.new(narray, nhash): both required, as lj_lib_checkint reads them.
    private static int New(ref LuaCallContext c)
    {
        var narray = CText.ToInt32(c.CheckNumber(0));
        var nhash = CText.ToInt32(c.CheckNumber(1));

        // lua_createtable's limits, on the sizes as unsigned: an array part of narray + 1 slots (none for 0, and -1
        // wraps to none) and a hash part of the next power of two.
        var arraySlots = narray == 0 ? 0u : (uint)narray + 1;
        if (arraySlots > (1u << 27) + 1 || (uint)nhash > 1u << 26)
        {
            c.ThrowError("table overflow");
        }

        var array = arraySlots == 0 ? 0 : (int)Math.Min(arraySlots - 1, MaxPresizedArray);
        return c.Return(c.Engine.CreateTable(array, (int)Math.Min((uint)nhash, MaxPresizedHash)));
    }

    // Raises "T expected, got nil" for an argument that wasn't passed (Move).
    private static void RequirePresent(ref LuaCallContext c, int index, string expected)
    {
        if (index >= c.ArgumentCount)
        {
            c.ThrowArgumentError(index, expected + " expected, got nil");
        }
    }

    // Per engine, like the string library's: concat builds its result in it (D4). Nothing is static (engine R9). Made
    // here so the delegate holds the state alone, not the rest of Install's locals.
    private static LuaHostFunction ConcatWith(StringState state) => (ref LuaCallContext c) => Concat(ref c, state);

    private static LuaHostFunction SortWith(SortProbe probe) => (ref LuaCallContext c) => SortProbed(ref c, probe);

    private static int SetN(ref LuaCallContext c)
    {
        c.CheckTable(0);
        c.ThrowError("'setn' is obsolete");
        return 0;
    }

    // D1: the border is raw; insert past it writes the element and moves nothing beyond it.
    private static int Insert(ref LuaCallContext c)
    {
        var t = c.CheckTable(0);
        switch (c.ArgumentCount)
        {
            case 2:
                t[t.Length + 1] = c[1];
                return 0;
            case 3:
                InsertAt(c.Engine, t, c.CheckInt(1), c[2]);
                return 0;
            default:
                c.ThrowError("wrong number of arguments to 'insert'");
                return 0;
        }
    }

    private static void InsertAt(LuaEngine engine, LuaTable t, int pos, LuaValue value)
    {
        // While it moves values and no nils, only the first write makes a key, so only that one can be refused. A weak
        // table may lose a value at any time.
        var end = Math.Max(t.Length + 1, pos);
        var i = end;
        if (!t.IsWeak)
        {
            for (; i > Math.Max(pos, 0) && t.RawGet(i - 1) is { IsNil: false } moved; i--)
            {
                t[i] = moved;
            }
        }

        if (i == pos)
        {
            t[pos] = value;   // there, or the first empty slot and all this call writes
            return;
        }

        try
        {
            InsertSparse(engine, t, pos, i, value);
        }
        catch
        {
            // Every one of these keys is there, so none of the writes can be refused.
            for (var k = i + 1; k < end; k++)
            {
                t[k] = t.RawGet(k + 1);
            }

            if (i < end)
            {
                t[end] = LuaValue.Nil;
            }

            throw;
        }
    }

    // The rest of insert's shift, where there are holes, or for a position below zero: t[i] = t[i - 1] from last down to
    // pos + 1, as PUC-Rio does one key at a time, then t[pos] = value. A position such as -2^31 would make that two
    // billion steps inside one host call, which nothing can interrupt, and #t can be nearly as large in a table of few keys.
    // So only the keys present move: they are looked up while enough are found, and then the table is searched. The result is
    // the same; the cost is the table's size. Rare, so the list may allocate.
    private static void InsertSparse(LuaEngine engine, LuaTable t, int pos, int last, LuaValue value)
    {
        var writes = new List<(int Key, LuaValue Value)>();
        var k = last - 1;
        for (var credit = MaxIdleSteps; k >= Math.Max(pos, 1) && credit > 0; k--)
        {
            var moved = t.RawGet(k);
            if (moved.IsNil)
            {
                credit--;
            }
            else
            {
                credit++;
                Charged.Add(engine, writes, (k + 1, moved));
            }
        }

        if (pos <= k)
        {
            AddPresent(engine, t, pos, k, 1, writes);
        }

        var shifted = writes.Count;
        if (!value.IsNil)
        {
            Charged.Add(engine, writes, (pos, value));
        }

        MakeRoom(engine, t, writes);
        t[last] = LuaValue.Nil;
        for (var i = 0; i < shifted; i++)
        {
            t[writes[i].Key - 1] = LuaValue.Nil;
        }

        foreach (var (target, moved) in writes)
        {
            t[target] = moved;
        }
    }

    /// <summary>Adds the entries with keys from <paramref name="from"/> to <paramref name="to"/>, to be written <paramref name="by"/> keys further.</summary>
    private static void AddPresent(LuaEngine engine, LuaTable t, int from, int to, int by, List<(int Key, LuaValue Value)> writes)
    {
        LuaValue key = default;
        while (t.Next(ref key, out var moved))
        {
            if (key.TryGetNumber(out var d) && d >= from && d <= to && d == Math.Floor(d))
            {
                Charged.Add(engine, writes, ((int)d + by, moved));
            }
        }
    }

    /// <summary>
    /// Gives <paramref name="t"/> the keys of <paramref name="writes"/> it doesn't have, so that none of these writes can
    /// be refused after this, nor clearing any key first: a key that was removed keeps its place until another is added.
    /// If one is refused here, the table is left as it was (engine R4).
    /// </summary>
    private static void MakeRoom(LuaEngine engine, LuaTable t, List<(int Key, LuaValue Value)> writes)
    {
        var added = new List<int>();
        var held = new List<LuaValue>();   // a weak table's own values: an entry whose value died could lose its place
        try
        {
            foreach (var (key, value) in writes)
            {
                var old = t.RawGet(key);
                if (old.IsNil)
                {
                    Charged.Add(engine, added, key);
                    t[key] = value;
                }
                else if (t.IsWeak)
                {
                    Charged.Add(engine, held, old);
                }
            }
        }
        catch
        {
            foreach (var key in added)
            {
                t[key] = LuaValue.Nil;
            }

            throw;
        }

        GC.KeepAlive(held);
    }

    // D1: a position outside 1..#t removes nothing and returns nothing.
    private static int Remove(ref LuaCallContext c)
    {
        var t = c.CheckTable(0);
        var end = t.Length;
        var pos = c.OptionalInt(1, end);
        if (pos < 1 || pos > end)
        {
            return 0;
        }

        // While it moves values and no nils, only the first write can make a key, so only that one can be refused. A weak
        // table may lose a value at any time.
        var removed = t.RawGet(pos);
        var i = pos;
        if (!t.IsWeak)
        {
            for (; i < end && t.RawGet(i + 1) is { IsNil: false } moved; i++)
            {
                t[i] = moved;
            }
        }

        if (i == end)
        {
            t[end] = LuaValue.Nil;
            return c.Return(removed);
        }

        try
        {
            RemoveSparse(c.Engine, t, i, end);
        }
        catch
        {
            // Every one of these keys is there, so none of the writes can be refused.
            for (var k = i; k > pos; k--)
            {
                t[k] = t.RawGet(k - 1);
            }

            t[pos] = removed;
            throw;
        }

        return c.Return(removed);
    }

    // The rest of remove's shift, where there are holes: t[i] = t[i + 1] from first up to end - 1, then t[end] = nil. As in
    // InsertSparse, only the keys present move, and all keys are made before any is cleared.
    private static void RemoveSparse(LuaEngine engine, LuaTable t, int first, int end)
    {
        var writes = new List<(int Key, LuaValue Value)>();
        var i = first + 1;
        for (var credit = MaxIdleSteps; i <= end && credit > 0; i++)
        {
            var moved = t.RawGet(i);
            if (moved.IsNil)
            {
                credit--;
            }
            else
            {
                credit++;
                Charged.Add(engine, writes, (i - 1, moved));
            }
        }

        if (i <= end)
        {
            AddPresent(engine, t, i, end, -1, writes);
        }

        MakeRoom(engine, t, writes);
        t[first] = LuaValue.Nil;
        foreach (var (target, _) in writes)
        {
            t[target + 1] = LuaValue.Nil;
        }

        foreach (var (target, moved) in writes)
        {
            t[target] = moved;
        }
    }

    // The largest positive numeric key, or 0: every key is visited, as lua_next visits them.
    private static int Maxn(ref LuaCallContext c)
    {
        var t = c.CheckTable(0);
        var max = 0.0;
        LuaValue key = default;
        while (t.Next(ref key, out _))
        {
            if (key.TryGetNumber(out var number) && number > max)
            {
                max = number;
            }
        }

        return c.Return(max);
    }

    // D3: the function is called as a nested call, so a yield inside it is refused. The arguments are a params span on
    // the .NET stack: nothing is allocated (D8).
    private static int Foreach(ref LuaCallContext c)
    {
        var t = c.CheckTable(0);
        var f = c.CheckFunction(1);
        LuaValue key = default;
        while (t.Next(ref key, out var value))
        {
            var result = c.Engine.Call(f, key, value);
            if (!result.IsNil)
            {
                return c.Return(result);
            }
        }

        return 0;
    }

    private static int Foreachi(ref LuaCallContext c)
    {
        var t = c.CheckTable(0);
        var f = c.CheckFunction(1);
        var n = t.Length; // once, before any call
        for (var i = 1; i <= n; i++)
        {
            var result = c.Engine.Call(f, i, t.RawGet(i));
            if (!result.IsNil)
            {
                return c.Return(result);
            }
        }

        return 0;
    }

    // D4: every element is checked and measured first, so a bad value or an oversized result fails before anything is
    // built; then the result is written once. Numbers are formatted on the stack, as tostring's %.14g, in both passes.
    private static int Concat(ref LuaCallContext c, StringState state)
    {
        // Checked in PUC-Rio's order: the separator, the table, then the range.
        var sep = c[1].IsNil ? LuaString.Empty : c.CheckString(1);
        var t = c.CheckTable(0);
        var first = c.OptionalInt(2, 1);
        var last = c.OptionalInt(3, t.Length);
        if (first > last)
        {
            return c.Return(LuaString.Empty);
        }

        Span<byte> number = stackalloc byte[ILuaLibrarySupport.MaxNumberLength];
        var total = (long)sep.Length * ((long)last - first);
        for (long i = first; i <= last; i++)
        {
            var value = t.RawGet((int)i);
            if (value.TryGetString(out var s))
            {
                total += s.Length;
            }
            else if (value.TryGetNumber(out var d))
            {
                total += ILuaLibrarySupport.FormatNumber(d, number);
            }
            else
            {
                c.ThrowError(string.Create(CultureInfo.InvariantCulture, $"invalid value ({value.TypeName}) at index {i} in table for 'concat'"));
            }
        }

        if (total > c.Engine.Options.MaxStringLength)
        {
            throw new LuaException("string length overflow");
        }

        using var result = state.Begin();
        var bytes = result.Extend((int)total);
        var at = 0;
        var separator = sep.AsSpan();
        for (long i = first; i <= last; i++)
        {
            var value = t.RawGet((int)i);
            ReadOnlySpan<byte> text = value.TryGetString(out var s)
                ? s.AsSpan()
                : number[..ILuaLibrarySupport.FormatNumber(value.AsNumber(), number)];
            text.CopyTo(bytes[at..]);
            at += text.Length;
            if (i < last)
            {
                separator.CopyTo(bytes[at..]);
                at += separator.Length;
            }
        }

        return c.Return(result.ToLuaString());
    }
}
