using Looah.StdLib.Tests;

namespace Looah.Generators.Tests;

/// <summary>Scripts against overloads and the kinds of parameter in MethodSamples.cs (generated-bindings, D-091).</summary>
public sealed class GeneratedMethodTests
{
    private readonly Lua _lua = new();
    private readonly Tool _tool;

    public GeneratedMethodTests()
    {
        _tool = new Tool { Engine = _lua.Engine };
        _lua.Set("t", _lua.Engine.Binding<Tool.LuaBinding>().ToLua(_tool));
        _lua.Set("p", _lua.Engine.Binding<PowerTool.LuaBinding>().ToLua(new PowerTool()));
        _lua.Set("g", _lua.Engine.Binding<FineGaugeBinding>().ToLua(new FineGauge()));
        _lua.Set("q", _lua.Engine.Binding<QuietTool.LuaBinding>().ToLua(new QuietTool()));
        _lua.Set("u", new LuaValue(_lua.Engine.CreateUserdata(new object())));
    }

    private void AssertGives(string expected, string expression) => Assert.Equal(expected + "\n", _lua.Run($"print({expression})"));

    private void AssertFails(string expected, string call) =>
        Assert.Equal("test:1: " + expected + "\n", _lua.Run($"print(select(2, pcall(function() {call} end)))"));

    [Theory]
    [InlineData("1", "int")]
    [InlineData("-2^31", "int")]
    [InlineData("2^31", "long")]
    [InlineData("1.5", "double")]
    [InlineData("1/0", "double")]
    [InlineData("'x'", "char")]
    [InlineData("'xy'", "string")]
    [InlineData("''", "string")]
    [InlineData("true", "bool")]
    [InlineData("{1, 2}", "list 2")]
    [InlineData("{}", "list 0")]
    [InlineData("{a = 1}", "dictionary 1")]
    [InlineData("{a = 'x'}", "table")]
    [InlineData("{1, 'x'}", "table")]
    [InlineData("t", "tool")]
    [InlineData("p", "power tool")]
    [InlineData("u", "userdata")]
    [InlineData("print", "function")]
    [InlineData("coroutine.create(print)", "value thread")]
    [InlineData("nil", "value nil")]
    [InlineData("", "value nil")]
    public void The_narrowest_overload_is_called(string argument, string expected) => AssertGives(expected, $"t:kind({argument})");

    [Fact]
    public void The_number_of_arguments_picks_an_overload()
    {
        AssertGives("a\ta\ta x2\ta True", "t:add('a'), t:add('a', nil, nil), t:add('a', 2), t:add('a', true)");
        AssertGives("a+b+0\ta+b+0\ta+b+2\t6", "t:add('a', 'b'), t:add('a', 'b', nil), t:add('a', 'b', 'c', 'd'), t:add({1, 2, 3})");
    }

    [Theory]
    [InlineData("t:pick(true)", "no overload of 'pick' takes (boolean): expected (integer) or (string)")]
    [InlineData("t:pick()", "no overload of 'pick' takes (): expected (integer) or (string)")]
    [InlineData("t:pick(1, 2)", "no overload of 'pick' takes (number, number): expected (integer) or (string)")]
    [InlineData("t:pick(1.5)", "no overload of 'pick' takes (number): expected (integer) or (string)")]
    [InlineData("t:pick(1, 2, 3, 4, 5, 6, 7, 8, 9, 10)", "no overload of 'pick' takes (number, number, number, number, number, number, number, number, ...): expected (integer) or (string)")]
    [InlineData("t:add('a', {})", "no overload of 'add' takes (string, table): expected (string), (string, boolean), (string, integer), (string, string [, string ...]) or (list)")]
    [InlineData("t:add('a', 'b', 3)", "no overload of 'add' takes (string, string, number): expected (string), (string, boolean), (string, integer), (string, string [, string ...]) or (list)")]
    [InlineData("q:take(1, 'x')", "no overload of 'take' takes (number, string): expected (boolean), (integer), (integer, boolean), (integer, integer), (number), (list) or (QuietTool)")]
    [InlineData("q:swap(1, 'x', 3)", "bad argument #2 to 'swap' (number expected, got string)")]
    [InlineData("t.pick(1, 2)", "bad argument #1 to 'pick' (Tool expected, got number)")]
    [InlineData("local x = t * 'x'", "no overload of '__mul' takes (userdata, string): expected (number, Tool), (Tool, number) or (Tool, Tool)")]
    [InlineData("local x = t * nil", "no overload of '__mul' takes (userdata, nil): expected (number, Tool), (Tool, number) or (Tool, Tool)")]
    [InlineData("t(1)", "bad argument #2 to 't' (string expected, got number)")]
    [InlineData("t:sum(1, 2, 'x')", "bad argument #3 to 'sum' (number expected, got string)")]
    [InlineData("t:join('-', 'a', {})", "bad argument #3 to 'join' (string or nil expected, got table)")]
    [InlineData("t:scale({1, 'x'}, 2)", "bad argument #1 to 'scale' ('[2]' is a string: a number was expected)")]
    [InlineData("t:scale(1, 2)", "bad argument #1 to 'scale' (list expected, got number)")]
    [InlineData("t:scale({a = 1}, 2)", "bad argument #1 to 'scale' (table without an entry [1] is not a list)")]
    [InlineData("t:fill('x')", "bad argument #1 to 'fill' (number expected, got string)")]
    [InlineData("t:try_get()", "bad argument #1 to 'try_get' (string expected, got no value)")]
    public void What_fits_no_method_is_an_error(string call, string expected) => AssertFails(expected, call);

    [Fact]
    public void Nil_or_nothing_gives_an_optional_parameter_its_default()
    {
        AssertGives("2.5 l Right True\t1 l Right True\t2.5 g Left False", "t:fill(), t:fill(1), t:fill(nil, 'g', 0, t)");
        AssertGives("-1 NaN 18446744073709551615 1.5 ' 0 \" 0 0 0", "t:defaults()");
        AssertGives("7 NaN 18446744073709551615 1.5 ' 0 x 2 3 1", "t:defaults(7, nil, nil, nil, nil, nil, 'x', 'ab', 'abc', {5})");
    }

    [Fact]
    public void Out_and_ref_parameters_are_further_results()
    {
        AssertGives("true\t3\tabc", "t:try_get('abc')");
        AssertGives("false\t1\tnil", "t:try_get('a')");
        AssertGives("7\tnew", "t:advance(5, 2)");
        AssertGives("7\tnil", "t:advance(5, 2, 'old')");
    }

    [Fact]
    public void Params_take_the_rest_of_the_arguments()
    {
        AssertGives("0\t6\t0\t3", "t:sum(), t:sum(1, 2, 3), t:sum(nil), t:sum(3, nil, nil)");
        AssertGives("\ta\ta--c", "t:join('-'), t:join('-', 'a'), t:join('-', 'a', nil, 'c')");
        _lua.Run("t:keep('a', 'b')");
        Assert.Equal(["a", "b"], _tool.Kept ?? []);
        _lua.Run("t:sum(unpack({}, 1, 0)) local many = {} for i = 1, 5000 do many[i] = 1 end t:sum(unpack(many)) t:join('', unpack(many, 1, 0))");
        Assert.Equal(5000, _tool.Total);
    }

    [Fact]
    public void Spans_take_lists_and_strings()
    {
        AssertGives("0\t6", "t:add({}), t:add({1, 2, 3})");
        AssertGives("203", "t:measure('\u00e9x', '\u00e9x')");
        AssertGives("abc", "t:tags({'[a]', '[b]'}, '[c]')");
        _lua.Run("big = {} for i = 1, 20000 do big[i] = 1 end");
        AssertGives("20000\t20000\t2", "t:add(big), t:scale(big, 2), big[20000]");
    }

    [Fact]
    public void What_a_method_writes_to_a_span_is_stored_when_it_returns()
    {
        AssertGives("3\t2\t4\t6", "(function() local v = {1, 2, 3} return t:scale(v, 2), unpack(v) end)()");
        AssertGives("false\t1\t2", "(function() local w = {1, 2} return (pcall(t.scale, t, w, 0)), unpack(w) end)()");
    }

    [Fact]
    public void A_buffer_is_its_calls_own_when_calls_nest()
    {
        AssertGives("2\t12\t23", """
            (function()
                local v = {1, 2}
                return t:each(v, function(x) local w = {10, 20} t:each(w, function(y) return y + x end) return x + (x == 1 and w[1] or w[2]) end), v[1], v[2] + -1
            end)()
            """.ReplaceLineEndings(" "));
        AssertGives("false\t1", "(function() local v = {1} return (pcall(t.each, t, v, error)), v[1] end)()");
    }

    [Fact]
    public void Operators_have_overloads()
    {
        AssertGives("tool*number\tnumber*tool\ttool*tool\ttool*tool", "t * 2, 2 * t, t * t, p * t");
        AssertGives("run\trun fast\t4", "t(), t('fast')");
    }

    [Fact]
    public void The_marked_method_is_called_and_not_one_CSharp_prefers()
    {
        AssertGives("override\toverride", "t:use(1), t:guard(1)");
        AssertGives("gauge", "g:name()");
    }

    [Fact]
    public void An_included_method_has_its_overloads()
    {
        AssertGives("fine int\tbase string\tfine bool", "g:read(1), g:read('x'), g:read_all(true)");
        AssertGives("reset\treset to", "g:reset(), g:reset(1)");
    }

    [Theory]
    [InlineData("return function() for i = 1, 100 do q:take(i) q:take(i + 0.5) q:take(true) q:take(q) q:take(i, i) end end")]
    [InlineData("local v = {} for i = 1, 100 do v[i] = i end return function() for i = 1, 100 do q:take(v) q:double(v) q:double(v, 0.5) end end")]
    [InlineData("local v = {1, 2} return function() for i = 1, 100 do q:choose(v) end end")]
    [InlineData("return function() for i = 1, 100 do local a, b = q:split(i) q:split() q:sum(1, 2, i) end end")]
    public void Warm_calls_allocate_nothing(string source) => _lua.AssertWarmLoopAllocatesNothing(source);

    [Theory]
    [InlineData("local s = ('x'):rep(1e6) for i = 1, 100 do t:keep(s, s, s) end")]
    [InlineData("local s = ('x'):rep(1e5) local n = {s, s, s, s, s} for i = 1, 100 do t:keep_list(n) end")]
    [InlineData("local s = ('x'):rep(1e5) for i = 1, 100 do t:keep_rest(s, s, s, s, s) end")]
    public void What_a_script_gives_through_them_counts(string source)
    {
        var lua = new Lua(new LuaEngineOptions { MaxMemory = 8 << 20 });
        lua.Set("t", lua.Engine.Binding<Hoarder.LuaBinding>().ToLua(new Hoarder()));
        Assert.Contains("not enough memory", Assert.Throws<LuaException>(() => lua.Run(source)).Message, StringComparison.Ordinal);
    }

    // Each call holds its copy while the script makes the next from within it.
    [Theory]
    [InlineData("numbers", "local v = {} for i = 1, 5e4 do v[i] = i end")]
    [InlineData("texts", "local v = {} for i = 1, 8000 do v[i] = ('x'):rep(100) .. i end")]
    [InlineData("texts", "local v = t.names for i = 1, 8000 do v:insert(('x'):rep(100) .. i) end")]
    public void What_nested_calls_hold_counts(string method, string setup)
    {
        var lua = new Lua(new LuaEngineOptions { MaxMemory = 8 << 20 });
        var hoarder = new Hoarder { Engine = lua.Engine };
        lua.Set("t", lua.Engine.Binding<Hoarder.LuaBinding>().ToLua(hoarder));
        var error = Assert.Throws<LuaException>(() => lua.Run($"{setup} local depth = 0 local function go() depth = depth + 1 if depth < 150 then t:{method}(v, go) end end go()"));
        Assert.Contains("not enough memory", error.Message, StringComparison.Ordinal);
        Assert.InRange(hoarder.Deepest, 1, 40);
    }

    [Fact]
    public void Views_and_shapes_are_tried_in_the_order_of_what_they_take()
    {
        AssertGives("list\tdictionary\tview", "t:sort_of({1, 2}), t:sort_of({a = 1}), t:sort_of({a = 'x'})");
        AssertFails("no overload of 'only' takes (number): expected (Pocket) or (list)", "t:only(1)");
    }
}
