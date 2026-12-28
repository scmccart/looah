using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using Looah.Interop;

namespace Looah.StdLib.Tests;

/// <summary>What views of the host's collections do, and what bounds them (collection-views, script-containment; D-088).</summary>
public sealed class CollectionViewTests
{
    private static Lua With<TList, T, TMarshaler>(TList list, LuaEngineOptions? options = null)
        where TList : class, IList<T>
        where TMarshaler : ILuaMarshaler<T>
    {
        var lua = new Lua(options);
        Set(lua, "v", LuaListViewMarshaler<TList, T, TMarshaler>.ToLua(lua.Engine, list));
        return lua;
    }

    private static Lua WithNumbers(IList<int> list) => With<IList<int>, int, LuaValueMarshaler<int>>(list);

    private static Lua WithStrings(IList<string> list, LuaEngineOptions? options = null) => With<IList<string>, string, LuaStringMarshaler>(list, options);

    private static Lua WithDictionary<TKey, TValue, TKeyMarshaler, TValueMarshaler>(IDictionary<TKey, TValue> dictionary, LuaEngineOptions? options = null)
        where TKey : notnull
        where TKeyMarshaler : ILuaMarshaler<TKey>
        where TValueMarshaler : ILuaMarshaler<TValue>
    {
        var lua = new Lua(options);
        Set(lua, "d", LuaDictionaryViewMarshaler<IDictionary<TKey, TValue>, TKey, TValue, TKeyMarshaler, TValueMarshaler>.ToLua(lua.Engine, dictionary));
        return lua;
    }

    private static Lua WithPrices(IDictionary<string, int> prices) => WithDictionary<string, int, LuaStringMarshaler, LuaValueMarshaler<int>>(prices);

    private static void Set(Lua lua, string name, LuaValue value) => lua.Engine.Globals[lua.Engine.CreateString(name)] = value;

    private static string Error(Lua lua, string source) => Assert.Throws<LuaException>(() => lua.Run(source)).Message;

    private static LuaEngineOptions Small => new() { MaxMemory = 8 << 20 };

    [Fact]
    public void A_list_is_live()
    {
        List<int> list = [1, 2, 3];
        var lua = WithNumbers(list);
        Assert.Equal("1\t3\tnil\tnil\tnil\tnil\t3\n", lua.Run("print(v[1], v[3], v[0], v[4], v[1.5], v.x, #v)"));
        lua.Run("v[2] = 20 v[#v + 1] = 4");
        Assert.Equal([1, 20, 3, 4], list);
        list.Add(5);
        Assert.Equal("5\t5\n", lua.Run("print(#v, v[5])"));
        Assert.Equal("1=1 2=20 3=3 4=4 5=5 1=1 2=20 3=3 4=4 5=5 \n", lua.Run("local s = '' for i, x in v:iter() do s = s .. i .. '=' .. x .. ' ' end for i, x in v() do s = s .. i .. '=' .. x .. ' ' end print(s)"));
    }

    [Fact]
    public void Insert_and_remove_are_as_the_table_librarys()
    {
        List<int> list = [1, 2, 3];
        var lua = WithNumbers(list);
        lua.Run("v:insert(4) v:insert(1, 0) v:insert(6, 5)");
        Assert.Equal([0, 1, 2, 3, 4, 5], list);
        Assert.Equal("5\t0\t0\n", lua.Run("print(v:remove(), v:remove(1), select('#', v:remove(9)))"));
        Assert.Equal([1, 2, 3, 4], list);
        lua.Run("while #v > 0 do v:remove() end assert(v:remove() == nil)");
        Assert.Empty(list);
    }

    [Theory]
    [InlineData("v[5] = 1", "test:1: [5] of list can't be assigned: only [1] to [4] can")]
    [InlineData("v[0] = 1", "test:1: [0] of list can't be assigned: only [1] to [4] can")]
    [InlineData("v[2] = 'x'", "test:1: [2] of list can't be a string: a whole number that fits int was expected")]
    [InlineData("v[2] = nil", "test:1: [2] of list can't be nil: a whole number that fits int was expected")]
    [InlineData("v.x = 1", "test:1: list has no member 'x'")]
    [InlineData("v.iter = 1", "test:1: 'iter' of list can't be assigned to")]
    [InlineData("v:insert(5, 1)", "test:1: bad argument #1 to 'insert' (position out of bounds)")]
    [InlineData("v:insert(1, 'x')", "test:1: bad argument #2 to 'insert' (whole number that fits int expected, got string)")]
    [InlineData("v:insert()", "test:1: wrong number of arguments to 'insert'")]
    [InlineData("v.insert({}, 1)", "test:1: bad argument #1 to 'insert' (list expected, got table)")]
    public void A_refused_change_changes_nothing(string source, string expected)
    {
        List<int> list = [1, 2, 3];
        Assert.Equal(expected, Error(WithNumbers(list), source));
        Assert.Equal([1, 2, 3], list);
    }

    [Fact]
    public void An_array_keeps_its_size()
    {
        int[] array = [1, 2];
        var lua = WithNumbers(array);
        lua.Run("v[2] = 5");
        Assert.Equal([1, 5], array);
        Assert.Equal("test:1: [3] of list can't be assigned: the list's size is fixed", Error(lua, "v[3] = 1"));
        Assert.Equal("test:1: the list's size is fixed", Error(lua, "v:insert(1)"));
        Assert.Equal("test:1: the list's size is fixed", Error(lua, "v:remove()"));
        Assert.Equal("false\n", WithNumbers(new ReadOnlyCollection<int>([1])).Run("print((pcall(function() v[1] = 2 end)))"));
    }

    [Fact]
    public void A_dictionary_is_live()
    {
        Dictionary<string, int> prices = new() { ["rope"] = 2, ["lamp"] = 5 };
        var lua = WithPrices(prices);
        Assert.Equal("2\tnil\tnil\t2\n", lua.Run("print(d.rope, d.tent, d[1], #d)"));
        lua.Run("d.rope = 3 d.lamp = nil d.gone = nil d.tent = 9");
        Assert.Equal(new() { ["rope"] = 3, ["tent"] = 9 }, prices);
        Assert.Equal("rope=3 tent=9 \n", lua.Run("local s = '' for k, x in d:iter() do s = s .. k .. '=' .. x .. ' ' end print(s)"));
        Assert.Equal("test:1: [1] of dictionary can't be assigned: each key must be a string", Error(lua, "d[1] = 1"));
        Assert.Equal("test:1: 'x' of dictionary can't be a string: a whole number that fits int was expected", Error(lua, "d.x = 'y'"));
    }

    // Short keys are looked up without a .NET string: both ways must decode them alike.
    [Fact]
    public void Every_string_key_is_found()
    {
        var keys = new[] { "", "é€😀", new string('k', 128), new string('k', 129), new string('é', 64), new string('é', 65), "a\0b" };
        var lua = WithPrices(keys.Select((k, i) => (k, i)).ToDictionary(p => p.k, p => p.i));
        Assert.All(keys, (k, i) => Assert.Equal(i, lua.Engine.Invoke<string, int>(lua.Compile("return d[...]"), k)));
        var ignoring = WithPrices(new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["Rope"] = 1 });
        Assert.Equal("1\n", ignoring.Run("print(d.rOPE)"));
        Assert.Equal("1\n", WithPrices(new SortedDictionary<string, int> { ["rope"] = 1 }).Run("print(d.rope)"));
    }

    [Fact]
    public void An_entry_named_iter_wins_and_a_call_still_iterates()
    {
        var lua = WithPrices(new Dictionary<string, int> { ["iter"] = 7 });
        Assert.Equal("7\niter\t7\n", lua.Run("print(d.iter) for k, x in d() do print(k, x) end"));
    }

    [Fact]
    public void Entries_can_change_and_go_during_a_loop_but_not_come()
    {
        Dictionary<string, int> prices = new() { ["a"] = 1, ["b"] = 2, ["c"] = 3 };
        var lua = WithPrices(prices);
        lua.Run("for k, x in d() do if x == 2 then d[k] = nil else d[k] = x * 10 end end");
        Assert.Equal(new() { ["a"] = 10, ["c"] = 30 }, prices);
        Assert.Equal("false\n", lua.Run("print((pcall(function() for k in d() do d[k .. k] = 1 end end)))"));
    }

    [Fact]
    public void A_collection_is_one_value_however_it_is_declared()
    {
        List<string> list = ["a"];
        var lua = WithStrings(list);
        Set(lua, "w", LuaListViewMarshaler<List<string>, string, LuaStringMarshaler>.ToLua(lua.Engine, list));
        Set(lua, "r", LuaReadOnlyListViewMarshaler<IReadOnlyList<string>, string, LuaStringMarshaler>.ToLua(lua.Engine, list));
        Assert.Equal("true\tfalse\tlist\tread-only list\n", lua.Run("print(rawequal(v, w), r == v, getmetatable(v), getmetatable(r))"));
    }

    [Fact]
    public void A_views_function_works_only_on_such_views()
    {
        var lua = WithStrings(["a"]);
        Set(lua, "r", LuaReadOnlyListViewMarshaler<IReadOnlyList<string>, string, LuaStringMarshaler>.ToLua(lua.Engine, ["b"]));
        Assert.Contains("list expected, got userdata", Error(lua, "v.insert(r, 'x')"), StringComparison.Ordinal);
        Assert.Contains("list expected, got nil", Error(lua, "local f = v:iter() f(nil, 0)"), StringComparison.Ordinal);
        Assert.Equal("nil\tnil\n", lua.Run("local f = v:iter() print(f(v, -5), f(v, 2147483647))"));
    }

    [Fact]
    public void Using_a_view_allocates_nothing()
    {
        var lua = WithNumbers([1, 2, 3]);
        Set(lua, "d", LuaDictionaryViewMarshaler<Dictionary<string, int>, string, int, LuaStringMarshaler, LuaValueMarshaler<int>>.ToLua(lua.Engine, new() { ["rope"] = 1 }));
        lua.AssertWarmLoopAllocatesNothing("""
            return function()
              local s = 0
              for n = 1, 100 do
                v[2] = v[1] + #v
                for i, x in v:iter() do s = s + x end
                d.rope = d.rope + 1
                s = s + (d.none or 0)
              end
            end
            """);
    }

    [Theory]
    [InlineData("local i = 0 while true do i = i + 1 v[i] = 'x' end")]
    [InlineData("while true do v:insert(1, 'x') if #v > 1000 then v:insert(('y'):rep(1e5)) end end")]
    [InlineData("local s = ('y'):rep(1e5) while true do v[#v + 1] = s end")]
    [InlineData("local s = ('y'):rep(1e5) for i = 1, 1000 do v[i] = '' end for i = 1, 1000 do v[i] = s end")]
    public void What_scripts_add_to_a_list_counts(string source)
    {
        List<string> list = [];
        var lua = WithStrings(list, Small);
        Assert.Equal("not enough memory", Error(lua, source));
        Assert.InRange(list.Sum(s => 24 + (2L * s.Length)), 1 << 20, 9 << 20);
        list.Clear();
        lua.Run("for i = 1, 1000 do v[i] = 'z' end");
        Assert.Equal(1000, list.Count);
    }

    [Fact]
    public void What_scripts_add_to_a_dictionary_counts()
    {
        Dictionary<int, string> dictionary = [];
        var lua = WithDictionary<int, string, LuaValueMarshaler<int>, LuaStringMarshaler>(dictionary, Small);
        Assert.Equal("not enough memory", Error(lua, "local i = 0 while true do i = i + 1 d[i] = 'x' end"));
        Assert.InRange(dictionary.Count, 10_000, 200_000);
        dictionary.Clear();
        lua.Run("local s = ('y'):rep(1000) for i = 1, 50000 do d[i] = s d[1] = s if i > 1 then d[i] = nil end end");
        Assert.Single(dictionary);
    }

    [Fact]
    public void Lua_values_a_list_holds_count()
    {
        List<LuaTable> list = [];
        var lua = With<IList<LuaTable>, LuaTable, LuaValueMarshaler<LuaTable>>(list, Small);
        Assert.Equal("not enough memory", Error(lua, "while true do v[#v + 1] = { 1, 2, 3, 4 } end"));
        list.Clear();
        lua.Run("v[1] = {}");
        Assert.Equal("not enough memory", Error(lua, "local t = v[1] v[1] = {} v[1] = t t = nil for i = 1, 1e9 do v[1][i] = i end"));
    }

    // Many times the budget in all, of which there is never much.
    [Fact]
    public void Churn_does_not_count()
    {
        List<string> queue = [];
        var lua = WithStrings(queue, Small);
        var fill = lua.Compile("local s = ('y'):rep(1000) for i = 1, 1000 do v[#v + 1] = s end");
        for (var i = 0; i < 50; i++)
        {
            lua.Engine.Call(fill);
            queue.Clear();
        }

        lua.Run("local s = ('y'):rep(1000) for i = 1, 50000 do v[1] = s v:insert(s) v:remove() end");

        List<List<string>> nested = [[], [], []];
        lua = With<IList<List<string>>, List<string>, LuaListMarshaler<string, LuaStringMarshaler>>(nested, Small);
        lua.Run("local s = ('y'):rep(1000) for i = 1, 50000 do v[i % 3 + 1] = { s, s } end");
        Assert.All(nested, l => Assert.Equal(2, l.Count));
    }

    // The engine has .NET collect them, as they would be refused otherwise.
    [Fact]
    public void A_collection_the_host_drops_no_longer_counts()
    {
        var lua = new Lua(Small);
        var fill = lua.Compile("local v = ... for i = 1, 20 do v[i] = ('y'):rep(1e5) end");
        for (var i = 0; i < 40; i++)
        {
            Fill(lua, fill);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Fill(Lua lua, LuaFunction fill) =>
            lua.Engine.Call(fill, LuaListViewMarshaler<List<string>, string, LuaStringMarshaler>.ToLua(lua.Engine, []));
    }

    [Fact]
    public void A_dictionary_made_for_scripts_hashes_numbers_with_a_secret()
    {
        var lua = new Lua();
        lua.Engine.RegisterMarshaler<IDictionary<int, int>, LuaDictionaryViewMarshaler<IDictionary<int, int>, int, int, LuaValueMarshaler<int>, LuaValueMarshaler<int>>>();
        var made = Assert.IsType<Dictionary<int, int>>(lua.Engine.Invoke<IDictionary<int, int>>(lua.Compile("return { 1 }")));
        Assert.Same(LuaMarshal.KeyComparer<int>(), made.Comparer);
        Assert.NotEqual(EqualityComparer<int>.Default, made.Comparer);
        Assert.Same(EqualityComparer<string>.Default, LuaMarshal.KeyComparer<string>());
    }
}
