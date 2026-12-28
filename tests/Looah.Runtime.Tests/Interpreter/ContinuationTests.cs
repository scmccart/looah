using Looah.Tests;

namespace Looah.Runtime.Tests.Interpreter;

/// <summary>"Call, then continue" for host functions (add-base-library D2): calls without a nested loop.</summary>
public class ContinuationTests
{
    // protect(f, ...): calls f protected and returns true and its results, or false and the error, as pcall does,
    // through the public API alone.
    private static int Protect(ref LuaCallContext c)
    {
        c.Push(true);
        return c.CallProtectedThen(c[0], c.Arguments[1..], static (ref LuaCallContext c, bool ok, int count) =>
        {
            if (ok)
            {
                return count + 1; // true, pushed before the call, then the results
            }

            var error = c.Pushed(1)[0];
            return c.Return(false, error);
        });
    }

    // xprotect(f, h, ...): as protect, with h as the handler; what was pushed before the call stays below the results.
    private static int XProtect(ref LuaCallContext c)
    {
        c.Push(true);
        return c.CallProtectedThen(c[0], c.Arguments[2..], static (ref LuaCallContext c, bool ok, int count) =>
            ok ? count + 1 : c.Return(false, c.Pushed(1)[0]), handler: c[1]);
    }

    // twice(f, x): f(f(x)), as two calls in a row.
    private static int Twice(ref LuaCallContext c)
    {
        c.Push(c[0]); // kept for the second call
        return c.CallThen(c[0], c.Arguments[1..2], static (ref LuaCallContext c, bool ok, int count) =>
        {
            var first = count > 0 ? c.Pushed(count)[0] : default;
            return c.CallThen(c[0], [first], static (ref LuaCallContext c, bool ok, int count) => count);
        });
    }

    private static LuaEngine Engine()
    {
        var engine = TestLua.Engine();
        engine.Globals[engine.CreateString("protect")] = engine.CreateFunction("protect", Protect);
        engine.Globals[engine.CreateString("twice")] = engine.CreateFunction("twice", Twice);
        engine.Globals[engine.CreateString("xprotect")] = engine.CreateFunction("xprotect", XProtect);
        return engine;
    }

    [Fact]
    public void A_handler_leaves_no_value_between_what_was_pushed_and_the_results()
    {
        var engine = Engine();
        var h = "local function h(m) return 'handled' end ";
        Assert.Equal("true\t5\t6", engine.Eval(h + "return xprotect(function() return 5, 6 end, h)"));
        Assert.Equal("true", engine.Eval(h + "return xprotect(function() end, h)"));
        Assert.Equal("false\thandled", engine.Eval(h + "return xprotect(function() error('x') end, h)"));
        Assert.Equal("false\thandled", engine.Eval(h + "return xprotect(nil, h)"));
        Assert.Equal("true\ttrue\t7", engine.Eval(h + "return xprotect(xprotect, h, function() return 7 end, h)"));
    }

    [Fact]
    public void A_continuation_gets_the_results_of_the_call()
    {
        var engine = Engine();
        Assert.Equal("true\t1\t2\t3", engine.Eval("return protect(function(...) return ... end, 1, 2, 3)"));
        Assert.Equal("true", engine.Eval("return protect(function() end)"));
        Assert.Equal("9", engine.Eval("return twice(function(x) return x * 3 end, 1)"));
    }

    [Fact]
    public void A_protected_call_stops_an_error_and_gives_its_value()
    {
        var engine = Engine();
        Assert.Equal("false\ttest:1: boom", engine.Eval("return protect(function() error('boom') end)"));
        Assert.Equal("false\ttable", engine.Eval("local t = {} local ok, e = protect(error, t) return ok, type(e)"));
        Assert.Equal("false\tattempt to call a nil value", engine.Eval("return protect(nil)"));
    }

    [Fact]
    public void An_unprotected_call_passes_its_error_on()
    {
        var engine = Engine();
        Assert.Equal("false\ttest:1: inner", engine.Eval("return pcall(twice, function() error('inner') end, 1)"));
    }

    [Fact]
    public void The_handler_runs_before_the_failed_frames_are_dropped()
    {
        var engine = Engine();
        engine.Globals[engine.CreateString("guard")] = engine.CreateFunction("guard", static (ref LuaCallContext c) =>
            c.CallProtectedThen(c[0], [], static (ref LuaCallContext c, bool ok, int count) => c.Return(ok, c.Pushed(1)[0]), handler: c[1]));
        Assert.Equal(
            "false\thandled: test:1: deep",
            engine.Eval("local function deep() error('deep') end return guard(function() deep() end, function(m) return 'handled: ' .. m end)"));
    }

    [Fact]
    public void Host_functions_can_be_the_callee()
    {
        var engine = Engine();
        Assert.Equal("true\ttrue\t5", engine.Eval("return protect(protect, function() return 5 end)"));
        // error's level 1 is protect, a host function, so no position: as pcall(pcall, error, 'x') in PUC-Rio.
        Assert.Equal("true\tfalse\tx", engine.Eval("return protect(protect, error, 'x')"));
        Assert.Equal("false\tbad argument #1 to '?' (table expected, got no value)", engine.Eval("return protect(rawget)"));
    }

    [Fact]
    public void Ten_thousand_nested_protected_calls_use_no_dotnet_recursion()
    {
        // On a 256 KB thread, with the nesting limit at its default of 200: a nested loop per call would fail long before.
        var result = TestThread.Run(
            () => Engine().Eval(
                """
                local function nest(n)
                  if n == 0 then return 0 end
                  local ok, depth = protect(nest, n - 1)
                  assert(ok, depth)
                  return depth + 1
                end
                return nest(10000)
                """),
            maxStackSize: 256 * 1024);
        Assert.Equal("10000", result);
    }

    [Fact]
    public void Protected_calls_through_a_continuation_allocate_nothing()
    {
        var engine = Engine();
        var run = engine.RunAll(
            """
            local function ok() return 1 end
            return function() for i = 1, 1000 do protect(ok) end end
            """)[0];
        engine.Call(run);

        var before = GC.GetAllocatedBytesForCurrentThread();
        engine.Call(run);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void A_host_function_called_from_dotnet_can_continue()
    {
        var engine = Engine();
        var protect = engine.Globals[engine.CreateString("protect")];
        var results = new LuaValue[3];
        var add = engine.RunAll("return function(a, b) return a + b end")[0];
        Assert.Equal(2, engine.Call(protect, [add, 2, 3], results));
        Assert.Equal("true 5", $"{results[0]} {results[1]}");

        var fail = engine.RunAll("return function() error('no', 0) end")[0];
        Assert.Equal(2, engine.Call(protect, [fail], results));
        Assert.Equal("false no", $"{results[0]} {results[1]}");
    }

    [Fact]
    public void A_host_iterator_can_continue()
    {
        var engine = Engine();
        // step(limit, i): calls Lua to compute the next value, ending at limit.
        engine.Globals[engine.CreateString("step")] = engine.CreateFunction("step", static (ref LuaCallContext c) =>
        {
            c.Push(c[0]);
            var next = c.Engine.Globals[c.Engine.CreateString("inc")];
            return c.CallThen(next, [c[1]], static (ref LuaCallContext c, bool ok, int count) =>
            {
                var value = c.Pushed(1)[0];
                return value.AsNumber() > c[0].AsNumber() ? c.Return(LuaValue.Nil) : c.Return(value);
            });
        });
        Assert.Equal("1,2,3,", engine.Eval("function inc(i) return i + 1 end local s = '' for i in step, 3, 0 do s = s .. i .. ',' end return s"));
    }

    [Fact]
    public void Misuse_is_a_host_error()
    {
        var engine = Engine();
        engine.Globals[engine.CreateString("forgot")] = engine.CreateFunction("forgot", static (ref LuaCallContext c) =>
        {
            c.CallThen(c[0], [], static (ref LuaCallContext c, bool ok, int count) => 0);
            return 0;
        });
        engine.Globals[engine.CreateString("claims")] = engine.CreateFunction("claims", static (ref LuaCallContext c) => LuaCallContext.Continue);
        Assert.Throws<InvalidOperationException>(() => engine.RunAll("forgot(print)"));
        Assert.Throws<InvalidOperationException>(() => engine.RunAll("claims()"));

        // The engine still works.
        Assert.Equal("true\t1", engine.Eval("return protect(function() return 1 end)"));
    }

    [Fact]
    public void An_error_after_asking_drops_the_request()
    {
        var engine = Engine();
        engine.Globals[engine.CreateString("asksThenFails")] = engine.CreateFunction("asksThenFails", static (ref LuaCallContext c) =>
        {
            c.CallThen(c[0], [], static (ref LuaCallContext c, bool ok, int count) => 0);
            c.ThrowError("changed my mind");
            return 0;
        });
        Assert.Equal("false\tchanged my mind", engine.Eval("return pcall(asksThenFails, print)"));
        Assert.Equal("true\t1", engine.Eval("return protect(function() return 1 end)"));
    }
}
