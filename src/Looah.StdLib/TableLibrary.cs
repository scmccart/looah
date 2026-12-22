using System.Globalization;
using System.Runtime.CompilerServices;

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

    /// <summary>A library whose <c>sort</c> reports to <paramref name="probe"/> (tests: the differential check of D2).</summary>
    internal TableLibrary(SortProbe probe) => _probe = probe;

    public override string Name => "table";

    public override void Install(LuaEngine engine)
    {
        // Per engine, like the string library's: concat builds its result in it (D4). Nothing is static (engine R9).
        var state = new StringState(engine);
        var probe = _probe;
        var t = engine.CreateTable(0, 10);
        void Set(string name, LuaHostFunction body) => t[engine.CreateString(name)] = engine.CreateFunction(name, body);

        Set("concat", (ref LuaCallContext c) => Concat(ref c, state));
        Set("foreach", Foreach);
        Set("foreachi", Foreachi);
        Set("getn", static (ref LuaCallContext c) => c.Return(c.CheckTable(0).Length));
        Set("insert", Insert);
        Set("maxn", Maxn);
        Set("remove", Remove);
        Set("setn", SetN);
        if (probe is null)
        {
            Set("sort", static (ref LuaCallContext c) => Sort(ref c, probe: null));
        }
        else
        {
            Set("sort", (ref LuaCallContext c) => Sort(ref c, probe));
        }

        engine.Globals[engine.CreateString("table")] = t;
    }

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
                for (var i = end; i > pos; i--)
                {
                    t[i] = t.RawGet(i - 1);
                }

                break;
            default:
                c.Error("wrong number of arguments to 'insert'");
                return 0;
        }

        t[pos] = c[c.ArgumentCount - 1];
        return 0;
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

    // D3: the function is called as a nested call, so a yield inside it is refused.
    private static int Foreach(ref LuaCallContext c)
    {
        var t = c.CheckTable(0);
        c.CheckFunction(1);
        var f = c[1];
        LuaValue key = default;
        while (t.Next(ref key, out var value))
        {
            var result = CallTwo(ref c, f, key, value);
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
        c.CheckFunction(1);
        var f = c[1];
        var n = t.Length; // once, before any call
        for (var i = 1; i <= n; i++)
        {
            var result = CallTwo(ref c, f, i, t.RawGet(i));
            if (!result.IsNil)
            {
                return c.Return(result);
            }
        }

        return 0;
    }

    // f(a, b), adjusted to one result. The arguments live on the .NET stack: nothing is allocated (D8).
    internal static LuaValue CallTwo(ref LuaCallContext c, LuaValue f, LuaValue a, LuaValue b)
    {
        var args = default(Two);
        args[0] = a;
        args[1] = b;
        LuaValue result = default;
        c.Call(f, args, new Span<LuaValue>(ref result));
        return result;
    }

    // D4: every element is checked and measured first, so a bad value or an oversized result fails before anything is
    // built; then the result is written once.
    private static int Concat(ref LuaCallContext c, StringState state)
    {
        // Checked in PUC-Rio's order: the separator, the table, then the range.
        var sep = c[1].IsNil ? LuaString.Empty : c.CheckString(1);
        var t = c.CheckTable(0);
        var first = c.OptionalInt(2, 1);
        var last = c[3].IsNil ? t.Length : c.CheckInt(3);
        if (first > last)
        {
            return c.Return(LuaString.Empty);
        }

        var engine = c.Engine;
        var total = (long)sep.Length * ((long)last - first);
        for (long i = first; i <= last; i++)
        {
            var value = t.RawGet((int)i);
            if (value.TryGetString(out var s))
            {
                total += s.Length;
            }
            else if (value.IsNumber)
            {
                total += engine.ToText(value).Length; // tostring's %.14g
            }
            else
            {
                c.Error(string.Create(CultureInfo.InvariantCulture, $"invalid value ({value.TypeName}) at index {i} in table for 'concat'"));
            }
        }

        if (total > engine.Options.MaxStringLength)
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
            var text = value.TryGetString(out var s) ? s.AsSpan() : engine.ToText(value).AsSpan();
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

    [InlineArray(2)]
    private struct Two
    {
        private LuaValue _first;
    }
}

/// <summary>What a test sees of <c>sort</c>: whether to take the general path only, and how many comparisons ran.</summary>
internal sealed class SortProbe
{
    /// <summary>Compare every pair through <see cref="LuaCallContext.LessThan"/>, never the inline number and string path.</summary>
    public bool GeneralOnly { get; set; }

    /// <summary>Comparisons made, by either path.</summary>
    public long Comparisons { get; set; }
}
