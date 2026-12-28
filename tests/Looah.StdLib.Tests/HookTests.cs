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
    public void A_hook_call_runs_beyond_the_nesting_limit()
    {
        // deep(n, f) nests n .NET calls, then calls f. At the deepest nesting that works, the hook's call is one more,
        // which the hook reserve allows (D-075; PUC-Rio's Lua hook would fail there with "C stack overflow").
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
        Assert.Equal("0\tC stack overflow\n", lua.Run("""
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
            c.ThrowError("instruction budget exhausted");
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
            c.ThrowError("instruction budget exhausted");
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
            c.ThrowError("instruction budget exhausted");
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

        // As lua_sethook and debug.gethook keep them: the count as given, and the function with an empty mask.
        thread.SetHook(f, LuaHookMask.Call, 5);
        Assert.Equal(new LuaHook(f, LuaHookMask.Call, 5), thread.GetHook());
        thread.SetHook(f, LuaHookMask.None, -5);
        Assert.Equal(new LuaHook(f, LuaHookMask.None, -5), thread.GetHook());
        thread.SetHook(default, LuaHookMask.Line);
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

    // A budget that ends the run for good the first time it fires: no pcall catches a LuaExitException.
    private static LuaFunction Exit(Lua lua) => lua.Engine.CreateFunction("budget", (ref _) => throw new LuaExitException(7));

    // A Lua with arm(), which sets the main thread's count hook to Exit, so the script chooses where the budget starts.
    private static Lua Armed(LuaEngineOptions options)
    {
        var lua = new Lua(options);
        var budget = Exit(lua);
        lua.Engine.Globals[lua.Engine.CreateString("arm")] = lua.Engine.CreateFunction("arm", (ref c) =>
        {
            c.Engine.MainThread.SetHook(budget, LuaHookMask.Count, 1000);
            return 0;
        });
        return lua;
    }

    [Fact]
    public void A_host_count_hook_runs_at_the_frame_limit()
    {
        // spin's frame is the last that fits. A hook that needed a frame of its own under the limit would never run:
        // each count event would be a "stack overflow" the pcall catches, and the script would print "escaped".
        var lua = Armed(new LuaEngineOptions { MaxCallDepth = 300 });
        var exit = Assert.Throws<LuaExitException>(() => lua.Run("""
            local max = 0
            local function probe(d) max = d; probe(d + 1) end
            pcall(probe, 1)
            local function spin() for i = 1, 100000 do end end
            local function at(d)
              if d < max - 1 then at(d + 1) return end
              arm()
              for n = 1, 50 do pcall(spin) end
              print("escaped")
            end
            at(1)
            """));
        Assert.Equal(7, exit.Code);
    }

    [Fact]
    public void A_host_count_hook_runs_at_the_nesting_limit()
    {
        // Recursing through gsub's callback nests .NET calls; at the deepest level that works, the hook's own call is
        // one more.
        var lua = Armed(new LuaEngineOptions { MaxNesting = 40 });
        var exit = Assert.Throws<LuaExitException>(() => lua.Run("""
            local max = 0
            local function probe(d) max = d; string.gsub("x", "x", function() probe(d + 1) end) end
            pcall(probe, 1)
            local function spin() for i = 1, 100000 do end end
            local function at(d)
              if d < max then string.gsub("x", "x", function() at(d + 1) end) return end
              arm()
              for n = 1, 50 do pcall(spin) end
              print("escaped")
            end
            at(1)
            """));
        Assert.Equal(7, exit.Code);
    }

    [Fact]
    public void A_hook_at_the_frame_limit_leaves_the_limit_as_it_was()
    {
        // The reserve is the hook's alone: after it, the script's deepest recursion is what it was before.
        var lua = new Lua(new LuaEngineOptions { MaxCallDepth = 300 });
        var hook = lua.Engine.CreateFunction("hook", (ref _) => 0);
        const string Deepest = """
            local max = 0
            local function probe(d) max = d; probe(d + 1) end
            pcall(probe, 1)
            print(max)
            """;
        var plain = lua.Run(Deepest);
        lua.Engine.MainThread.SetHook(hook, LuaHookMask.Count, 1);
        Assert.Equal(plain, lua.Run(Deepest));
        lua.Engine.MainThread.SetHook(default, LuaHookMask.None);
        Assert.Equal(plain, lua.Run(Deepest));
    }

    [Theory]
    [InlineData("coroutine.wrap(function() for i = 1, 900 do end end)()")]
    [InlineData("coroutine.resume(coroutine.create(function() for i = 1, 900 do end end))")]
    public void Short_coroutines_share_the_count_of_a_host_count_hook(string start)
    {
        // Each coroutine runs fewer instructions than the count. With a countdown of its own, each would die before its
        // hook fired, and the main thread's countdown would see only the few instructions each start costs it.
        var lua = new Lua();
        lua.Engine.MainThread.SetHook(Exit(lua), LuaHookMask.Count, 1000);
        Assert.Throws<LuaExitException>(() => lua.Run($"n = 0 while true do n = n + 1 {start} end"));
        Assert.InRange(lua.Engine.Globals[lua.Engine.CreateString("n")].AsNumber(), 1, 2);
    }

    [Fact]
    public void A_hook_set_before_continuing_with_call_then_takes_effect()
    {
        var lua = new Lua();
        var budget = lua.Engine.CreateFunction("budget", (ref c) =>
        {
            c.ThrowError("instruction budget exhausted");
            return 0;
        });
        lua.Engine.Globals[lua.Engine.CreateString("limited")] = lua.Engine.CreateFunction("limited", (ref c) =>
        {
            c.SetHook(budget, LuaHookMask.Count, 1000);
            return c.CallThen(c[0], [], static (ref LuaCallContext c, bool ok, int n) => n);
        });
        Assert.Equal("false\tinstruction budget exhausted\n", lua.Run("""
            print(pcall(limited, function() while true do end end))
            """).Replace("test:1: ", "", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("local t = setmetatable({}, { __newindex = arm }) t.limit = 1000")]
    [InlineData("local t = setmetatable({}, { __index = arm }) local _ = t.limit")]
    [InlineData("local t = setmetatable({}, { __add = arm }) local _ = t + 1")]
    [InlineData("local t = setmetatable({}, { __concat = arm }) local _ = t .. 'x'")]
    [InlineData("local t = setmetatable({}, { __lt = arm }) if t < t then end")]
    public void A_hook_set_by_a_host_metamethod_takes_effect(string arm)
    {
        var lua = new Lua();
        var budget = lua.Engine.CreateFunction("budget", (ref c) =>
        {
            c.ThrowError("instruction budget exhausted");
            return 0;
        });
        lua.Engine.Globals[lua.Engine.CreateString("arm")] = lua.Engine.CreateFunction("arm", (ref c) =>
        {
            c.SetHook(budget, LuaHookMask.Count, 1000);
            return c.Return(false);
        });
        var error = Assert.Throws<LuaException>(() => lua.Run(arm + "\nwhile true do end"));
        Assert.Contains("instruction budget exhausted", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_count_hook_that_re_arms_itself_keeps_counting()
    {
        // Re-arming doesn't change the loop's form, so the loop needn't leave; it reads the new count live.
        var lua = new Lua();
        var fired = 0;
        LuaFunction hook = null!;
        hook = lua.Engine.CreateFunction("hook", (ref c) =>
        {
            if (++fired == 5)
            {
                throw new LuaExitException(0);
            }

            c.SetHook(hook, LuaHookMask.Count, 1000);
            return 0;
        });
        lua.Engine.MainThread.SetHook(hook, LuaHookMask.Count, 1000);
        Assert.Throws<LuaExitException>(() => lua.Run("while true do end"));
        Assert.Equal(5, fired);
    }

    // The hook is set in a loop that an error then leaves, through the .NET call pcall(pcall, ...) makes. The loop that
    // goes on after it must still change its form: lines 5 and 6 are its own.
    [Theory]
    [InlineData("pcall(pcall, function() debug.sethook(hook, 'l') error('x') end)")]
    [InlineData("pcall(pcall, function() debug.sethook(hook, 'l') local t = nil; t.x = 1 end)")]
    [InlineData("pcall(pcall, function() pcall(function() debug.sethook(hook, 'l') error('x') end) error('y') end)")]
    public void A_hook_set_before_an_error_reaches_the_loop_that_goes_on(string setAndFail)
    {
        Assert.Equal("5,6,\n", Hooked().Run(
            $$"""
            local lines = ''
            local function hook(_, line) if line > 4 then lines = lines .. line .. ',' end end
            local a
            {{setAndFail}}
            a = 1
            debug.sethook()
            print(lines)
            """));
    }

    [Fact]
    public void An_error_raised_in_a_hook_is_caught_where_the_hooked_code_is()
    {
        Assert.Equal("false\tstop\n2\n", Hooked().Run(
            """
            local calls = 0
            print(pcall(function()
              debug.sethook(function() debug.sethook() pcall(error, 'inner') error('stop', 0) end, 'l')
              local x = 1
            end))
            pcall(function() calls = calls + 1 error('x') end)
            pcall(function() calls = calls + 1 error('x') end)
            print(calls)
            """));
    }

    private static Lua Hooked(LuaEngineOptions? options = null)
    {
        var lua = new Lua(options);
        lua.Engine.Open(LuaLibraries.Debug);
        return lua;
    }
}
