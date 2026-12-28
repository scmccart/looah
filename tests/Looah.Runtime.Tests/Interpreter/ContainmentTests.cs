namespace Looah.Runtime.Tests.Interpreter;

/// <summary>
/// Script containment (script-containment, engine R4): runaway scripts get Lua errors, on a small .NET stack, and the
/// engine stays usable.
/// </summary>
public sealed class ContainmentTests
{
    private const int SmallStack = 256 * 1024;

    // Runs the test body on a thread with a 256 KB stack, as a game's worker thread might have.
    private static void OnSmallStack(Action body) => TestThread.Run(
        () =>
        {
            body();
            return 0;
        },
        SmallStack);

    [Fact]
    public void Unbounded_recursion_is_a_stack_overflow_error() => OnSmallStack(() =>
    {
        var engine = TestLua.Engine();
        Assert.Equal(
            "false\ttest:1: stack overflow",
            engine.Eval("local function f() return 1 + f() end return pcall(f)"));
        Assert.Equal("ok", engine.Eval("return 'ok'"));
        Assert.Equal("false\ttest:1: stack overflow", engine.Eval("local function f() return 1 + f() end return pcall(f)"));
    });

    [Fact]
    public void Uncaught_stack_overflow_reaches_the_host_and_the_engine_recovers() => OnSmallStack(() =>
    {
        var engine = TestLua.Engine();
        var e = Assert.Throws<LuaException>(() => engine.RunAll("local function f() return 1 + f() end f()"));
        Assert.Equal("test:1: stack overflow", e.Message);
        Assert.Contains("...", e.LuaTraceback);
        Assert.Equal("3", engine.Eval("return 1 + 2"));
    });

    [Fact]
    public void Deep_finite_recursion_completes() => OnSmallStack(() =>
    {
        var engine = TestLua.Engine();
        Assert.Equal(
            "150000",
            engine.Eval("local function f(n) if n == 0 then return 0 end return 1 + f(n - 1) end return f(150000)"));
    });

    // Naming the variable follows a jump for each term. The message is PUC-Rio's, which has no name for it either.
    [Fact]
    public void An_error_after_a_long_chain_of_nil_tests_is_an_ordinary_one() => OnSmallStack(() =>
    {
        var chain = string.Concat(Enumerable.Repeat("g == nil and ", 30_000));
        var e = Assert.Throws<LuaException>(() => TestLua.Engine().RunAll("return (" + chain + "g).x"));
        Assert.Equal("test:1: attempt to index a nil value", e.Message);
    });

    [Fact]
    public void Recursion_through_index_is_a_stack_overflow_error() => OnSmallStack(() =>
    {
        // PUC-Rio says "C stack overflow" here, since its metamethods recurse in C; looah runs them as frames (D2).
        var engine = TestLua.Engine();
        var r = engine.Eval("""
            local t = setmetatable({}, {})
            getmetatable(t).__index = function(t, k) return t[k] end
            return pcall(function() return t.x end)
            """);
        Assert.Equal("false\ttest:2: stack overflow", r);
        Assert.Equal("ok", engine.Eval("return 'ok'"));
    });

    [Fact]
    public void Mutual_recursion_between_NET_and_Lua_is_a_C_stack_overflow() => OnSmallStack(() =>
    {
        var engine = TestLua.Engine();
        engine.Globals[engine.CreateString("host")] = engine.CreateFunction("host", static (ref LuaCallContext c) =>
        {
            Span<LuaValue> results = new LuaValue[1];
            c.Call(c[0], [c[0]], results);
            return 0;
        });
        var r = engine.Eval("local function f(self) host(self) end return pcall(f, f)");
        // No position, as PUC-Rio: the error is raised while a .NET function is running (checked with string.gsub).
        Assert.Equal("false\tC stack overflow", r);
        Assert.Equal("ok", engine.Eval("return 'ok'"));
    });

    [Fact]
    public void Recursion_in_an_error_handler_is_error_in_error_handling() => OnSmallStack(() =>
    {
        var engine = TestLua.Engine();
        Assert.Equal(
            "false\terror in error handling",
            engine.Eval("local function h(m) return h(m) + 1 end return xpcall(error, h)"));
        Assert.Equal("false\terror in error handling", engine.Eval("return xpcall(function() local function f() return 1 + f() end f() end, function(m) error('again') end)"));
        Assert.Equal("ok", engine.Eval("return 'ok'"));
    });

    [Fact]
    public void A_handler_runs_after_a_stack_overflow() => OnSmallStack(() =>
    {
        var engine = TestLua.Engine();
        Assert.Equal(
            "false\thandled: test:1: stack overflow",
            engine.Eval("local function f() return 1 + f() end return xpcall(f, function(m) return 'handled: ' .. m end)"));
    });

    [Fact]
    public void A_huge_argument_list_is_a_stack_overflow_without_allocating_it()
    {
        var engine = TestLua.Engine();
        // A host function asking for 100 million result slots, as unpack of a huge range would.
        engine.Globals[engine.CreateString("hugeunpack")] = engine.CreateFunction("hugeunpack", static (ref LuaCallContext c) =>
        {
            c.ReturnSlots(100_000_000);
            return 100_000_000;
        });
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal("false\ttest:1: stack overflow", engine.Eval("return pcall(function() return select('#', hugeunpack()) end)"));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 1024 * 1024);
    }

    [Fact]
    public void The_call_depth_limit_is_the_hosts()
    {
        var engine = TestLua.Engine(new LuaEngineOptions { MaxCallDepth = 100 });
        Assert.Equal("false\ttest:1: stack overflow", engine.Eval("local function f(n) if n == 0 then return 0 end return 1 + f(n - 1) end return pcall(f, 200)"));
        Assert.Equal("true\t50", engine.Eval("local function f(n) if n == 0 then return 0 end return 1 + f(n - 1) end return pcall(f, 50)"));
    }

    [Fact]
    public void Nothing_a_script_can_reach_exposes_the_engine_or_its_limits()
    {
        var engine = TestLua.Engine();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<LuaValue>();
        pending.Push(engine.Globals);
        foreach (var type in Enum.GetValues<LuaType>())
        {
            if (engine.GetTypeMetatable(type) is { } mt)
            {
                pending.Push(mt);
            }
        }

        while (pending.Count > 0)
        {
            var v = pending.Pop();
            if (v.AsObject() is not { } o || !seen.Add(o))
            {
                continue;
            }

            if (v.TryGetUserdata(out var u))
            {
                Assert.IsNotType<LuaEngine>(u.Value);
                Assert.IsNotType<LuaEngineOptions>(u.Value);
            }

            if (v.TryGetTable(out var table))
            {
                foreach (var (key, value) in table)
                {
                    pending.Push(key);
                    pending.Push(value);
                }

                if (table.Metatable is { } meta)
                {
                    pending.Push(meta);
                }
            }
        }

        Assert.NotEmpty(seen);
    }
}
