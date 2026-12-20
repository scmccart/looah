namespace MiniVm.Interop.Tests;

/// <summary>Task 3.2: .NET functions that yield with continuations, and <c>pcall</c> as a VM frame (design D3).</summary>
public class ContinuationTests
{
    private static void Register(LuaEngine e)
    {
        // ask(prompt): yields the prompt to the resumer; the continuation turns the answer into "prompt=answer".
        e.Globals["ask"] = new ContextFunction("ask", static (ref LuaCallContext ctx) =>
            ctx.Yield([ctx.Args[0]], static (ref LuaCallContext k, object? state) =>
            {
                k.Results[0] = $"{state}={k.Args[0]}";
                return 1;
            }, ctx.Args[0].Ref));

        // pause(): yields with no continuation, so the resume values become its results.
        e.Globals["pause"] = new ContextFunction("pause", static (ref LuaCallContext ctx) => ctx.Yield(ctx.Args));

        // twice(k): yields twice by returning another yield from the continuation.
        e.Globals["twice"] = new ContextFunction("twice", static (ref LuaCallContext ctx) =>
            ctx.Yield(["first"], static (ref LuaCallContext k, object? _) =>
                k.Yield(["second"], static (ref LuaCallContext k2, object? s) =>
                {
                    k2.Results[0] = $"{s}+{k2.Args[0]}";
                    return 1;
                }, k.Args[0].Ref)));

        // callback(f): calls f synchronously from .NET (a nested loop).
        e.Globals["callback"] = new NativeFunction("callback", (args, r) =>
        {
            Span<Value> one = new Value[1];
            e.Call((LuaFunction)args[0].Ref!, [], one);
            r[0] = one[0];
            return 1;
        });
    }

    [Fact]
    public void A_dotnet_callback_yields_and_resumes_into_its_continuation()
    {
        var output = Lua.Output("""
            local co = coroutine.create(function()
              local a = ask("name")
              local b = pause("p1", "p2")
              local c = twice()
              return a, b, c
            end)
            local function show(ok, a, b, c) print(ok, a, b, c) end
            local ok, a, b, c = coroutine.resume(co) show(ok, a, b, c)
            ok, a, b, c = coroutine.resume(co, "lua") show(ok, a, b, c)
            ok, a, b, c = coroutine.resume(co, "resumed") show(ok, a, b, c)
            ok, a, b, c = coroutine.resume(co, "x") show(ok, a, b, c)
            ok, a, b, c = coroutine.resume(co, "y") show(ok, a, b, c)
            """, Register);
        Assert.Equal("""
            true	name	nil	nil
            true	p1	p2	nil
            true	first	nil	nil
            true	second	nil	nil
            true	name=lua	resumed	x+y

            """, output);
    }

    [Fact]
    public void Lua_yields_inside_pcall_and_the_pcall_still_catches()
    {
        var output = Lua.Output("""
            local co = coroutine.create(function()
              local ok, err = pcall(function()
                local v = coroutine.yield("in pcall")
                error("after resume: " .. v)
              end)
              coroutine.yield(tostring(ok) .. " " .. err)
              local ok2, v2 = pcall(function() return coroutine.yield("again") * 2 end)
              return ok2, v2
            end)
            local ok, a, b = coroutine.resume(co) print(ok, a)
            ok, a, b = coroutine.resume(co, "boom") print(ok, a)
            ok, a, b = coroutine.resume(co) print(ok, a)
            ok, a, b = coroutine.resume(co, 21) print(ok, a, b)
            """);
        Assert.Equal("true\tin pcall\ntrue\tfalse after resume: boom\ntrue\tagain\ntrue\ttrue\t42\n", output);
    }

    [Fact]
    public void Yielding_across_a_nested_dotnet_call_is_an_error()
    {
        var output = Lua.Output("""
            local co = coroutine.create(function()
              return callback(function() coroutine.yield(1) end)
            end)
            local ok, a, b = coroutine.resume(co) print(ok, a)
            """, Register);
        Assert.Equal("false\tattempt to yield across a .NET call boundary\n", output);
    }

    [Fact]
    public void A_dotnet_function_called_directly_by_pcall_may_yield()
    {
        // Lua 5.1 refuses this (C-call boundary); with pcall as a frame it works, as in LuaJIT and Lua 5.2+.
        var output = Lua.Output("""
            local co = coroutine.create(function() local x, y = pcall(coroutine.yield, 1) return x, y end)
            local ok, a, b = coroutine.resume(co) print(ok, a)
            ok, a, b = coroutine.resume(co, "back") print(ok, a, b)
            """);
        Assert.Equal("true\t1\ntrue\ttrue\tback\n", output);
    }

    [Fact]
    public void A_continuation_error_is_caught_by_an_enclosing_pcall()
    {
        var output = Lua.Output("""
            local co = coroutine.create(function()
              local ok, err = pcall(function() return fails() end)
              return ok, err
            end)
            local ok, a, b = coroutine.resume(co) print(ok)
            ok, a, b = coroutine.resume(co) print(ok, a, b)
            """, e => e.Globals["fails"] = new ContextFunction("fails", static (ref LuaCallContext ctx) =>
                ctx.Yield([], static (ref LuaCallContext _, object? _) => throw new LuaException("continuation failed"))));
        Assert.Equal("true\ntrue\tfalse\tcontinuation failed\n", output);
    }

    [Fact]
    public void Pcall_returns_results_and_errors()
    {
        var output = Lua.Output("""
            local ok, a, b = pcall(function(a, b) return a + b, "ok" end, 1, 2) print(ok, a, b)
            ok, a = pcall(function() error("bad") end) print(ok, a)
            ok, a = pcall(function() local x = nil; return x.y end) print(ok, a)
            ok, a = pcall(error, "native") print(ok, a)
            ok, a, b = pcall(function() local x, y = pcall(error, "inner") return x, y end) print(ok, a, b)
            """);
        Assert.Equal("true\t3\tok\nfalse\tbad\nfalse\tattempt to index a nil value\nfalse\tnative\ntrue\tfalse\tinner\n", output);
    }

    [Fact]
    public void Non_yielding_context_functions_allocate_nothing()
    {
        var e = Lua.New();
        e.Globals["inc"] = new ContextFunction("inc", static (ref LuaCallContext ctx) =>
        {
            ctx.Results[0] = ctx.Args[0].Number + 1;
            return 1;
        });
        e.Run("function loop(n) local x = 0 for i = 1, n do x = inc(x) end return x end");
        e.Invoke<double, double>(e.Fn("loop"), 10);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var x = e.Invoke<double, double>(e.Fn("loop"), 10_000);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(10_000.0, x);
        Assert.Equal(0, allocated);
    }
}
