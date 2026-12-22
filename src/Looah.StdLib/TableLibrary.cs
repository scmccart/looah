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
        Set("remove", Remove);
        Set("setn", SetN);
        Set("sort", _probe is null ? Sort : SortWith(_probe));

        engine.Globals[engine.CreateString("table")] = t;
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
