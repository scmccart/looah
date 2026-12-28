using System.Diagnostics;

namespace Looah.StdLib.Tests;

/// <summary>Coroutines are cheap and can be collected (the <c>coroutines</c> spec, design D1).</summary>
[Collection(nameof(ProcessCollections))]
public sealed class CoroutineMemoryTests
{
    [Fact]
    public void A_dropped_suspended_coroutine_is_collected_with_what_only_its_stack_held()
    {
        var lua = new Lua();
        Assert.Equal("1\n0\n", lua.Run("""
            local weak = setmetatable({}, { __mode = 'k' })
            local co = coroutine.create(function()
              local held = {}
              weak[held] = true
              coroutine.yield()
              return held
            end)
            coroutine.resume(co)
            local n = 0 for _ in pairs(weak) do n = n + 1 end print(n)
            co = nil
            collectgarbage()
            n = 0 for _ in pairs(weak) do n = n + 1 end print(n)
            """));
    }

    [Fact]
    public void A_coroutine_an_error_ended_holds_its_live_frames_only_and_is_collected_with_them()
    {
        // While it is held, what its frames hold stays, for the debug library; what calls that returned left doesn't.
        var lua = new Lua();
        Assert.Equal("live\t\n\t\n", lua.Run("""
            local weak = setmetatable({}, { __mode = 'k' })
            local function names()
              collectgarbage()
              local live, dead = "", ""
              for _, v in pairs(weak) do if v == "live" then live = v else dead = v end end
              return live, dead
            end
            local co = coroutine.create(function()
              local held = {}
              weak[held] = "live"
              local function returned() local t = {} weak[t] = "dead" local u = t return 1 end
              local n = returned()
              error("stop")
            end)
            coroutine.resume(co)
            print(names())
            co = nil
            print(names())
            """));
    }

    [Fact]
    public void A_coroutine_an_error_ended_drops_what_the_failing_NET_function_pushed()
    {
        var lua = new Lua();
        WeakReference<object>? pushed = null;
        lua.Engine.Globals[lua.Engine.CreateString("fail")] = lua.Engine.CreateFunction("fail", (ref LuaCallContext c) =>
        {
            Push(ref c, ref pushed);
            c.ThrowError("stop");
            return 0;
        });
        var co = lua.Engine.Call(lua.Compile("local co = coroutine.create(function() fail() end) coroutine.resume(co) return co")).AsThread();
        lua.Engine.Collect();
        Assert.False(pushed!.TryGetTarget(out _));
        Assert.True(co.GetLevel(0).Exists);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void Push(ref LuaCallContext c, ref WeakReference<object>? pushed)
        {
            var held = new object();
            pushed = new WeakReference<object>(held);
            c.Push(c.Engine.CreateUserdata(held));
        }
    }

    [Fact]
    public void A_closure_from_a_failed_wrap_keeps_its_variable_and_not_the_stack()
    {
        var lua = new Lua();
        Assert.Equal("0\t5\n", lua.Run("""
            local weak = setmetatable({}, { __mode = 'k' })
            local get
            local w = coroutine.wrap(function()
              local held, v = {}, 5
              weak[held] = true
              get = function() return v end
              error("stop")
            end)
            pcall(w)
            collectgarbage()
            local n = 0 for _ in pairs(weak) do n = n + 1 end
            print(n, get())
            """));
    }

    [Fact]
    public void Failed_coroutines_take_little_more_than_their_frames()
    {
        // Small ones keep their first arrays; one that recursed deeply is cut to what its frames use, though the arrays
        // it grew were up to twice that.
        const int count = 10_000;
        var lua = new Lua();
        var small = lua.Engine.Call(lua.Compile("""
            return function(n)
              local all = {}
              for i = 1, n do
                all[i] = coroutine.create(function(x) error(x) end)
                coroutine.resume(all[i], "stop")
              end
              return all
            end
            """));
        var each = Held(() => lua.Engine.Call(small, count)) / (double)count;
        Assert.True(each <= 2048, $"{each:F0} bytes per failed coroutine");

        const int depth = 5000;
        var deep = lua.Engine.Call(lua.Compile("""
            return function(depth)
              local function f(n) if n == 0 then error("stop") end return 1 + f(n - 1) end
              local all = {}
              for i = 1, 20 do
                all[i] = coroutine.create(function() f(depth) end)
                coroutine.resume(all[i])
              end
              return all
            end
            """));
        var perFrame = Held(() => lua.Engine.Call(deep, depth)) / 20.0 / depth;
        Assert.True(perFrame <= 160, $"{perFrame:F0} bytes per frame of a failed coroutine");

        // Frames that returned before the error don't count.
        var shallow = lua.Engine.Call(lua.Compile("""
            return function(depth)
              local function f(n) if n == 0 then return 0 end return 1 + f(n - 1) end
              local all = {}
              for i = 1, 20 do
                all[i] = coroutine.create(function() f(depth) error("stop") end)
                coroutine.resume(all[i])
              end
              return all
            end
            """));
        var after = Held(() => lua.Engine.Call(shallow, depth)) / 20.0;
        Assert.True(after <= 4096, $"{after:F0} bytes per coroutine that failed after a deep call");

        static long Held(Func<LuaValue> make)
        {
            make();
            var before = GC.GetTotalMemory(forceFullCollection: true);
            var all = make();
            var held = GC.GetTotalMemory(forceFullCollection: true) - before;
            GC.KeepAlive(all.AsObject());
            return held;
        }
    }

    [Fact]
    public void A_dropped_coroutine_object_is_collected()
    {
        var lua = new Lua();
        var weak = CreateAndDrop(lua);
        lua.Engine.Collect();
        Assert.False(weak.TryGetTarget(out _));
    }

    private static WeakReference<LuaThread> CreateAndDrop(Lua lua)
    {
        var thread = lua.Engine.Call(lua.Compile("local co = coroutine.create(function() coroutine.yield() end) coroutine.resume(co) return co")).AsThread();
        return new WeakReference<LuaThread>(thread);
    }

    [Fact]
    public void A_hundred_thousand_suspended_coroutines_take_under_two_kilobytes_each_and_no_threads()
    {
        const int count = 100_000;
        var lua = new Lua();
        var make = lua.Engine.Call(lua.Compile("""
            local all = {}
            return function(n)
              for i = 1, n do
                local co = coroutine.create(function(x) local y = coroutine.yield(x) return y end)
                coroutine.resume(co, i)
                all[i] = co
              end
              return all
            end
            """));
        var threadsBefore = Process.GetCurrentProcess().Threads.Count;
        var before = GC.GetTotalMemory(forceFullCollection: true);
        var all = lua.Engine.Call(make, count);
        var after = GC.GetTotalMemory(forceFullCollection: true);
        var threadsAfter = Process.GetCurrentProcess().Threads.Count;

        var each = (after - before) / (double)count;
        Assert.True(each <= 2048, $"{each:F0} bytes per suspended coroutine");
        Assert.True(threadsAfter <= threadsBefore + 2, $"{threadsAfter - threadsBefore} more threads");
        GC.KeepAlive(all);
    }
}
