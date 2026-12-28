namespace Looah.Runtime.Tests.Interpreter;

/// <summary>The host API (host-engine-api): loading, calling, host functions, isolation and checked mode.</summary>
public sealed class EngineTests
{
    [Fact]
    public void Engines_are_isolated()
    {
        var a = TestLua.Engine();
        var b = TestLua.Engine();
        a.SetTypeMetatable(LuaType.String, a.CreateTable());
        a.RunAll("shared = 1");
        Assert.True(a.RunAll("return shared")[0] == 1);
        Assert.True(b.RunAll("return shared")[0].IsNil);
        Assert.Null(b.GetTypeMetatable(LuaType.String));
    }

    [Fact]
    public void A_syntax_error_is_a_result_not_an_exception()
    {
        var result = new LuaEngine().Load("x = = 1", "=mod");
        var rejected = Assert.IsType<LuaLoadResult.Rejected>(result);
        Assert.Equal("mod:1: unexpected symbol near '='", rejected.Message);
        Assert.Equal(1, rejected.Line);
        Assert.Equal("=mod", rejected.ChunkName);
    }

    [Fact]
    public void Precompiled_code_is_refused()
    {
        var result = new LuaEngine().Load("\u001bLua\u0051\0"u8.ToArray(), "=bin");
        var rejected = Assert.IsType<LuaLoadResult.Rejected>(result);
        Assert.Equal("bin: attempt to load a binary chunk", rejected.Message);
    }

    [Fact]
    public void A_host_loads_a_chunk_in_pieces()
    {
        var engine = new LuaEngine(new LuaEngineOptions { CheckedMode = true });
        var buffer = new byte[4];
        var source = new MemoryStream("return x + 1"u8.ToArray());
        LuaSourceReader reader = () => buffer.AsSpan(0, source.Read(buffer));
        var env = engine.CreateTable();
        env[engine.CreateString("x")] = 41;
        var loaded = Assert.IsType<LuaLoadResult.Loaded>(engine.Load(reader, "=pieces", env));
        Assert.True(engine.Call(loaded.Function) == 42);

        source = new MemoryStream("x = = 1 and more"u8.ToArray());
        var rejected = Assert.IsType<LuaLoadResult.Rejected>(engine.Load(reader, "=pieces"));
        Assert.Equal("pieces:1: unexpected symbol near '='", rejected.Message);
        Assert.Equal(8, source.Position); // it stopped there

        source = new MemoryStream("\u001bLua and more"u8.ToArray());
        rejected = Assert.IsType<LuaLoadResult.Rejected>(engine.Load(reader, "=pieces"));
        Assert.Equal("pieces: attempt to load a binary chunk", rejected.Message);
        Assert.Equal(4, source.Position);

        var thrown = new InvalidOperationException();
        Assert.Same(thrown, Assert.Throws<InvalidOperationException>(() => engine.Load(() => throw thrown, "=pieces")));
        Assert.Throws<ArgumentNullException>(() => engine.Load((LuaSourceReader)null!, "=pieces"));
    }

    // CaughtValue: a .NET function that catches a Lua error to return it, under pcall, xpcall and neither.
    [Fact]
    public void A_caught_error_has_been_through_the_handler_around_it_once()
    {
        var output = new System.Text.StringBuilder();
        var engine = TestLua.Engine(output);
        engine.Globals[engine.CreateString("catch")] = engine.CreateFunction("catch", static (ref LuaCallContext c) =>
        {
            try
            {
                return c.Return(c.Engine.Call(c[0]));
            }
            catch (LuaException e)
            {
                return c.Return(c.CaughtValue(e));
            }
        });
        engine.Globals[engine.CreateString("raise")] =
            engine.CreateFunction("raise", static (ref LuaCallContext c) => throw new LuaException(c.Engine.CreateString("host")));
        engine.RunAll("""
            local runs = 0
            local function handler(m) runs = runs + 1 return "handled " .. m end
            local function fail() raise() end
            print(catch(fail), catch(raise))
            print(pcall(catch, fail))
            print(xpcall(function() return catch(fail) end, handler))
            print(xpcall(function() return catch(raise) end, handler))
            print(xpcall(function() return catch(function() return catch(fail) end) end, handler))
            print(xpcall(function() local ok, m = pcall(catch, fail) return m end, handler))
            print(runs)
            """);
        Assert.Equal(
            "host\thost\ntrue\thost\ntrue\thandled host\ntrue\thandled host\ntrue\thandled host\ntrue\thost\n3\n",
            output.ToString());
    }

    [Fact]
    public void A_chunk_runs_in_the_environment_it_was_loaded_with()
    {
        var engine = TestLua.Engine();
        var env = engine.CreateTable();
        var loaded = (LuaLoadResult.Loaded)engine.Load("x = 5 return y", "=env", env);
        env[engine.CreateString("y")] = 7;
        Assert.True(engine.Call(loaded.Function) == 7);
        Assert.True(env[engine.CreateString("x")] == 5);
        Assert.True(engine.Globals[engine.CreateString("x")].IsNil);
    }

    [Fact]
    public void Closures_inherit_the_environment_of_the_function_that_made_them()
    {
        var engine = TestLua.Engine();
        var env = engine.CreateTable();
        env[engine.CreateString("v")] = engine.CreateString("inner");
        var loaded = (LuaLoadResult.Loaded)engine.Load("return function() return v end", "=env", env);
        var inner = engine.Call(loaded.Function);
        Assert.Equal("inner", TestLua.Show(engine.Call(inner)));
    }

    [Fact]
    public void Calls_report_every_result_and_fill_what_fits()
    {
        var engine = TestLua.Engine();
        var f = engine.RunAll("return function() return 1, 2, 3, 4, 5 end")[0];
        var results = new LuaValue[2];
        Assert.Equal(5, engine.Call(f, [], results));
        Assert.True(results[0] == 1 && results[1] == 2);
        Assert.True(engine.Call(f) == 1);
    }

    [Fact]
    public void Repeated_calls_allocate_nothing()
    {
        var engine = TestLua.Engine();
        var add = engine.RunAll("return function(a, b) return a + b end")[0];
        var results = new LuaValue[1];
        for (var i = 0; i < 100; i++)
        {
            engine.Call(add, [i, 2], results);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++)
        {
            engine.Call(add, [i, 2], results);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.True(results[0] == 1001);
    }

    // Lua 5.1's local arg, which a vararg function that doesn't use ... has, isn't one the script declares (add-luajit-3-syntax D7).
    [Fact]
    public void A_constant_named_arg_does_not_mind_the_hidden_one() =>
        Assert.Equal("1\t2", TestLua.Engine().Eval("const arg = 1 local function f(...) return arg.n end return arg, f(3, 4)"));

    // LuaJIT loses the 9 (D-098), so no recorded script has this.
    [Fact]
    public void A_safe_call_at_the_end_of_an_assignment_leaves_the_other_values() =>
        Assert.Equal("9\tnil\t9\t1",TestLua.Engine().Eval("local a, b, c, d, f a, b = 9, f?.() f = function() return 1, 2 end c, d = 9, f?.() return a, b, c, d"));

    [Fact]
    public void Lua_code_calling_a_host_function_allocates_nothing()
    {
        var engine = TestLua.Engine();
        engine.Globals[engine.CreateString("twice")] = engine.CreateFunction("twice", static (ref LuaCallContext c) => c.Return(c.CheckNumber(0) * 2));
        var f = engine.RunAll("return function(n) local s = 0 for i = 1, n do s = s + twice(i) end return s end")[0];
        engine.Call(f, 100);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var r = engine.Call(f, 10_000);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.True(r == 10_000.0 * 10_001);
    }

    [Fact]
    public void Fib_allocates_nothing()
    {
        var engine = TestLua.Engine();
        var fib = engine.RunAll("local function fib(n) if n < 2 then return n end return fib(n - 1) + fib(n - 2) end return fib")[0];
        engine.Call(fib, 20);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var r = engine.Call(fib, 25);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.True(r == 75025);
    }

    [Fact]
    public void Host_argument_errors_use_PUC_wording()
    {
        var engine = TestLua.Engine();
        engine.Globals[engine.CreateString("spawn")] = engine.CreateFunction("spawn", static (ref LuaCallContext c) =>
        {
            c.CheckNumber(0);
            return 0;
        });
        Assert.Equal("test:1: bad argument #1 to 'spawn' (number expected, got string)", engine.Fail("spawn('x')"));
        Assert.Equal("test:1: bad argument #1 to 'spawn' (number expected, got no value)", engine.Fail("spawn()"));
        Assert.Equal("test:1: bad argument #1 to 'local_name' (number expected, got table)", engine.Fail("local local_name = spawn local_name({})"));
        Assert.Equal("test:1: calling 'spawn' on bad self (number expected, got table)", engine.Fail("local t = {spawn = spawn} t:spawn(1)"));
    }

    [Fact]
    public void Host_functions_call_back_into_Lua_both_ways()
    {
        var engine = TestLua.Engine();
        engine.Globals[engine.CreateString("apply")] = engine.CreateFunction("apply", static (ref LuaCallContext c) =>
        {
            var f = c.CheckFunction(0);
            Span<LuaValue> results = new LuaValue[3];
            var n = c.Call(f, [c[1]], results);
            return c.Return(results[..Math.Min(n, 3)]);
        });
        Assert.Equal("10\t11", engine.Eval("return apply(function(x) return x * 2, x * 2 + 1 end, 5)"));
        Assert.Equal("false\ttest:1: inner", engine.Eval("return pcall(apply, function() error('inner') end)"));
        Assert.Equal("ok", engine.Eval("local up = 'ok' return apply(function() return up end)"));
        Assert.Equal("false\ttest:1: attempt to call a nil value", engine.Eval("return pcall(apply, function() local f f() end)").Replace("local 'f'", "a nil value").Replace("call a nil value (a nil value)", "call a nil value"));
    }

    [Fact]
    public void A_table_raised_as_an_error_reaches_the_host_unchanged()
    {
        var engine = TestLua.Engine();
        var t = engine.CreateTable();
        engine.Globals[engine.CreateString("obj")] = t;
        var e = Assert.Throws<LuaException>(() => engine.RunAll("error(obj)"));
        Assert.True(e.Value == t);
        Assert.Equal("(error object is a table value)", e.Message);
    }

    [Fact]
    public void A_host_exception_becomes_a_Lua_error_with_the_original_inside()
    {
        var engine = TestLua.Engine();
        var boom = new FormatException("boom");
        engine.Globals[engine.CreateString("fail")] = engine.CreateFunction("fail", (ref LuaCallContext c) => throw boom);
        var e = Assert.Throws<LuaException>(() => engine.RunAll("local x = 1\nfail()"));
        Assert.Same(boom, e.InnerException);
        Assert.Equal("boom", e.Message);
        Assert.Contains("[C]: in function 'fail'", e.LuaTraceback);
        Assert.Equal("false\tuserdata", engine.Eval("return pcall(fail)"));
    }

    [Fact]
    public void An_internal_fault_passes_through_protected_calls()
    {
        var engine = TestLua.Engine();
        // Claiming more results than were pushed is a host bug that looah reports outside Lua.
        engine.Globals[engine.CreateString("liar")] = engine.CreateFunction("liar", static (ref LuaCallContext c) => 1000);
        Assert.Throws<InvalidOperationException>(() => engine.RunAll("return pcall(liar)"));
        Assert.Equal("1", engine.Eval("return 1"));
    }

    [Fact]
    public void Out_of_memory_is_not_caught_by_pcall()
    {
        var engine = TestLua.Engine();
        engine.Globals[engine.CreateString("oom")] = engine.CreateFunction("oom", static (ref LuaCallContext c) => throw new OutOfMemoryException());
        Assert.Throws<OutOfMemoryException>(() => engine.RunAll("return pcall(oom)"));
    }

    [Fact]
    public void TryCall_returns_the_error_and_runs_the_handler_before_unwinding()
    {
        var engine = TestLua.Engine();
        var f = engine.RunAll("return function(x) local t = nil return t.x end")[0];
        var handler = engine.RunAll("return function(m) return 'handled: ' .. m end")[0];
        var results = new LuaValue[1];
        var r = engine.TryCall(f, [1], results, handler);
        Assert.False(r.Succeeded);
        Assert.Equal("handled: test:1: attempt to index local 't' (a nil value)", TestLua.Show(r.Error));
        Assert.Contains("stack traceback:", r.Exception!.LuaTraceback);

        var ok = engine.TryCall(engine.RunAll("return function(a) return a, a end")[0], [3], results);
        Assert.True(ok.Succeeded);
        Assert.Equal(2, ok.Count);
        Assert.True(results[0] == 3);
    }

    [Fact]
    public void The_engine_works_after_an_error_deep_in_the_stack()
    {
        var engine = TestLua.Engine();
        var r = engine.Eval("""
            local captured = 0
            local function down(n) captured = n if n == 0 then error('bottom') end return down(n - 1) + 1 end
            local function deep(n) if n == 0 then error('at 1000') end local r = deep(n - 1) return r end
            local ok, e = pcall(deep, 1000)
            return ok, e, captured
            """);
        Assert.Equal("false\ttest:3: at 1000\t0", r);
        Assert.Equal("2", engine.Eval("return 1 + 1"));
        Assert.Throws<LuaException>(() => engine.RunAll("error('x')"));
        Assert.Equal("ok", engine.Eval("return 'ok'"));
    }

    [Fact]
    public void Ten_million_mutual_tail_calls_run_in_constant_space()
    {
        var engine = TestLua.Engine();
        var r = engine.Eval("""
            local a, b
            function a(n) if n == 0 then return 'done' end return b(n - 1) end
            function b(n) return a(n) end
            return a(10000000)
            """);
        Assert.Equal("done", r);
    }

    [Fact]
    public void Checked_mode_rejects_a_second_thread()
    {
        var engine = TestLua.Engine(new LuaEngineOptions { CheckedMode = true });
        using var inside = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        engine.Globals[engine.CreateString("wait")] = engine.CreateFunction("wait", (ref LuaCallContext c) =>
        {
            inside.Set();
            release.Wait(TestContext.Current.CancellationToken);
            return c.Return(c.Engine.CreateString("first"));
        });
        var f = engine.RunAll("return function() return wait() end")[0];
        LuaValue firstResult = default;
        var first = new Thread(() => firstResult = engine.Call(f));
        first.Start();
        inside.Wait(TestContext.Current.CancellationToken);
        Assert.Throws<InvalidOperationException>(() => engine.RunAll("return 1"));
        release.Set();
        first.Join();
        Assert.Equal("first", TestLua.Show(firstResult));
        Assert.Equal("1", engine.Eval("return 1"));
    }

    [Fact]
    public void A_function_called_from_NET_has_no_name_and_no_position()
    {
        var engine = TestLua.Engine();
        var e = Assert.Throws<LuaException>(() => engine.Call(LuaValue.Nil));
        Assert.Equal("attempt to call a nil value", e.Message);
        var select = engine.Globals[engine.CreateString("select")];
        e = Assert.Throws<LuaException>(() => engine.Call(select, 0));
        Assert.Equal("bad argument #1 to '?' (index out of range)", e.Message);
    }

    [Fact]
    public void Pcall_called_from_NET_protects_its_function()
    {
        var engine = TestLua.Engine();
        var pcall = engine.Globals[engine.CreateString("pcall")];
        var error = engine.Globals[engine.CreateString("error")];
        var results = new LuaValue[2];
        Assert.Equal(2, engine.Call(pcall, [error, engine.CreateString("x")], results));
        Assert.Equal("false x", TestLua.Show(results[0]) + " " + TestLua.Show(results[1]));
        Assert.Equal(2, engine.Call(pcall, [engine.RunAll("return function() return 7 end")[0]], results));
        Assert.True(results[0] == true && results[1] == 7);
    }
}
