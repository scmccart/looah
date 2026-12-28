using Looah.Interop;

namespace Looah.StdLib.Tests;

[LuaTable]
internal sealed partial class Crate
{
    public int Count { get; set; } = 1;

    public string? Label { get; set; }

    public Crate? Inner { get; set; }

    public Crate? Other { get; set; }

    public List<Crate> Items { get; set; } = [];
}

/// <summary>How tables convert, and what bounds it (table-conversions, script-containment; D-087).</summary>
public sealed class TableConversionTests
{
    private static Lua WithCrates(LuaEngineOptions? options = null)
    {
        var lua = options is null ? new Lua() : new Lua(options);
        Register(lua.Engine);
        return lua;
    }

    private static void Register(LuaEngine engine)
    {
        engine.RegisterMarshaler<Crate, Crate.LuaShape>();
        engine.RegisterMarshaler<int[], LuaArrayMarshaler<int, LuaValueMarshaler<int>>>();
        engine.RegisterMarshaler<IReadOnlyList<int>, LuaArrayMarshaler<int, LuaValueMarshaler<int>>>();
        engine.RegisterMarshaler<List<string>, LuaListMarshaler<string, LuaStringMarshaler>>();
        engine.RegisterMarshaler<List<int?>, LuaListMarshaler<int?, LuaValueMarshaler<int?>>>();
        engine.RegisterMarshaler<Dictionary<string, int>, LuaDictionaryMarshaler<string, int, LuaStringMarshaler, LuaValueMarshaler<int>>>();
        engine.RegisterMarshaler<IReadOnlyDictionary<int, string>, LuaDictionaryMarshaler<int, string, LuaValueMarshaler<int>, LuaStringMarshaler>>();
        engine.Globals[engine.CreateString("take")] = engine.CreateFunction("take", static (ref c) => c.Return(c.Argument<Crate>(0).Count));
    }

    private static T Run<T>(string source) => Run<T>(WithCrates(), source);

    private static T Run<T>(Lua lua, string source) => lua.Engine.Invoke<T>(lua.Compile(source));

    private static string Error<T>(string source) => Assert.Throws<LuaException>(() => Run<T>(source)).Message;

    [Fact]
    public void Collections_are_copies()
    {
        Assert.Equal([1, 2, 3], Run<int[]>("return { 1, 2, 3, x = 4 }"));
        Assert.Equal([1, 2], Run<IReadOnlyList<int>>("return { 1, 2 }"));
        Assert.Equal(["a", "b"], Run<List<string>>("return { 'a', 'b' }"));
        Assert.Equal([1, null, 3], Run<List<int?>>("return { 1, nil, 3 }"));
        Assert.Empty(Run<int[]>("return {}"));
        Assert.Equal(new() { ["a"] = 1, ["b"] = 2 }, Run<Dictionary<string, int>>("return { a = 1, b = 2 }"));
        Assert.Equal("y", Run<IReadOnlyDictionary<int, string>>("return { 'x', [-5] = 'y' }")[-5]);
        Assert.Empty(Run<Dictionary<string, int>>("return {}"));
    }

    // The first border is before the nils, where '#' stops too.
    [Fact]
    public void Nils_in_a_list_end_it_only_at_its_end()
    {
        Assert.Equal([1, null, 3], Run<List<int?>>("return { 1, nil, 3, nil }"));
        Assert.Equal([null, 5], Run<List<int?>>("return { nil, 5, nil }"));
        Assert.Contains("[2] is nil", Error<int[]>("return { 1, nil, 3, nil }").Replace("'", "", StringComparison.Ordinal), StringComparison.Ordinal);
        var lua = WithCrates();
        Assert.Equal([1, null, 3], lua.Engine.Invoke<List<int?>, List<int?>>(lua.Compile("return ..."), [1, null, 3, null]));
    }

    [Fact]
    public void Collections_become_tables()
    {
        var lua = WithCrates();
        var echo = lua.Compile("local t = ... return #t, t[1], t[2]");
        Assert.Equal((2, 7), lua.Engine.Invoke<int[], int, int>(echo, [7, 8]));
        Assert.Equal((2, "a"), lua.Engine.Invoke<List<string>, int, string>(echo, ["a", "b"]));
        Assert.Equal((1, 9), lua.Engine.Invoke<IReadOnlyList<int>, int, int>(echo, [9]));
        Assert.Equal(3, lua.Engine.Invoke<Dictionary<string, int>, int>(lua.Compile("local t = ... return t.a + t.b"), new() { ["a"] = 1, ["b"] = 2 }));
    }

    [Fact]
    public void A_shape_keeps_defaults_and_nests()
    {
        var crate = Run<Crate>("return { label = 'top', inner = { count = 5 }, items = { { count = 2 }, {} }, unknown = 1 }");
        Assert.Equal((1, "top", 5, null), (crate.Count, crate.Label, crate.Inner!.Count, crate.Other));
        Assert.Equal([2, 1], crate.Items.Select(i => i.Count));
    }

    [Fact]
    public void A_shape_becomes_a_table_without_nulls()
    {
        var lua = WithCrates();
        var crate = new Crate { Count = 3, Items = [new Crate { Label = "x" }] };
        Assert.Equal((3, "x"), lua.Engine.Invoke<Crate, int, string>(lua.Compile("local c = ... assert(c.inner == nil) return c.count, c.items[1].label"), crate));
    }

    [Theory]
    [InlineData("return 1", "result #1 of main chunk test is the number 1 where a Crate was expected")]
    [InlineData("return { count = 'x' }", "result #1 of main chunk test: 'count' is a string: a whole number that fits int or nil was expected")]
    [InlineData("return { inner = { items = { {}, {}, { count = 1.5 } } } }", "result #1 of main chunk test: 'inner.items[3].count' is the number 1.5: a whole number that fits int or nil was expected")]
    [InlineData("return { items = { x = 1 } }", "result #1 of main chunk test: table without an entry [1] is not a list (in 'items')")]
    [InlineData("return { items = { {}, nil, {} } }", "result #1 of main chunk test: 'items[2]' is nil: a Crate was expected")]
    public void A_failure_in_a_result_names_the_place(string source, string expected) => Assert.Equal(expected, Error<Crate>(source));

    [Theory]
    [InlineData("take(1)", "test:1: bad argument #1 to 'take' (Crate expected, got number)")]
    [InlineData("take()", "test:1: bad argument #1 to 'take' (Crate expected, got no value)")]
    [InlineData("take({ inner = { label = 1 } })", "test:1: bad argument #1 to 'take' ('inner.label' is the number 1: a string or nil was expected)")]
    [InlineData("take({ inner = { [1] = 1, items = 5 } })", "test:1: bad argument #1 to 'take' ('inner.items' is the number 5: a list or nil was expected)")]
    public void A_failure_in_an_argument_names_the_place(string source, string expected) =>
        Assert.Equal(expected, Assert.Throws<LuaException>(() => WithCrates().Run(source)).Message);

    [Fact]
    public void A_dictionary_of_other_keys_is_refused()
    {
        Assert.Equal("result #1 of main chunk test: each key must be a string, not the number 1", Error<Dictionary<string, int>>("return { 'x' }"));
        Assert.Equal("result #1 of main chunk test: 'a' is true: a whole number that fits int was expected", Error<Dictionary<string, int>>("return { a = true }"));
    }

    [Fact]
    public void Keys_that_become_one_are_refused()
    {
        var lua = WithCrates();
        lua.Engine.RegisterMarshaler<Dictionary<float, int>, LuaDictionaryMarshaler<float, int, LuaValueMarshaler<float>, LuaValueMarshaler<int>>>();
        lua.Engine.RegisterMarshaler<Dictionary<ulong, int>, LuaDictionaryMarshaler<ulong, int, LuaValueMarshaler<ulong>, LuaValueMarshaler<int>>>();
        var error = Assert.Throws<LuaException>(() => Run<Dictionary<float, int>>(lua, "return { [0.1] = 1, [0.1 + 1e-12] = 2 }"));
        Assert.Contains("two keys are the same as a number", error.Message, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => LuaConvert<Dictionary<ulong, int>>.ToLua(lua.Engine, new() { [1ul << 53] = 1, [(1ul << 53) + 1] = 2 }));
        Assert.False(LuaConvert<Dictionary<ulong, int>>.ToLua(lua.Engine, new() { [1] = 1, [2] = 2 }).IsNil);
    }

    // One marshaler that failed inside a table must not leave its depth or its reason to the next.
    [Fact]
    public void A_marshaler_can_try_several()
    {
        var lua = WithCrates();
        lua.Engine.RegisterMarshaler<List<object>, LuaListMarshaler<object, CrateOrList>>();
        var items = Run<List<object>>(lua, "local t = {} for i = 1, 1000 do t[i] = { i } end t[1001] = {} return t");
        Assert.Equal(1001, items.Count);
        Assert.Equal([1000], Assert.IsType<int[]>(items[999]));
        Assert.IsType<Crate>(items[1000]);
        var error = Assert.Throws<LuaException>(() => Run<List<object>>(lua, "return { {}, { 1 }, { 'x' } }"));
        Assert.EndsWith("'[3]' is a table: a crate or a list was expected", error.Message, StringComparison.Ordinal);
    }

    private readonly struct CrateOrList : ILuaMarshaler<object>
    {
        public static string Expected => "a crate or a list";

        public static LuaValue ToLua(LuaEngine engine, object value) => default;

        public static bool TryFromLua(ref LuaReading reading, LuaValue value, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out object result)
        {
            result = reading.Try<Strict, Strict>(value, out _) ? new Crate()
                : reading.Try<int[], LuaArrayMarshaler<int, LuaValueMarshaler<int>>>(value, out var items) ? items
                : null;
            return result is not null;
        }
    }

    [Fact]
    public void A_marshalers_own_words_are_in_every_message()
    {
        var lua = WithCrates();
        lua.Engine.RegisterMarshaler<Version, Versions>();
        lua.Engine.Globals[lua.Engine.CreateString("use")] = lua.Engine.CreateFunction("use", static (ref c) => c.Return(c.Argument<Version>(0).Major));
        Assert.Equal("result #1 of main chunk test is the number 1 where a version such as 1.2 was expected", Assert.Throws<LuaException>(() => Run<Version>(lua, "return 1")).Message);
        Assert.Contains("(version such as 1.2 expected, got number)", Assert.Throws<LuaException>(() => lua.Run("use(1)")).Message, StringComparison.Ordinal);
    }

    private readonly struct Versions : ILuaMarshaler<Version>
    {
        public static string Expected => "a version";

        public static LuaValue ToLua(LuaEngine engine, Version value) => default;

        public static bool TryFromLua(ref LuaReading reading, LuaValue value, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out Version result)
        {
            result = null;
            return reading.Fail("a version such as 1.2", value);
        }
    }

    // Each of the 100 tables has the next one twice, and the marshaler finds its children's through the engine.
    [Fact]
    public void A_registered_marshaler_goes_on_with_the_limits()
    {
        var lua = WithCrates();
        lua.Engine.RegisterMarshaler<Pair, Pair>();
        const string source = "local t = {} for i = 1, 100 do t = { t, t } end return t";
        Assert.Contains("table too large to convert", Assert.Throws<LuaException>(() => Run<Pair>(lua, source)).Message, StringComparison.Ordinal);
    }

    private sealed class Pair : ILuaMarshaler<Pair>
    {
        public static string Expected => "a pair";

        public static LuaValue ToLua(LuaEngine engine, Pair value) => default;

        public static bool TryFromLua(ref LuaReading reading, LuaValue value, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out Pair result)
        {
            result = null;
            if (!reading.TryEnter(value, out var table))
            {
                return false;
            }

            for (var i = 1; i <= table.Length; i++)
            {
                if (!LuaValueMarshaler<Pair>.TryFromLua(ref reading, table[i], out _))
                {
                    return false;
                }
            }

            reading.Leave();
            result = new Pair();
            return true;
        }
    }

    [Fact]
    public void No_metamethod_runs()
    {
        var crate = Run<Crate>("return setmetatable({}, { __index = function() error('called') end })");
        Assert.Equal(1, crate.Count);
    }

    // A script controls all of these. None may take the process with it, or run on for ever.
    [Theory]
    [InlineData("local t = {} t.inner = t return t", "tables nested too deeply to convert")]
    [InlineData("local t = {} t.items = { t } return t", "tables nested too deeply to convert")]
    [InlineData("local t = {} for i = 1, 100 do t = { inner = t, other = t } end return t", "table too large to convert")]
    [InlineData("local t = {} for i = 1, 8 do local u = {} for j = 1, 100 do u[j] = t end t = { items = u } end return t", "table too large to convert")]
    [InlineData("local s = ('x'):rep(1e6) local t = {} for i = 1, 1000 do t[i] = { label = s } end return { items = t }", "table too large to convert")]
    public void A_hostile_table_is_refused(string source, string reason)
    {
        var lua = WithCrates();
        Assert.Contains(reason, Assert.Throws<LuaException>(() => Run<Crate>(lua, source)).Message, StringComparison.Ordinal);

        // In a script, what the conversion has made so far may reach the memory limit first.
        var error = lua.Run($"print(select(2, pcall(take, (function() {source} end)())))");
        Assert.True(error.Contains(reason, StringComparison.Ordinal) || error == "not enough memory\n", error);
        Assert.Equal("1\n", lua.Run("print(take({}))"));
    }

    [Fact]
    public void A_sparse_table_allocates_nothing_of_its_length()
    {
        // Past the 4 entries of the array part, the search for a border tries 5, 10, 20 and so on.
        const string sparse = "local t = { 1, 1, nil, 1 } for i = 0, 27 do t[5 * 2 ^ i] = 1 end assert(#t >= 5 * 2 ^ 27) return t";
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Contains("table too sparse to be a list", Error<int[]>(sparse), StringComparison.Ordinal);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 8 << 20);
    }

    [Fact]
    public void The_host_sets_how_much_a_conversion_reads()
    {
        var engine = new LuaEngine(new LuaEngineOptions { MaxConvertedEntries = 10 });
        Register(engine);
        var table = engine.CreateTable();
        for (var i = 1; i <= 9; i++)
        {
            table[i] = i;
        }

        Assert.Equal(9, LuaConvert<int[]>.TryFromLua(engine, new LuaValue(table), out var items) ? items.Length : 0);
        table[10] = 10;
        Assert.False(LuaConvert<int[]>.TryFromLua(engine, new LuaValue(table), out _));
    }

    [Fact]
    public void A_copy_that_would_not_fit_the_memory_limit_is_refused()
    {
        var lua = MemoryAttacks.Lua();
        Register(lua.Engine);
        lua.Engine.Globals[lua.Engine.CreateString("list")] = lua.Engine.CreateFunction("list", static (ref c) => c.Return(c.Argument<List<int?>>(0).Count));

        // Of 16 MB, the table takes 8, the strings 5, and the list would take 4.
        Assert.Equal($"false\t{MemoryAttacks.Refused}\n500000\n", lua.Run("""
            hold = {}
            for i = 1, 5e5 do hold[i] = i end
            other = { ('x'):rep(2.5e6), ('y'):rep(2.5e6) }
            print(pcall(list, hold))
            other = nil
            print(list(hold))
            """));
        MemoryAttacks.AssertUsable(lua);
    }

    [Fact]
    public void A_conversion_makes_no_more_than_the_memory_limit_in_all()
    {
        // 300 lists of 1,000 objects each, from a script that holds one of each table: no single one is too large.
        const string many = "local u, t = {}, {} for i = 1, 1000 do u[i] = {} end for i = 1, 300 do t[i] = { items = u } end return { items = t }";
        Assert.Equal(300, Run<Crate>(many).Items.Count);
        var limited = WithCrates(new LuaEngineOptions { MaxMemory = 16 << 20 });
        Assert.Contains("table too large to convert", Assert.Throws<LuaException>(() => Run<Crate>(limited, many)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Copies_of_the_other_keys_count_against_the_memory_limit()
    {
        const string many = "local u, t = {}, {} for i = 1, 1000 do u['k' .. i] = i end for i = 1, 300 do t[i] = u end return t";
        var free = WithCrates();
        free.Engine.RegisterMarshaler<List<LuaTable?>, LuaListMarshaler<LuaTable?, Others>>();
        Assert.Equal(1000, Run<List<LuaTable?>>(free, many)[299]!.Count());
        var limited = WithCrates(new LuaEngineOptions { MaxMemory = 16 << 20 });
        limited.Engine.RegisterMarshaler<List<LuaTable?>, LuaListMarshaler<LuaTable?, Others>>();
        Assert.Contains("table too large to convert", Assert.Throws<LuaException>(() => Run<List<LuaTable?>>(limited, many)).Message, StringComparison.Ordinal);
    }

    private readonly struct Others : ILuaMarshaler<LuaTable?>
    {
        public static string Expected => "a table";

        public static LuaValue ToLua(LuaEngine engine, LuaTable? value) => default;

        public static bool TryFromLua(ref LuaReading reading, LuaValue value, out LuaTable? result)
        {
            result = null;
            if (!reading.TryEnter(value, out var table) || !reading.TakeOthers(table, [], out result))
            {
                return false;
            }

            reading.Leave();
            return true;
        }
    }

    // Its million slots are empty, so no entry counts them.
    [Theory]
    [InlineData("items")]
    [InlineData("scores")]
    [InlineData("others")]
    public void Visiting_one_large_empty_table_many_times_is_refused(string how)
    {
        var lua = WithCrates();
        var engine = lua.Engine;
        engine.RegisterMarshaler<List<Dictionary<string, int>>, LuaListMarshaler<Dictionary<string, int>, LuaDictionaryMarshaler<string, int, LuaStringMarshaler, LuaValueMarshaler<int>>>>();
        engine.RegisterMarshaler<List<int[]>, LuaListMarshaler<int[], LuaArrayMarshaler<int, LuaValueMarshaler<int>>>>();
        engine.RegisterMarshaler<List<Strict>, LuaListMarshaler<Strict, Strict>>();
        const string source = "local e, t = {}, {} for i = 1, 1e6 do e[i] = 1 end for i = 1, 1e6 do e[i] = nil end for i = 1, 1000 do t[i] = e end return t";
        var error = Assert.Throws<LuaException>(() => how switch
        {
            "items" => Run<List<int[]>>(lua, source).Count,
            "scores" => Run<List<Dictionary<string, int>>>(lua, source).Count,
            _ => Run<List<Strict>>(lua, source).Count,
        });
        Assert.Contains("table too large to convert", error.Message, StringComparison.Ordinal);
    }

    private readonly struct Strict : ILuaMarshaler<Strict>
    {
        public static string Expected => "nothing";

        public static LuaValue ToLua(LuaEngine engine, Strict value) => default;

        public static bool TryFromLua(ref LuaReading reading, LuaValue value, out Strict result)
        {
            result = default;
            if (!reading.TryEnter(value, out var table) || !reading.RefuseOthers(table, []))
            {
                return false;
            }

            reading.Leave();
            return true;
        }
    }

    // .NET's hash of a long is its halves combined, so these all have the hash 0, and of a double nearly the same.
    [Fact]
    public void Keys_that_collide_in_NET_dont_in_a_dictionary()
    {
        var lua = WithCrates();
        lua.Engine.RegisterMarshaler<Dictionary<long, int>, LuaDictionaryMarshaler<long, int, LuaValueMarshaler<long>, LuaValueMarshaler<int>>>();
        lua.Engine.RegisterMarshaler<Dictionary<double, int>, LuaDictionaryMarshaler<double, int, LuaValueMarshaler<double>, LuaValueMarshaler<int>>>();
        const string source = "local t = {} for i = 1, 1000 do t[i * 2 ^ 32 + i] = i end return t";
        var longs = Run<Dictionary<long, int>>(lua, source);
        Assert.Equal(1000, longs[(1000L << 32) + 1000]);
        Assert.Single(longs.Keys.Select(k => k.GetHashCode()).Distinct());
        Assert.InRange(longs.Keys.Select(longs.Comparer.GetHashCode).Distinct().Count(), 990, 1000);
        var doubles = Run<Dictionary<double, int>>(lua, source);
        Assert.InRange(doubles.Keys.Select(doubles.Comparer.GetHashCode).Distinct().Count(), 990, 1000);
    }

    // Lua's own values hash as they do in tables, where the hash is fixed too (D-082).
    [Fact]
    public void Lua_values_as_keys_are_hashed_with_the_secret()
    {
        var lua = WithCrates();
        lua.Engine.RegisterMarshaler<Dictionary<LuaValue, int>, LuaDictionaryMarshaler<LuaValue, int, LuaValueMarshaler<LuaValue>, LuaValueMarshaler<int>>>();
        lua.Engine.RegisterMarshaler<Dictionary<LuaString, int>, LuaDictionaryMarshaler<LuaString, int, LuaValueMarshaler<LuaString>, LuaValueMarshaler<int>>>();
        const string source = "local t = {} for i = 1, 100 do t['k' .. i] = i end return t";
        var values = Run<Dictionary<LuaValue, int>>(lua, source);
        var strings = Run<Dictionary<LuaString, int>>(lua, source);
        var key = lua.Engine.CreateString("k100");
        Assert.Equal((100, 100), (values[key], strings[key]));
        Assert.Equal(strings.Comparer.GetHashCode(key), values.Comparer.GetHashCode(key));
        Assert.NotEqual(EqualityComparer<LuaString>.Default, strings.Comparer);
        Assert.NotEqual(EqualityComparer<LuaValue>.Default, values.Comparer);
    }

    [Fact]
    public void A_dictionary_finds_every_form_of_a_number()
    {
        var lua = WithCrates();
        lua.Engine.RegisterMarshaler<Dictionary<double, int>, LuaDictionaryMarshaler<double, int, LuaValueMarshaler<double>, LuaValueMarshaler<int>>>();
        lua.Engine.RegisterMarshaler<Dictionary<decimal, int>, LuaDictionaryMarshaler<decimal, int, LuaValueMarshaler<decimal>, LuaValueMarshaler<int>>>();
        const string source = "local t = {} for i = 0, 100 do t[i / 2] = i end return t";
        var doubles = Run<Dictionary<double, int>>(lua, source);
        Assert.Equal((0, 0, 3), (doubles[0.0], doubles[-0.0], doubles[1.5]));
        doubles[double.NaN] = 7;
        Assert.Equal(7, doubles[BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(double.NaN) + 1)]);
        var decimals = Run<Dictionary<decimal, int>>(lua, source);
        Assert.Equal((0, 0, 3, 100), (decimals[0m], decimals[-0.00m], decimals[1.500m], decimals[50.00m]));
    }

    [Fact]
    public void Objects_that_contain_themselves_are_an_exception()
    {
        var crate = new Crate();
        crate.Inner = crate;
        var error = Assert.Throws<InvalidOperationException>(() => LuaConvert<Crate>.ToLua(WithCrates().Engine, crate));
        Assert.Contains("Do they contain themselves?", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_registered_marshaler_replaces_no_built_in_conversion() =>
        Assert.Throws<ArgumentException>(() => new LuaEngine().RegisterMarshaler<string, LuaStringMarshaler>());
}
