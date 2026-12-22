using System.Globalization;

namespace Looah;

/// <summary>
/// Lua 5.1's <c>table</c> table (§5.5), on the runtime's public API (host-ports R9), with 5.1.5's compiled-in extras
/// <c>foreach</c>, <c>foreachi</c>, <c>getn</c> and <c>setn</c>. Access is raw, as in PUC-Rio (add-table-and-math-libraries
/// D1). <c>sort</c> is in <c>TableLibrary.Sort.cs</c>.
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

        // table.new and table.clear are reached through require (add-luajit-extensions D4). With package already open
        // they go in its preload now; otherwise the package library adds them when it opens (PackageLibrary.Install).
        if (engine.Globals.RawGet(engine.CreateString("package")).TryGetTable(out var package)
            && package.RawGet(engine.CreateString("preload")).TryGetTable(out var preload))
        {
            AddPreload(engine, preload, t);
        }
    }

    // The largest sizes table.new presizes to. LuaJIT refuses only an array part over 2^27 + 1 slots or a hash part over
    // 2^26; looah checks those limits for the same "table overflow", but presizes no further than these, so one call
    // can't make the host allocate gigabytes at once (engine R4). Past them the table grows as any other does.
    internal const int MaxPresizedArray = 1 << 20;
    internal const int MaxPresizedHash = 1 << 16;

    /// <summary>
    /// Registers <c>table.new</c> and <c>table.clear</c> in <paramref name="preload"/>. As in LuaJIT, the loader also
    /// sets the field in <paramref name="table"/>, the table library's table, and returns the function.
    /// </summary>
    internal static void AddPreload(LuaEngine engine, LuaTable preload, LuaTable table)
    {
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
        var narray = CInt(c.CheckNumber(0));
        var nhash = CInt(c.CheckNumber(1));

        // lua_createtable's limits, on the sizes as unsigned: an array part of narray + 1 slots (none for 0, and -1
        // wraps to none) and a hash part of the next power of two.
        var arraySlots = narray == 0 ? 0u : (uint)narray + 1;
        if (arraySlots > (1u << 27) + 1 || (uint)nhash > 1u << 26)
        {
            c.Error("table overflow");
        }

        var array = arraySlots == 0 ? 0 : (int)Math.Min(arraySlots - 1, MaxPresizedArray);
        return c.Return(c.Engine.CreateTable(array, (int)Math.Min((uint)nhash, MaxPresizedHash)));
    }

    // C's (int32_t) cast of a double as x86-64 performs it: truncation, and the smallest value for NaN, infinities and
    // anything out of range.
    private static int CInt(double d) => d is > -2147483649.0 and < 2147483648.0 ? (int)d : int.MinValue;

    // table.move(a1, f, e, t [, a2]) as LuaJIT 2.1 runs it (recorded in luajit/move.lua): raw reads and writes, with the
    // positions kept as numbers and each key truncated to a 32-bit integer when it is used, so non-integer positions
    // behave as LuaJIT's do. The copy runs backwards when the ranges overlap with t inside f..e in the same table.
    // Strings convert to numbers. Returns a2. LuaJIT's is a Lua function of five parameters, so a missing argument is
    // reported as nil, not as "no value".
    private static int Move(ref LuaCallContext c)
    {
        RequirePresent(ref c, 0, "table");
        var a1 = c.CheckTable(0);
        RequirePresent(ref c, 1, "number");
        var f = c.CheckNumber(1);
        RequirePresent(ref c, 2, "number");
        var e = c.CheckNumber(2);
        RequirePresent(ref c, 3, "number");
        var t = c.CheckNumber(3);
        var a2 = c[4].IsNil ? a1 : c.CheckTable(4);
        if (e >= f)
        {
            var d = t - f;
            if (t > e || t <= f || a2 != a1)
            {
                for (var i = f; i <= e; i++)
                {
                    a2[CInt(i + d)] = a1.RawGet(CInt(i));
                }
            }
            else
            {
                for (var i = e; i >= f; i--)
                {
                    a2[CInt(i + d)] = a1.RawGet(CInt(i));
                }
            }
        }

        return c.Return(a2);
    }

    // Raises "T expected, got nil" for an argument that wasn't passed (Move).
    private static void RequirePresent(ref LuaCallContext c, int index, string expected)
    {
        if (index >= c.ArgumentCount)
        {
            c.ArgumentError(index, expected + " expected, got nil");
        }
    }

    // Per engine, like the string library's: concat builds its result in it (D4). Nothing is static (engine R9). Made
    // here so the delegate holds the state alone, not the rest of Install's locals.
    private static LuaHostFunction ConcatWith(StringState state) => (ref LuaCallContext c) => Concat(ref c, state);

    private static LuaHostFunction SortWith(SortProbe probe) => (ref LuaCallContext c) => SortProbed(ref c, probe);

    private static int SetN(ref LuaCallContext c)
    {
        c.CheckTable(0);
        c.Error("'setn' is obsolete");
        return 0;
    }

    // D1: the border is raw; insert past it writes the element and moves nothing beyond it.
    private static int Insert(ref LuaCallContext c)
    {
        var t = c.CheckTable(0);
        var end = t.Length + 1; // the first empty slot
        int pos;
        switch (c.ArgumentCount)
        {
            case 2:
                pos = end;
                break;
            case 3:
                pos = c.CheckInt(1);
                end = Math.Max(end, pos);

                // Above zero the shift is bounded by #t; below it, by the keys present (ShiftBelowZero).
                for (var i = end; i > Math.Max(pos, 0); i--)
                {
                    t[i] = t.RawGet(i - 1);
                }

                if (pos < 0)
                {
                    ShiftBelowZero(t, pos);
                }

                break;
            default:
                c.Error("wrong number of arguments to 'insert'");
                return 0;
        }

        t[pos] = c[c.ArgumentCount - 1];
        return 0;
    }

    // The rest of insert's shift, for a position below zero: t[i] = t[i - 1] for i from 0 down to pos + 1, as PUC-Rio
    // does one key at a time. A position such as -2^31 would make that two billion steps inside one host call, which
    // nothing can interrupt, so only the keys present move: those in pos+1..0 are cleared, then those in pos..-1 go up
    // by one. The result is the same; the cost is the table's size. Rare, so the list may allocate.
    private static void ShiftBelowZero(LuaTable t, int pos)
    {
        var present = new List<(int Key, LuaValue Value)>();
        LuaValue key = default;
        while (t.Next(ref key, out var value))
        {
            if (key.TryGetNumber(out var d) && d >= pos && d <= 0 && d == Math.Floor(d))
            {
                present.Add(((int)d, value));
            }
        }

        foreach (var (k, _) in present)
        {
            if (k > pos)
            {
                t[k] = LuaValue.Nil;
            }
        }

        foreach (var (k, value) in present)
        {
            if (k < 0)
            {
                t[k + 1] = value;
            }
        }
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

        var removed = t.RawGet(pos);
        for (; pos < end; pos++)
        {
            t[pos] = t.RawGet(pos + 1);
        }

        t[end] = LuaValue.Nil;
        return c.Return(removed);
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

        Span<byte> number = stackalloc byte[LuaEngine.MaxNumberLength];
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
                total += LuaEngine.FormatNumber(d, number);
            }
            else
            {
                c.Error(string.Create(CultureInfo.InvariantCulture, $"invalid value ({value.TypeName}) at index {i} in table for 'concat'"));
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
                : number[..LuaEngine.FormatNumber(value.AsNumber(), number)];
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
