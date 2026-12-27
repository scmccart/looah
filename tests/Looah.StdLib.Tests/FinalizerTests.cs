using System.Runtime.CompilerServices;

namespace Looah.StdLib.Tests;

/// <summary>
/// When the host has the <c>__gc</c> of userdata run, and what contains it (userdata-finalizers; D-097). What scripts see is
/// in <c>conformance/base/finalizers.lua</c>. The tests collect themselves, so .NET's timing doesn't matter.
/// </summary>
[Collection(nameof(ProcessCollections))]
public sealed class FinalizerTests
{
    private const string Proxy = "function proxy(gc) local p = newproxy(true) getmetatable(p).__gc = gc return p end n = 0 ";

    private readonly List<LuaException> _errors = [];

    // With the globals proxy(gc), which makes one, n, which is 0, and collect(), which calls Collect.
    private static Lua New(LuaEngineOptions? options = null)
    {
        var lua = new Lua(options);
        Run(lua, Proxy);
        lua.Set("collect", lua.Engine.CreateFunction("collect", static (ref LuaCallContext _) =>
        {
            Collect();
            return 0;
        }));
        return lua;
    }

    // Not inlined, so that nothing of the script is left on this thread's stack.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(Lua lua, string source) => lua.Engine.Call(lua.Compile(source));

    private static double Number(Lua lua, string name) => lua.Engine.Globals[lua.Engine.CreateString(name)].AsNumber();

    // Has .NET find the garbage, as it may at any time, and run its finalizers. No Lua runs.
    private static void Collect()
    {
        for (var i = 0; i < 2; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    [Fact]
    public void A_handler_waits_for_the_host()
    {
        var lua = New();
        Run(lua, "proxy(function() n = n + 1 end)");
        Collect();
        Assert.Equal(0, Number(lua, "n"));
        lua.Engine.RunFinalizers();
        Assert.Equal(1, Number(lua, "n"));
        Collect();
        lua.Engine.RunFinalizers();
        Assert.Equal(1, Number(lua, "n"));
    }

    [Fact]
    public void Collect_and_the_scheduler_run_handlers()
    {
        var lua = New();
        var scheduler = new LuaScheduler(lua.Engine);
        const string Drop = "proxy(function() n = n + 1 end)";
        Run(lua, Drop);
        lua.Engine.Collect();
        Assert.Equal(1, Number(lua, "n"));
        Run(lua, Drop);
        Collect();
        scheduler.Tick(0);
        Assert.Equal(2, Number(lua, "n"));
        Run(lua, Drop);
        Collect();
        scheduler.RunPending();
        Assert.Equal(3, Number(lua, "n"));
    }

    [Fact]
    public void A_handler_runs_on_the_hosts_thread()
    {
        var lua = New();
        var thread = 0;
        lua.Set("note", lua.Engine.CreateFunction("note", (ref LuaCallContext _) =>
        {
            thread = Environment.CurrentManagedThreadId;
            return 0;
        }));
        Run(lua, "proxy(note)");
        Collect();
        lua.Engine.RunFinalizers();
        Assert.Equal(Environment.CurrentManagedThreadId, thread);
    }

    // As 5.1, which runs handlers while a script allocates.
    [Fact]
    public void A_script_that_makes_many_runs_them_as_it_goes()
    {
        var lua = New();
        Run(lua, """
            local function gc() n = n + 1 end
            local function drop() for i = 1, 10 do proxy(gc) end end
            drop()
            collect()
            before = n
            proxy(gc)
            after = n
            """);
        Assert.Equal(0, Number(lua, "before"));
        Assert.InRange(Number(lua, "after"), 9, 10);   // the last may still be in a register
    }

    [Fact]
    public void Handlers_that_make_more_end()
    {
        var lua = New();
        Run(lua, "proxy(function(p) n = n + 1 for i = 1, 2 do newproxy(p) end end)");
        for (var i = 1; i <= 3; i++)
        {
            lua.Engine.Collect();
            Assert.Equal((1 << i) - 1, Number(lua, "n"));
        }
    }

    [Fact]
    public void An_instruction_budget_ends_a_handler()
    {
        var lua = New();
        Run(lua, "proxy(function() while true do end end)");
        Collect();
        lua.Engine.MainThread.SetHook(
            lua.Engine.CreateFunction("budget", static (ref LuaCallContext c) => c.Raise(c.Engine.CreateString("too long"))),
            LuaHookMask.Count,
            1000);
        Assert.Equal("too long", Assert.Throws<LuaException>(lua.Engine.RunFinalizers).Message);
    }

    [Fact]
    public void Without_HandlerError_the_host_gets_the_error_and_the_rest_wait()
    {
        var lua = New();
        Run(lua, "for i = 1, 3 do proxy(function() n = n + 1 if i == 2 then error('oops', 0) end end) end");
        Collect();
        Assert.Equal("oops", Assert.Throws<LuaException>(lua.Engine.RunFinalizers).Message);
        Assert.Equal(2, Number(lua, "n"));
        lua.Engine.RunFinalizers();
        Assert.Equal(3, Number(lua, "n"));
    }

    [Fact]
    public void HandlerError_gets_the_errors_and_the_rest_run()
    {
        var lua = New(new LuaEngineOptions { HandlerError = _errors.Add });
        Run(lua, "for i = 1, 3 do proxy(function() n = n + 1 error(i, 0) end) end");
        Collect();
        lua.Engine.RunFinalizers();
        Assert.Equal(["3", "2", "1"], _errors.Select(static e => e.Message));

        // collectgarbage has a caller, which gets it.
        Assert.Equal("false\toops\n", lua.Run("proxy(function() error('oops', 0) end) print(pcall(collectgarbage))"));
        Assert.Equal(3, _errors.Count);
    }

    [Fact]
    public void An_error_while_a_script_runs_is_the_scripts()
    {
        var lua = New();
        Assert.Equal("false\toops\nstill fine\n", lua.Run("""
            local function drop() for i = 1, 3 do proxy(function() error('oops', 0) end) end end
            drop()
            collect()
            print(pcall(function() newproxy(true) return 1 end))
            print('still fine')
            """));
    }

    [Fact]
    public void Disposing_runs_none_then_or_later()
    {
        var lua = New();
        Run(lua, "proxy(function() n = n + 1 end) kept = proxy(function() n = n + 1 end)");
        Collect();
        lua.Engine.Dispose();
        lua.Engine.RunFinalizers();
        Assert.Equal(0, Number(lua, "n"));
    }

    [Fact]
    public void A_handler_may_dispose_the_engine()
    {
        var lua = New();
        lua.Set("dispose", lua.Engine.CreateFunction("dispose", static (ref LuaCallContext c) =>
        {
            c.Engine.Dispose();
            return 0;
        }));
        Run(lua, "for i = 1, 3 do proxy(function() n = n + 1 dispose() end) end");
        Collect();
        lua.Engine.RunFinalizers();
        Assert.Equal(1, Number(lua, "n"));
    }

    // Each proxy leads to 256 KB, and the limit is 8 MB. All of a batch are found dead at once, more than the limit.
    private const string Heavy = """
        local function heavy(gc) local t = {} for i = 1, 1e4 do t[i] = i end getmetatable(proxy(gc)).t = t end
        """;

    [Fact]
    public void What_a_script_dropped_doesnt_count_while_it_waits()
    {
        var lua = New(new LuaEngineOptions { MaxMemory = 8 << 20 });
        Run(lua, Heavy + " for batch = 1, 3 do for i = 1, 100 do heavy(function() n = n + 1 end) end collect() end");
        lua.Engine.Collect();
        Assert.Equal(300, Number(lua, "n"));
    }

    [Fact]
    public void What_a_handler_drops_counts_until_it_ends()
    {
        var lua = New(new LuaEngineOptions { MaxMemory = 8 << 20 });
        Run(lua, Heavy + " proxy(function() for i = 1, 1000 do n = i heavy(print) if i % 10 == 0 then collect() end end end)");
        Collect();
        Assert.Equal("not enough memory", Assert.Throws<LuaException>(lua.Engine.RunFinalizers).Message);
        Assert.InRange(Number(lua, "n"), 30, 200);
    }

    // At each measurement the data is garbage, or under a userdata that waits. It goes even if the script gets the handler's
    // own error, which isn't replaced.
    [Theory]
    [InlineData("getmetatable(proxy(gc)).data = getmetatable(p).data", "not enough memory")]
    [InlineData("getmetatable(proxy(gc)).data = getmetatable(p).data error('oops', 0)", "oops")]
    [InlineData("local spare = table.remove(spares) if spare then getmetatable(spare).data = getmetatable(p).data end", "not enough memory")]
    public void What_handlers_pass_on_counts(string pass, string error)
    {
        var lua = New(new LuaEngineOptions { MaxMemory = 8 << 20 });
        var before = GC.GetTotalMemory(forceFullCollection: true);
        Run(lua, $$"""
            spares = {}
            local function gc(p) {{pass}} end
            for i = 1, 5000 do spares[i] = proxy(gc) end
            for i = 1, 200 do
              local _, message = pcall(function()
                getmetatable(proxy(gc)).data = ('x'):rep(1e6) .. i
                if i % 4 == 0 then collect() end
              end)
              if message == '{{error}}' then n = n + 1 end
            end
            """);
        Assert.InRange(GC.GetTotalMemory(forceFullCollection: true) - before, long.MinValue, 40 << 20);
        Assert.InRange(Number(lua, "n"), 1, 200);
        GC.KeepAlive(lua);
    }

    // Dropping what waits must not turn an exit into an error, which a script can catch.
    [Fact]
    public void What_handlers_pass_on_doesnt_hide_an_exit()
    {
        var lua = New(new LuaEngineOptions { MaxMemory = 8 << 20 });
        var exits = 0;
        lua.Set("exit", lua.Engine.CreateFunction("exit", (ref LuaCallContext _) =>
        {
            exits++;
            throw new LuaExitException(1);
        }));
        var before = GC.GetTotalMemory(forceFullCollection: true);
        Run(lua, """
            local function gc(p) getmetatable(proxy(gc)).data = getmetatable(p).data exit() end
            function step(i)
              pcall(function()
                getmetatable(proxy(gc)).data = ('x'):rep(1e6) .. i
                if i % 4 == 0 then collect() end
              end)
            end
            """);
        var step = lua.Compile("n = n + 1 step(n)");
        var reached = 0;
        for (var i = 0; i < 200; i++)
        {
            try
            {
                lua.Engine.Call(step);
            }
            catch (LuaExitException)
            {
                reached++;
            }
        }

        Assert.InRange(exits, 1, 200);
        Assert.Equal(exits, reached);
        Assert.InRange(GC.GetTotalMemory(forceFullCollection: true) - before, long.MinValue, 40 << 20);
        GC.KeepAlive(lua);
    }

    // The first pass starts with one that is light. Its handler drops what the script had, more than the limit in all, and
    // .NET finds that during the pass. Then an error leaves some waiting while .NET finds more.
    [Fact]
    public void Garbage_found_late_is_no_growth()
    {
        var lua = New(new LuaEngineOptions { MaxMemory = 8 << 20 });
        Run(lua, Heavy + """

            local function work() for i = 1, 100 do local t = {} for j = 1, 1e4 do t[j] = j end end end
            local function count() n = n + 1 end
            local function fill(metatables)
              for i = 1, 20 do local t = {} for j = 1, 1e4 do t[j] = j end metatables[i].t = t end
            end
            local users = { {}, {} }
            for u = 1, 2 do for i = 1, 20 do users[u][i] = proxy(count) end end
            local metatables = { {}, {} }
            for u = 1, 2 do for i = 1, 20 do metatables[u][i] = getmetatable(users[u][i]) end end
            proxy(function()
              collect()
              work()
              n = n + 1
            end)
            collect()          -- the light one waits; no .NET call that would run it from here on
            for u = 1, 2 do
              fill(metatables[u])
              users[u], metatables[u] = nil
            end
            newproxy(true)
            work()
            proxy(count)
            proxy(function() error('oops', 0) end)
            assert(not pcall(collectgarbage))
            work()
            for i = 1, 40 do heavy(count) end
            collect()
            work()
            """);
        lua.Engine.Collect();
        Assert.Equal(82, Number(lua, "n"));
    }

    // collectgarbage looks at what waits before and after its pass. All of it counts in the second look, but not from then on.
    [Fact]
    public void Garbage_found_after_a_look_is_no_growth()
    {
        var lua = New(new LuaEngineOptions { MaxMemory = 8 << 20 });
        Run(lua, Heavy + """

            local function count() n = n + 1 end
            local function fill(metatables)
              for i = 1, 20 do local t = {} for j = 1, 1e4 do t[j] = j end metatables[i].t = t end
            end
            local users, metatables = {}, {}
            for i = 1, 20 do users[i] = proxy(count) metatables[i] = getmetatable(users[i]) end
            local others = {}
            for i = 1, 20 do others[i] = {} end
            fill(metatables)                   -- 5 MB, in use
            for i = 1, 8 do heavy(count) end   -- 2 MB to look at
            collectgarbage()
            users, metatables = nil
            collect()                          -- the 5 MB wait, and no .NET call runs them from here on
            fill(others)                       -- 5 MB more
            """);
        lua.Engine.Collect();
        Assert.Equal(28, Number(lua, "n"));
    }

    // A handler has one turn. One that couldn't nest would have an error use it up.
    [Fact]
    public void None_run_without_room_to_nest()
    {
        var lua = New(new LuaEngineOptions { HandlerError = _errors.Add });
        Run(lua, """
            for i = 1, 3 do proxy(function() n = n + 1 end) end
            local function nest()
              if not pcall(string.gsub, 'x', 'x', nest) then
                collect()
                newproxy(true)
                assert(n == 0)
              end
            end
            nest()
            """);
        lua.Engine.Collect();
        Assert.Equal(3, Number(lua, "n"));
        Assert.Empty(_errors);
    }

    // The loop calls nothing, so no handler can run. It adds 256 KB at a time through metatables that it then lets go.
    [Fact]
    public void What_a_loop_without_calls_adds_counts()
    {
        var lua = New(new LuaEngineOptions { MaxMemory = 8 << 20 });
        Run(lua, "metatables = {} for i = 1, 400 do metatables[i] = getmetatable(proxy(function() end)) end");
        Collect();
        Assert.Equal("not enough memory", Assert.Throws<LuaException>(() => Run(lua, """
            for i = 1, 400 do
              local t = {}
              for j = 1, 1e4 do t[j] = j end
              metatables[i].t = t
              metatables[i] = nil
              n = n + 1
            end
            """)).Message);
        Assert.InRange(Number(lua, "n"), 30, 200);
    }

    // The memory of the loop's tables is measured, which asks for the handlers. A store to a table with a metatable is where
    // they can run, in every tier, though the key is there and no metamethod is called.
    [Theory]
    [InlineData("object.x = i")]
    [InlineData("x = i")]
    public void A_store_to_a_table_with_a_metatable_lets_handlers_run(string store)
    {
        var lua = New(new LuaEngineOptions { MaxMemory = 16_000_000 });
        Run(lua, "x = 0 object = setmetatable({ x = 0 }, {}) setmetatable(_G, {}) for i = 1, 2 do proxy(function() n = n + 1 end) end");
        Collect();
        Run(lua, $$"""
            local i = 0
            while n == 0 and i < 3e6 do
              local t = { i, i, i, i, i, i, i, i }
              {{store}}
              i = i + 1
            end
            rounds = i
            """);
        Assert.InRange(Number(lua, "rounds"), 1, 3e6 - 1);
        Assert.Equal(2, Number(lua, "n"));
    }

    // All wait, and their weak keys still give them. Each gets 256 KB, and the limit is 8 MB, for what a handler adds before
    // the first measurement and again after it. While no handler runs, the measurement has them run, so none keeps its table.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void What_is_added_to_userdata_that_wait_is_bounded(bool byHandler)
    {
        var lua = New(new LuaEngineOptions { MaxMemory = 8 << 20 });
        Run(lua, """
            local all = setmetatable({}, { __mode = 'k' })
            handled, filled = 0, true
            function fill()
              handled = handled + 1
              if filled then return end
              filled = true
              for p in pairs(all) do
                local t = {}
                for i = 1, 1e4 do t[i] = i end
                getmetatable(p).t = t
                n = n + 1
              end
            end
            for i = 1, 400 do all[proxy(fill)] = true end
            """);
        Collect();
        Run(lua, "filled = false");   // only now, as .NET may have collected some already, whose handlers have run
        if (byHandler)
        {
            Assert.Equal("not enough memory", Assert.Throws<LuaException>(lua.Engine.RunFinalizers).Message);
            Assert.InRange(Number(lua, "n"), 30, 200);
        }
        else
        {
            Run(lua, "fill()");
            Assert.Equal(401, Number(lua, "handled"));
        }
    }

    [Fact]
    public void A_hosts_userdata_with_a_gc_is_finalized()
    {
        var lua = New();
        Make(lua, setLater: false);
        lua.Engine.Collect();
        Assert.Equal(1, Number(lua, "n"));
        Make(lua, setLater: true);
        lua.Engine.Collect();
        Assert.Equal(2, Number(lua, "n"));

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Make(Lua lua, bool setLater)
        {
            var metatable = lua.Engine.CreateTable();
            var gc = lua.Engine.Call(lua.Compile("return function(u) assert(type(u) == 'userdata') n = n + 1 end"));
            if (setLater)
            {
                lua.Engine.KeepForFinalizer(lua.Engine.CreateUserdata(new object(), metatable));
            }

            metatable[lua.Engine.CreateString("__gc")] = gc;
            if (!setLater)
            {
                lua.Engine.CreateUserdata(new object(), metatable);
            }
        }
    }

    [Fact]
    public void One_given_by_the_debug_library_runs_once()
    {
        var lua = New();
        lua.Engine.Open(LuaLibraries.Debug);
        Run(lua, "local u = newproxy() local m = { __gc = function() n = n + 1 end } debug.setmetatable(u, m) debug.setmetatable(u, m)");
        lua.Engine.Collect();
        lua.Engine.Collect();
        Assert.Equal(1, Number(lua, "n"));
    }

    // The userdata, its weak tables and their handles all die together and come back, many times.
    [Fact]
    public void Weak_tables_work_in_handlers()
    {
        var lua = New();
        Run(lua, """
            local function gc(p)
              local m = getmetatable(p)
              assert(m.keys[p] == m.i and m.values[1] == nil and m.values.s == 's' .. m.i)
              local count = 0
              for k, v in pairs(m.keys) do count = count + v end
              assert(count == m.i)
              m.keys[{}] = 1
              m.values[2] = p
              assert(m.values[2] == p)
              if m.i % 10 == 0 then stored = p end
              n = n + 1
            end
            for i = 1, 1000 do
              local p = proxy(gc)
              local m = getmetatable(p)
              m.i, m.keys, m.values = i, setmetatable({}, { __mode = 'k' }), setmetatable({}, { __mode = 'v' })
              m.keys[p], m.values[1], m.values.s = i, p, 's' .. i
            end
            """);
        for (var i = 0; i < 4; i++)
        {
            lua.Engine.Collect();
        }

        Assert.Equal(1000, Number(lua, "n"));
    }

    // Each handler passes the table on to a new userdata, so it is found dead again and again.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_weak_table_can_come_back_many_times(bool used)
    {
        var lua = New();
        lua.Set("used", used);
        Run(lua, """
            local function gc(p)
              local weak = getmetatable(p).weak
              n = n + 1
              if used then
                assert(weak.first == 1 and weak.n == n)
                weak.n = n + 1
              end
              if n < 20 then getmetatable(proxy(gc)).weak = weak return end
              assert(weak.first == 1 and weak.n == (used and 21 or 1))
              weak.last = {}
              assert(type(weak.last) == 'table')
              local last for k in pairs(weak) do if k == 'last' then last = k end end
              assert(last)
            end
            getmetatable(proxy(gc)).weak = setmetatable({ first = 1, n = 1 }, { __mode = 'k' })
            """);
        for (var i = 0; i < 20; i++)
        {
            lua.Engine.Collect();
        }

        Assert.Equal(20, Number(lua, "n"));
    }

    // Each weak table holds 1 MB. .NET finds a dead userdata in every collection, which may have brought some of them back.
    // So one collection a round: a second would find none.
    [Fact]
    public void Dead_userdata_dont_keep_dead_weak_tables()
    {
        var lua = New(new LuaEngineOptions { MaxMemory = 8 << 20 });
        lua.Set("collect", lua.Engine.CreateFunction("collect", (ref LuaCallContext _) =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            return 0;
        }));
        var before = GC.GetTotalMemory(forceFullCollection: true);
        Run(lua, """
            for i = 1, 100 do
              setmetatable({}, { __mode = 'k' })[{}] = ('x'):rep(1e6) .. i
              proxy(print)
              collect()
            end
            """);
        Assert.InRange(GC.GetTotalMemory(forceFullCollection: false) - before, long.MinValue, 16 << 20);
        GC.KeepAlive(lua);
    }

    // The entry goes at the collection after the handler, or at once if there is none.
    [Theory]
    [InlineData("function() end", 1)]
    [InlineData("nil", 0)]
    public void A_key_leaves_a_weak_table_after_its_handler(string gc, int afterOne)
    {
        var lua = New();
        Run(lua, $"weak = setmetatable({{}}, {{ __mode = 'k' }}) weak[proxy({gc})] = {{}}");
        lua.Engine.Collect();
        Assert.Equal($"{afterOne}\n", lua.Run("local c = 0 for _ in pairs(weak) do c = c + 1 end print(c)"));
        lua.Engine.Collect();
        Assert.Equal("nil\n", lua.Run("print(next(weak))"));
    }

    [Fact]
    public void A_file_that_is_dropped_is_closed()
    {
        var files = new LuaMemoryFileSystem();
        var lua = New();
        lua.Engine.Open(LuaLibraries.Io(files, new LuaIoOptions { MaxOpenFiles = 4 }));
        Assert.Equal("text\n", lua.Run("""
            local function write() io.open('a.txt', 'w'):write('text') end
            write()
            collectgarbage()
            print(io.open('a.txt'):read('*a'))
            """));

        // No collection is asked for here: each opener makes one when no more files may be open.
        Assert.Equal("40\n", lua.Run("""
            local opened = 0
            for i = 1, 10 do
              if io.open('a.txt') then opened = opened + 1 end
              if io.lines('a.txt') then opened = opened + 1 end
              if io.input('a.txt') then opened = opened + 1 end
              if io.tmpfile() then opened = opened + 1 end
            end
            print(opened)
            """));
    }

    [Fact]
    public void Another_handlers_error_doesnt_reach_who_opens_a_file()
    {
        var lua = New(new LuaEngineOptions { HandlerError = _errors.Add });
        lua.Engine.Open(LuaLibraries.Io(new LuaMemoryFileSystem(), new LuaIoOptions { MaxOpenFiles = 2 }));
        Assert.Equal("true\n", lua.Run("""
            io.open('a.txt', 'w'):close()
            local function drop() proxy(function() error('oops', 0) end) io.open('a.txt') io.open('a.txt') end
            drop()
            print(io.type(io.open('a.txt')) == 'file')
            """));
        Assert.Equal("oops", Assert.Single(_errors).Message);
    }

    [Fact]
    public void Without_AllowCollect_a_script_at_the_file_limit_causes_no_collection()
    {
        var files = new LuaMemoryFileSystem();
        var lua = New(new LuaEngineOptions { AllowCollect = false });
        lua.Engine.Open(LuaLibraries.Io(files, new LuaIoOptions { MaxOpenFiles = 2 }));
        lua.Run("io.open('a.txt', 'w'):close() a, b = io.open('a.txt'), io.open('a.txt')");
        var before = GC.CollectionCount(2);
        Assert.Equal("nil\ta.txt: Too many open files\t24\n", lua.Run("print(io.open('a.txt'))"));
        Assert.Equal(before, GC.CollectionCount(2));
    }

    [Fact]
    public void Running_none_allocates_nothing()
    {
        var lua = New();
        lua.Engine.RunFinalizers();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++)
        {
            lua.Engine.RunFinalizers();
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
