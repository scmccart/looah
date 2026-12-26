using Looah.StdLib.Tests;

namespace Looah.Generators.Tests;

/// <summary>Scripts against the events and delegate parameters of EventSamples.cs (events, D-093).</summary>
public sealed class GeneratedEventTests : IDisposable
{
    private readonly Lua _lua;
    private readonly Beacon _beacon = new();
    private readonly List<string> _errors = [];

    public GeneratedEventTests() => _lua = Create();

    // Beacon.Tick is static, and other tests of this class must not see this one's handlers. They run one at a time.
    public void Dispose() => _lua.Engine.Dispose();

    private Lua Create(LuaEngineOptions? options = null)
    {
        var lua = new Lua(options);
        var engine = lua.Engine;
        lua.Set("b", engine.Binding<Beacon.LuaBinding>().ToLua(_beacon));
        lua.Set("Beacon", engine.Binding<Beacon.LuaBinding>().ClassObject);
        lua.Set("Clock", engine.Binding<ClockBinding>().ClassObject);
        return lua;
    }

    private void AssertGives(string expected, string expression) => _lua.AssertGives(expected, expression);

    private void AssertFails(string expected, string code) => _lua.AssertFails(expected, code);

    [Fact]
    public void A_function_is_called_until_it_is_removed()
    {
        _lua.Run("n = 0 function f(p) n = n + p end b:add_lit(f)");
        _beacon.Light(5);
        AssertGives("5", "n");
        _lua.Run("b:remove_lit(f)");
        _beacon.Light(5);
        AssertGives("5", "n");
        Assert.Equal(0, _beacon.Handlers);
    }

    [Fact]
    public void Added_twice_it_is_called_twice()
    {
        _lua.Run("n = 0 function f(p) n = n + p end b:add_lit(f) b:add_lit(f) b:remove_lit(print)");
        _beacon.Light(1);
        AssertGives("2", "n");
        _lua.Run("b:remove_lit(f)");
        _beacon.Light(1);
        AssertGives("3", "n");
    }

    [Fact]
    public void The_methods_give_nothing_and_are_all_there_is()
    {
        AssertGives("0", "select('#', b:add_lit(print))");
        AssertGives("0", "select('#', b:remove_lit(print))");
        AssertGives("nil\tnil", "b.lit, Beacon.add_lit");
        AssertGives("function\tfunction\tnil", "type(b.add_went), type(Beacon.add_tick), b.add_moved");
    }

    [Fact]
    public void A_result_goes_to_the_host()
    {
        _lua.Run("b:add_asked(function(x) return x * 2 end)");
        Assert.Equal(8, _beacon.Ask(4));
        _lua.Run("b:add_asked(function(x) return 'no' end)");
        var error = Assert.Throws<LuaException>(() => _beacon.Ask(4));
        Assert.StartsWith("result #1 of function <test:1> is ", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_sender_is_the_object_or_nil()
    {
        _lua.Run("b:add_went(function(s, e, ...) print(s == b, s and s.name, e.x, select('#', ...)) end)");
        _beacon.Move(_beacon, 1.5);
        _beacon.Move("another", 2);
        _beacon.Move(null, 3);
        Assert.Equal("true\tbeacon\t1.5\t0\nfalse\tnil\t2\t0\nfalse\tnil\t3\t0\n", _lua.Output);
        _lua.Run("b:add_closed(function(...) print(select('#', ...), (...) == b) end)");
        _beacon.Close(_beacon);
        Assert.EndsWith("\n1\ttrue\n", _lua.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Arguments_convert_as_results_do()
    {
        _lua.Run("b:add_mixed(function(s, t, o) print(s, #t, t[2], o and o.name) end)");
        _beacon.Mix("text", [7, 8], null);
        _beacon.Mix("text", [], _beacon);
        Assert.Equal("text\t2\t8\tnil\ntext\t0\tnil\tbeacon\n", _lua.Output);
    }

    [Fact]
    public void Static_events_are_on_the_class_object()
    {
        _lua.Run("function f(t) print(t) end Beacon.add_tick(f)");
        Beacon.RaiseTick(0.5);
        _lua.Run("Beacon.remove_tick(f) Beacon.add_tick(f)");
        Beacon.RaiseTick(1);
        Assert.Equal("0.5\n1\n", _lua.Output);
        _lua.Engine.Dispose();
        Assert.Equal(0, Beacon.TickHandlers);
    }

    [Fact]
    public void Events_of_a_class_the_host_does_not_own()
    {
        var clock = new Clock();
        _lua.Set("c", _lua.Engine.Binding<ClockBinding>().ToLua(clock));
        _lua.Run("function f(t) print('rang', t) end c:add_rang(f) function r() print('reset') end Clock.add_reset(r)");
        clock.Ring(3);
        Clock.RaiseReset();
        _lua.Run("c:remove_rang(f) Clock.remove_reset(r)");
        clock.Ring(4);
        Clock.RaiseReset();
        Assert.Equal("rang\t3\nreset\n", _lua.Output);
    }

    [Theory]
    [InlineData("b:add_lit()", "bad argument #1 to 'add_lit' (function expected, got no value)")]
    [InlineData("b:add_lit(nil)", "bad argument #1 to 'add_lit' (function expected, got nil)")]
    [InlineData("b:add_lit(setmetatable({}, { __call = print }))", "bad argument #1 to 'add_lit' (function expected, got table)")]
    [InlineData("b:remove_lit(1)", "bad argument #1 to 'remove_lit' (function expected, got number)")]
    [InlineData("Beacon.add_tick('x')", "bad argument #1 to 'add_tick' (function expected, got string)")]
    [InlineData("Beacon.count(1, 2)", "bad argument #2 to 'count' (function expected, got number)")]
    [InlineData("b:rename(1)", "bad argument #1 to 'rename' (function or nil expected, got number)")]
    [InlineData("Beacon.when(true)", "no overload of 'when' takes (boolean): expected (string) or (function)")]
    public void What_is_no_function_is_refused(string code, string expected) => AssertFails(expected, code);

    [Fact]
    public void Methods_take_functions()
    {
        AssertGives("3", "Beacon.count(7, function(x) return x % 2 == 0 end)");
        AssertGives("beacon!\tnone\tnone", "b:rename(function(o, old) return o == b and old .. '!' end), b:rename(function() end), b:rename()");
        AssertGives("action\tstring x", "Beacon.when(function() end), Beacon.when('x')");
        AssertGives("true\tfalse", "Beacon.same(print, print), Beacon.same(print, type)");
    }

    [Fact]
    public void An_error_goes_through_the_host_to_the_script()
    {
        AssertGives("false\tstop", "pcall(b.light, b, 1, b:add_lit(function() error('stop', 0) end))");
        AssertGives("false\tstop", "pcall(Beacon.when, function() error('stop', 0) end)");
        Assert.StartsWith(
            "false\tresult #1 of function <test:1> is the number 1 where ",
            _lua.Run("print(pcall(Beacon.count, 1, function() return 1 end))"), StringComparison.Ordinal);
    }

    [Fact]
    public void Or_to_the_hosts_handler_and_the_others_are_called()
    {
        var lua = Create(new() { HandlerError = e => _errors.Add(e.Message) });
        lua.Run("b:add_lit(function() error('stop', 0) end) b:add_lit(function(p) print(p) end) b:add_asked(function() return {} end)");
        _beacon.Light(3);
        Assert.Equal(0, _beacon.Ask(1));
        Assert.Equal("3\n", lua.Output);
        Assert.Equal("stop", _errors[0]);
        Assert.StartsWith("result #1 of", _errors[1], StringComparison.Ordinal);
    }

    // script-containment: twice as many calls at each level, and no instruction in any for a count hook.
    [Theory]
    [InlineData("pcall(b.fall, b)")]
    [InlineData("xpcall(error, function() b:fall() end)")]
    [InlineData("local function deep(n) if n == 0 then b:fall() else deep(n - 1) end end deep(180)", "stack overflow")]
    public void A_host_function_that_raises_its_own_event_ends_soon(string code, string expected = "")
    {
        var lua = Create(new() { MaxNesting = expected == "" ? 20 : 200, MaxCallDepth = 200, HandlerError = e => _errors.Add(e.Message) });
        lua.Run("b:add_fallen(b.fall) b:add_fallen(b.fall) " + code);
        Assert.InRange(_beacon.Falls, 2, 100);
        Assert.Equal(2, _errors.Count);
        Assert.All(_errors, e => Assert.EndsWith(expected, e, StringComparison.Ordinal));
        _errors.Clear();
        _beacon.Fall();
        Assert.Equal(2, _errors.Count);
    }

    // D-025: an error thrown again at each level would nest .NET's own work for it, which overflows the stack.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_error_passes_many_handlers_on_a_small_stack(bool reports)
    {
        var lua = Create(new() { HandlerError = reports ? e => _errors.Add(e.Message) : null });
        lua.Run("b:add_fallen(b.fall)");
        var thrown = TestThread.Run(() => Record.Exception(_beacon.Fall), maxStackSize: 256 * 1024);
        Assert.Equal(reports, thrown is null);
        Assert.Equal(reports ? 1 : 0, _errors.Count);
        Assert.InRange(_beacon.Falls, 20, 250);
    }

    [Fact]
    public void An_error_in_a_nested_handler_is_the_outer_ones()
    {
        var lua = Create(new() { HandlerError = e => _errors.Add(e.Message) });
        lua.Run("""
            b:add_fallen(function() error('inner', 0) end)
            b:add_lit(function(p) if p == 1 then print(pcall(b.fall, b)) else b:fall() end end)
            b:light(1)
            """);
        Assert.Equal("false\tinner\n", lua.Output);
        Assert.Empty(_errors);
        _beacon.Light(2);
        Assert.Equal(["inner"], _errors);
    }

    // script-containment: a mod at its memory limit must not make the host's own code fail.
    [Fact]
    public void As_does_an_argument_that_does_not_convert()
    {
        var lua = Create(new() { MaxMemory = 1 << 20, HandlerError = e => _errors.Add(e.Message) });
        lua.Set("mix", new LuaValue(lua.Engine.CreateFunction("mix", (ref c) =>
        {
            _beacon.Mix("", [], new Beacon());
            return c.Return(_errors.Count == 0);
        })));
        _lua.Run("n = 0 b:add_mixed(function() n = n + 1 end)");
        lua.Run("""
            local kept, n = {}, 0
            for i = 1, 20000 do kept[i] = false end
            b:add_mixed(function(_, _, other) n = n + 1 kept[n] = other end)
            mixed = 1
            while mix() do mixed = mixed + 1 end
            """);
        Assert.Equal(["not enough memory"], _errors);
        AssertGives(lua.Engine.Globals[lua.Engine.CreateString("mixed")].ToString(), "n");
    }

    // script-containment: the object of an error would lead from one mod's engine into another's.
    [Theory]
    [InlineData("pcall(raise)")]
    [InlineData("xpcall(raise, function(e) return e end)")]
    [InlineData("coroutine.resume(coroutine.create(raise))")]
    [InlineData("pcall(coroutine.wrap(raise))")]
    [InlineData("pcall(b.light, b, 1)")]
    [InlineData("coroutine.resume(coroutine.create(b.light), b, 1)")]
    [InlineData("pcall(function() for _ in raise do end end)")]
    [InlineData("pcall(function() return setmetatable({}, { __index = raise }).x end)")]
    [InlineData("pcall(string.gsub, 'x', 'x', raise)")]
    [InlineData("xpcall(error, raise)", false)]
    [InlineData("load(raise)", false)]
    public void An_error_object_does_not_reach_another_engine(string code, bool isText = true)
    {
        foreach (var value in (string[])["{}", "function() end", "newproxy()", "coroutine.create(print)"])
        {
            var other = Create();
            other.Run($"b:add_lit(function() error({value}) end)");
            var lua = Create();
            lua.Run($"function raise() b:light(1) end local ok, e = {code} print(type(e), e)");
            Assert.StartsWith(isText ? "string\t(error object is a " : "string\t", lua.Output, StringComparison.Ordinal);
            other.Engine.Dispose();
        }
    }

    [Fact]
    public void An_event_can_be_raised_and_changed_by_its_handlers()
    {
        _lua.Run("""
            function g() print('g') end
            function f(p)
                print(p)
                if p > 0 then b:light(p - 1) else b:remove_lit(f) b:add_lit(g) end
            end
            b:add_lit(f)
            b:light(2)
            b:light(9)
            """);
        Assert.Equal("2\n1\n0\ng\n", _lua.Output);
    }

    // As with any event of .NET's, a loop of its own handlers ends at the nesting limit.
    [Fact]
    public void A_handler_that_raises_its_event_without_end_gets_an_error()
    {
        _lua.Run("b:add_lit(function(p) b:light(p) end)");
        Assert.Throws<LuaException>(() => _beacon.Light(1));
        AssertGives("1", "1");
    }

    [Fact]
    public void A_handler_cannot_yield_through_the_host()
    {
        _lua.Run("b:add_lit(coroutine.yield) print(coroutine.resume(coroutine.create(function() b:light(1) end)))");
        Assert.Contains("attempt to yield across", _lua.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Another_engine_has_its_own_handlers()
    {
        var other = Create();
        other.Run("b:add_lit(print)");
        _lua.Run("b:add_lit(print) b:remove_lit(print) b:remove_lit(print)");
        _beacon.Light(1);
        Assert.Equal("1\n", other.Output);
        Assert.Equal("", _lua.Output);
        other.Engine.Dispose();
        Assert.Equal(0, _beacon.Handlers);
    }

    [Fact]
    public void A_reload_leaves_nothing_behind()
    {
        for (var i = 0; i < 3; i++)
        {
            var mod = Create();
            mod.Run("b:add_lit(function(p) print(p) end) b:keep(function() print('kept') end)");
            _beacon.Light(i);
            Assert.Equal(1, _beacon.Handlers);
            mod.Engine.Dispose();
            _beacon.RunKept();
            Assert.Equal(i + "\n", mod.Output);
        }

        Assert.Equal(0, _beacon.Handlers);
    }

    [Theory]
    [InlineData("while true do b:add_lit(print) end")]
    [InlineData("while true do local t = {} b:add_lit(function() return t end) end")]
    [InlineData("local s = ('x'):rep(1e5) while true do local t = s .. #tostring({}) .. tostring({}) b:add_lit(function() return t end) end")]
    public void Subscriptions_are_bounded(string source)
    {
        var lua = Create(new() { MaxMemory = 4 << 20 });
        Assert.Contains("not enough memory", Assert.Throws<LuaException>(() => lua.Run(source)).Message, StringComparison.Ordinal);
        _beacon.ClearLit();
        lua.Run("b:add_lit(print)");
        GC.Collect();
        Assert.InRange(lua.Engine.MeasureMemory(), 1, 2 << 20);
    }

    [Fact]
    public void What_a_method_does_not_keep_is_not_counted()
    {
        var lua = Create(new() { MaxMemory = 4 << 20 });
        lua.Run("for i = 1, 2e5 do Beacon.when(function() return i end) b:keep(function() return i end) end");
        GC.Collect();
        Assert.InRange(lua.Engine.MeasureMemory(), 1, 4 << 20);
    }

    [Fact]
    public void Raising_allocates_nothing()
    {
        _lua.Run("n = 0 b:add_lit(function(p) n = n + p end) b:add_asked(function(x) return x end) b:add_closed(function(s) n = n + 1 end)");
        Raise(_beacon);
        Raise(_beacon);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Raise(_beacon);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);

        static void Raise(Beacon beacon)
        {
            for (var i = 0; i < 1000; i++)
            {
                beacon.Light(i);
                beacon.Ask(i);
                beacon.Close(beacon);
            }
        }
    }
}
