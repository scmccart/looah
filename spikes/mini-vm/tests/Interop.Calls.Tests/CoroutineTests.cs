namespace MiniVm.Interop.Tests;

/// <summary>Task 3.1: coroutines on their own stacks (design D2).</summary>
public class CoroutineTests
{
    [Fact]
    public void Values_pass_through_resume_and_yield()
    {
        var output = Lua.Output("""
            local co = coroutine.create(function(a, b)
              print("start", a, b)
              local c = coroutine.yield(a + b)
              print("got", c)
              local d, e = coroutine.yield(c * 2, "two")
              print("got", d, e)
              return "done", 99
            end)
            print(coroutine.status(co))
            local ok, r1, r2 = coroutine.resume(co, 1, 2)
            print(ok, r1)
            print(coroutine.status(co))
            ok, r1, r2 = coroutine.resume(co, 10)
            print(ok, r1, r2)
            ok, r1, r2 = coroutine.resume(co, "x", "y")
            print(ok, r1, r2)
            print(coroutine.status(co))
            """);
        Assert.Equal("""
            suspended
            start	1	2
            true	3
            suspended
            got	10
            true	20	two
            got	x	y
            true	done	99
            dead

            """, output);
    }

    [Fact]
    public void Resuming_a_dead_coroutine_is_an_error_value()
    {
        var output = Lua.Output("""
            local co = coroutine.create(function() return 1 end)
            coroutine.resume(co)
            local ok, err = coroutine.resume(co)
            print(ok, err)
            local bad = coroutine.create(function() error("oops") end)
            ok, err = coroutine.resume(bad)
            print(ok, err)
            print(coroutine.status(bad))
            """);
        Assert.Equal("false\tcannot resume dead coroutine\nfalse\toops\ndead\n", output);
    }

    [Fact]
    public void Coroutines_nest_and_report_status()
    {
        var output = Lua.Output("""
            local outer
            local inner = coroutine.create(function()
              print("inner sees outer", coroutine.status(outer))
              coroutine.yield("from inner")
              return "inner done"
            end)
            outer = coroutine.create(function()
              print("outer running", coroutine.status(outer))
              local ok, v = coroutine.resume(inner)
              print("outer got", v)
              coroutine.yield("from outer")
              ok, v = coroutine.resume(inner)
              print("outer got", v)
            end)
            local ok, v = coroutine.resume(outer)
            print("main got", v)
            coroutine.resume(outer)
            print(coroutine.status(outer), coroutine.status(inner))
            """);
        Assert.Equal("""
            outer running	running
            inner sees outer	normal
            outer got	from inner
            main got	from outer
            outer got	inner done
            dead	dead

            """, output);
    }

    [Fact]
    public void Wrap_returns_a_function_that_resumes()
    {
        var output = Lua.Output("""
            local gen = coroutine.wrap(function()
              for i = 1, 3 do coroutine.yield(i) end
              return "end"
            end)
            local a, b, c, d = gen(), gen(), gen(), gen()
            print(a, b, c, d)
            local ok, err = pcall(gen)
            print(ok, err)
            """);
        Assert.Equal("1\t2\t3\tend\nfalse\tcannot resume dead coroutine\n", output);
    }

    [Fact]
    public void Yield_outside_a_coroutine_is_an_error()
    {
        var e = Lua.New();
        Assert.Contains("outside a coroutine", Assert.Throws<LuaException>(() => e.Run("coroutine.yield(1)")).Message);
    }

    [Fact]
    public void Locals_and_upvalues_survive_suspension()
    {
        var output = Lua.Output("""
            local function counter()
              local n = 0
              return coroutine.wrap(function()
                while true do
                  n = n + 1
                  local f = function() return n * 10 end
                  coroutine.yield(f())
                end
              end)
            end
            local a, b = counter(), counter()
            local r1, r2, r3, r4, r5 = a(), a(), b(), a(), b()
            print(r1, r2, r3, r4, r5)
            """);
        Assert.Equal("10\t20\t10\t30\t20\n", output);
    }

    [Fact]
    public void Host_resumes_a_coroutine_directly()
    {
        var e = Lua.New();
        e.Run("function body(x) local y = coroutine.yield(x + 1) return y * 2 end");
        var co = e.NewCoroutine(e.Fn("body"));
        Span<Value> r = new Value[2];
        Assert.Equal(ResumeResult.Yielded, e.Resume(co, [1.0], r, out var n));
        Assert.Equal((1, 2.0), (n, r[0].Number));
        Assert.Equal(ResumeResult.Returned, e.Resume(co, [5.0], r, out n));
        Assert.Equal((1, 10.0), (n, r[0].Number));
        Assert.Equal(CoStatus.Dead, co.Status);
    }

    [Fact]
    public void Resume_and_yield_allocate_nothing()
    {
        var e = Lua.New();
        e.Run("function body() local i = 0 while true do i = i + 1 coroutine.yield(i) end end");
        var co = e.NewCoroutine(e.Fn("body"));
        Span<Value> r = new Value[1];
        for (var i = 0; i < 100; i++) e.Resume(co, [], r, out _);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 10_000; i++) e.Resume(co, [], r, out _);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(10_100.0, r[0].Number);
    }
}
