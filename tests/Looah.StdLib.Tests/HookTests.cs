namespace Looah.StdLib.Tests;

/// <summary>
/// Hooks (<see cref="LuaThread.SetHook"/>, add-debug-and-package-libraries D6) where looah differs from PUC-Rio by
/// design, or that a recorded script can't show: the host API, .NET boundaries and the loop's change of form. The event
/// sequences PUC-Rio gives are the corpus's <c>tests/conformance/debug/hooks_*.lua</c>.
/// </summary>
public sealed class HookTests
{
    private const string Boundary = "attempt to yield across a .NET call boundary";

    [Fact]
    public void A_yield_inside_a_hook_fails_with_the_boundary_message()
    {
        Assert.Equal($"false\t{Boundary}\n", Hooked().Run("""
            local co = coroutine.create(function()
              debug.sethook(function() coroutine.yield() end, "l")
              local x = 1
            end)
            local ok, e = coroutine.resume(co)
            print(ok, e)
            """));
    }

    [Fact]
    public void A_hook_call_counts_against_the_nesting_limit()
    {
        // deep(n, f) nests n .NET calls, then calls f. The deepest nesting that works leaves no room for a hook call.
        var lua = Hooked(new LuaEngineOptions { MaxNesting = 20 });
        LuaFunction deep = null!;
        deep = lua.Engine.CreateFunction("deep", (ref c) =>
        {
            var n = c.CheckInt(0);
            if (n == 0)
            {
                c.Call(c[1], [], []);
            }
            else
            {
                c.Call(deep, [n - 1, c[1]], []);
            }

            return 0;
        });
        lua.Engine.Globals[lua.Engine.CreateString("deep")] = deep;
        Assert.Equal("1\ttest:4: C stack overflow\n", lua.Run("""
            local function deepest()
              local k = 0
              while pcall(deep, k, function() local x = 1 end) do k = k + 1 end
              return k, select(2, pcall(deep, k, function() local x = 1 end))
            end
            local plain = deepest()
            debug.sethook(function() end, "l")
            local hooked, e = deepest()
            debug.sethook()
            print(plain - hooked, e)
            """));
    }

    [Fact]
    public void A_host_can_set_a_hook_on_the_main_thread_before_running()
    {
        var lua = new Lua();
        var lines = new List<double>();
        var hook = lua.Engine.CreateFunction("hook", (ref c) =>
        {
            lines.Add(c[1].AsNumber());
            return 0;
        });
        lua.Engine.MainThread.SetHook(hook, LuaHookMask.Line);
        lua.Run("local x = 1\nx = x + 1\n\nx = x + 1\n");
        lua.Engine.MainThread.SetHook(default, LuaHookMask.None);
        Assert.Equal([1, 2, 4], lines);
        Assert.Equal(default, lua.Engine.MainThread.GetHook());
    }

    [Fact]
    public void A_host_count_hook_stops_a_runaway_script()
    {
        var lua = new Lua();
        var hook = lua.Engine.CreateFunction("budget", (ref c) =>
        {
            c.Error("instruction budget exhausted");
            return 0;
        });
        lua.Engine.MainThread.SetHook(hook, LuaHookMask.Count, 1000);
        var error = Assert.Throws<LuaException>(() => lua.Run("while true do end"));
        Assert.Contains("instruction budget exhausted", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("local co = coroutine.create(function() while true do end end)\nlocal ok, e = coroutine.resume(co)\nerror(e, 0)")]
    [InlineData("coroutine.wrap(function() while true do end end)()")]
    public void A_host_count_hook_is_inherited_by_coroutines_and_stops_them(string script)
    {
        // lua_newthread copies the creating thread's hook: a host's instruction budget covers coroutines too.
        var lua = new Lua();
        var hook = lua.Engine.CreateFunction("budget", (ref c) =>
        {
            c.Error("instruction budget exhausted");
            return 0;
        });
        lua.Engine.MainThread.SetHook(hook, LuaHookMask.Count, 1000);
        var error = Assert.Throws<LuaException>(() => lua.Run(script));
        Assert.Contains("instruction budget exhausted", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_recycled_wrap_thread_takes_the_hook_of_its_new_creator()
    {
        var lua = Hooked();
        var hook = lua.Engine.CreateFunction("hook", (ref _) => 0);
        lua.Run("for i = 1, 3 do coroutine.wrap(function() end)() end");
        lua.Engine.MainThread.SetHook(hook, LuaHookMask.Line);
        Assert.Equal("function\tl\t0\n", lua.Run("""
            local f, m, n = coroutine.wrap(function() return debug.gethook() end)()
            print(type(f), m, n)
            """));
        lua.Engine.MainThread.SetHook(default, LuaHookMask.None);
        Assert.Equal("nil\t\t0\n", lua.Run("print(coroutine.wrap(function() return debug.gethook() end)())"));
    }

    [Fact]
    public void An_xpcall_handler_runs_with_hooks_on_and_cannot_escape_a_count_hook()
    {
        // The hook's error runs the handler while the hook's frames are in place. With hooks off there (as PUC-Rio
        // has them), a looping handler would never stop.
        var lua = new Lua();
        var fired = 0;
        var hook = lua.Engine.CreateFunction("budget", (ref c) =>
        {
            fired++;
            c.Error("instruction budget exhausted");
            return 0;
        });
        lua.Engine.MainThread.SetHook(hook, LuaHookMask.Count, 100);
        var results = new LuaValue[2];
        lua.Engine.Call(lua.Compile("""
            return xpcall(function() while true do end end, function(m) while true do end end)
            """), [], results);
        Assert.Equal("false\terror in error handling", $"{results[0]}\t{results[1]}");
        Assert.True(fired > 1);
    }

    [Fact]
    public void A_hook_set_from_a_coroutine_on_the_main_thread_runs_when_the_main_thread_continues()
    {
        var lua = Hooked();
        var main = lua.Engine.MainThread;
        lua.Engine.Globals[lua.Engine.CreateString("hookmain")] = lua.Engine.CreateFunction("hookmain", (ref c) =>
        {
            main.SetHook(c[0], LuaHookMask.Line);
            return 0;
        });
        Assert.Equal("7\n", lua.Run("""
            local lines = {}
            local co = coroutine.create(function()
              hookmain(function(e, l) lines[#lines + 1] = l end)
              local q = 1
            end)
            coroutine.resume(co)
            debug.sethook()
            print(table.concat(lines, " "))
            """));
    }

    [Fact]
    public void A_hook_set_inside_a_nested_call_reaches_the_loops_around_it()
    {
        // pcall from .NET (pcall(pcall, f)) runs f in a nested loop: the hook it sets must reach the outer one too.
        Assert.Equal("4 5\n", Hooked().Run("""
            local lines = {}
            local function set() debug.sethook(function(e, l) lines[#lines + 1] = l end, "l") end
            pcall(pcall, set)
            local x = 1
            debug.sethook()
            print(table.concat(lines, " "))
            """));
    }

    [Fact]
    public void A_hook_set_by_a_host_iterator_runs_on_the_next_step()
    {
        var lua = Hooked();
        lua.Engine.Globals[lua.Engine.CreateString("step")] = lua.Engine.CreateFunction("step", (ref c) =>
        {
            var i = c[1].AsNumber();
            if (i >= 2)
            {
                return 0;
            }

            if (i == 0)
            {
                c.Thread.SetHook(c[0].AsTable()[1], LuaHookMask.Line);
            }

            return c.Return(i + 1);
        });
        Assert.Equal("4 3 4 3 6\n", lua.Run("""
            local lines = {}
            local hook = function(e, l) lines[#lines + 1] = l end
            for i in step, { hook }, 0 do
              local x = i
            end
            debug.sethook()
            print(table.concat(lines, " "))
            """));
    }

    [Fact]
    public void Set_hook_checks_its_arguments()
    {
        var lua = new Lua();
        var thread = lua.Engine.MainThread;
        var f = lua.Engine.CreateFunction("f", (ref _) => 0);
        Assert.Throws<ArgumentException>(() => thread.SetHook(1.0, LuaHookMask.Line));
        Assert.Throws<ArgumentOutOfRangeException>(() => thread.SetHook(f, LuaHookMask.Count, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => thread.SetHook(f, (LuaHookMask)16));

        thread.SetHook(f, LuaHookMask.Call, 5);
        Assert.Equal(new LuaHook(f, LuaHookMask.Call, 0), thread.GetHook());
        thread.SetHook(f, LuaHookMask.None);
        Assert.Equal(default, thread.GetHook());
    }

    [Fact]
    public void A_hooked_loop_returns_to_the_unhooked_form_and_allocates_nothing_then()
    {
        var lua = Hooked();
        lua.Run("""
            function work()
              local s = 0
              for i = 1, 100 do s = s + i end
              return s
            end
            debug.sethook(function() end, "l")
            work()
            debug.sethook()
            """);
        var work = lua.Engine.Globals[lua.Engine.CreateString("work")];
        lua.Engine.Call(work);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            lua.Engine.Call(work);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static Lua Hooked(LuaEngineOptions? options = null)
    {
        var lua = new Lua(options);
        lua.Engine.Open(LuaLibraries.Debug);
        return lua;
    }
}
