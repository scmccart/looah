namespace Looah.StdLib.Tests;

/// <summary>
/// Coroutines where looah goes beyond PUC-Rio 5.1, which refuses these yields (add-coroutines-and-host-calls D2), and
/// the cases its conformance scripts can't show: .NET boundaries, nesting limits and the host API. The corpus
/// (<c>tests/conformance/coroutines</c>) covers the library as PUC-Rio runs it.
/// </summary>
public sealed class CoroutineTests
{
    private const string Boundary = "attempt to yield across a .NET call boundary";

    [Fact]
    public void A_yield_inside_pcall_resumes_and_a_later_error_stops_at_that_pcall()
    {
        Assert.Equal("true\t1\nfalse\tafter resume\ntrue\tend\n", new Lua().Run("""
            local co = coroutine.create(function()
              local ok, e = pcall(function()
                assert(coroutine.isyieldable()) local x = coroutine.yield(1)
                error("after " .. x, 0)
              end)
              print(ok, e)
              return "end"
            end)
            print(coroutine.resume(co))
            print(coroutine.resume(co, "resume"))
            """));
    }

    [Fact]
    public void A_yield_inside_xpcall_keeps_its_handler()
    {
        Assert.Equal("true\twaiting\nfalse\thandled: boom\ntrue\n", new Lua().Run("""
            local co = coroutine.create(function()
              print(xpcall(function()
                assert(coroutine.isyieldable()) coroutine.yield("waiting")
                error("boom", 0)
              end, function(m) return "handled: " .. m end))
            end)
            print(coroutine.resume(co))
            print(coroutine.resume(co))
            """));
    }

    [Fact]
    public void Pcall_can_call_yield_directly()
    {
        Assert.Equal("true\ty\ntrue\tx\n", new Lua().Run("""
            local co = coroutine.wrap(function()
              assert(select(2, pcall(coroutine.isyieldable))) print(pcall(coroutine.yield, "y"))
            end)
            print(true, co())
            co("x")
            """));
    }

    [Fact]
    public void An_index_metamethod_can_yield_and_its_result_completes_the_expression()
    {
        Assert.Equal("asked\tk\n10\n", new Lua().Run("""
            local t = setmetatable({}, { __index = function(_, k) assert(coroutine.isyieldable()) return coroutine.yield(k) end })
            local co = coroutine.wrap(function() return t.k + 1 end)
            print("asked", co())
            print(co(9))
            """));
    }

    [Fact]
    public void A_for_iterator_can_yield_and_the_loop_continues_with_its_results()
    {
        Assert.Equal("yielded\t1\n1\ta\nyielded\t2\n2\tb\nyielded\t3\ndone\n", new Lua().Run("""
            local items = { "a", "b" }
            local function iter(_, i)
              i = i + 1
              assert(coroutine.isyieldable()) coroutine.yield(i)
              if items[i] then return i, items[i] end
            end
            local co = coroutine.wrap(function()
              for i, v in iter, nil, 0 do print(i, v) end
              return "done"
            end)
            while true do
              local r = co()
              if r == "done" then print(r) break end
              print("yielded", r)
            end
            """));
    }

    [Fact]
    public void A_tostring_metamethod_called_by_print_can_yield()
    {
        Assert.Equal("named\nobject\n", new Lua().Run("""
            local o = setmetatable({}, { __tostring = function() assert(coroutine.isyieldable()) return coroutine.yield() end })
            local co = coroutine.wrap(function() print(o) end)
            co()
            print("named")
            co("object")
            """));
    }

    [Fact]
    public void A_yield_through_a_dotnet_call_is_an_error_at_the_yield()
    {
        var lua = new Lua();
        lua.Engine.Globals[lua.Engine.CreateString("through")] = lua.Engine.CreateFunction("through", static (ref LuaCallContext c) =>
        {
            Span<LuaValue> results = new LuaValue[1];
            c.Call(c[0], [], results);
            return c.Return(results[0]);
        });

        Assert.Equal($"false\t{Boundary}\nsuspended? dead\n", lua.Run("""
            local co = coroutine.create(function()
              print(pcall(through, function() assert(not coroutine.isyieldable()) coroutine.yield(1) end))
            end)
            coroutine.resume(co)
            print("suspended? " .. coroutine.status(co))
            """));
    }

    [Fact]
    public void A_yield_outside_a_coroutine_is_an_error()
    {
        Assert.Equal($"false\t{Boundary}\n", new Lua().Run("assert(not coroutine.isyieldable()) print(pcall(coroutine.yield, 1))"));
    }

    [Fact]
    public void Resumes_nested_without_end_stop_with_c_stack_overflow_and_the_engine_still_works()
    {
        var lua = new Lua();
        Assert.Equal("false\tC stack overflow\n3\n", lua.Run("""
            local function deeper()
              local co = coroutine.create(deeper)
              local ok, e = coroutine.resume(co)
              if not ok then return e end
              return e
            end
            print(false, deeper())
            print(1 + 2)
            """));
    }

    [Fact]
    public void A_coroutine_can_be_a_dotnet_function()
    {
        Assert.Equal("true\ttrue\ntrue\tx\ntrue\ty\nfalse\tcannot resume dead coroutine\n", new Lua().Run("""
            print(coroutine.resume(coroutine.create(coroutine.isyieldable)))
            local co = coroutine.create(coroutine.yield)
            print(coroutine.resume(co, "x"))
            print(coroutine.resume(co, "y"))
            print(coroutine.resume(co))
            """));
    }

    [Fact]
    public void Coroutines_interleave()
    {
        Assert.Equal("a1 b1 a2 b2 a3 b3 \n", new Lua().Run("""
            local out = ""
            local function worker(name)
              return coroutine.wrap(function()
                for i = 1, 3 do out = out .. name .. i .. " " assert(coroutine.isyieldable()) coroutine.yield() end
              end)
            end
            local a, b = worker("a"), worker("b")
            for i = 1, 3 do a() b() end
            print(out)
            """));
    }

    [Fact]
    public void Upvalues_shared_with_a_coroutine_stay_shared_after_it_ends()
    {
        Assert.Equal("2\t3\n", new Lua().Run("""
            local get, set
            local co = coroutine.wrap(function()
              local x = 1
              get = function() return x end
              set = function(v) x = v end
              assert(coroutine.isyieldable()) coroutine.yield()
              x = x + 1
            end)
            co()
            co()
            local before = get()
            set(3)
            print(before, get())
            """));
    }

    /// <summary>
    /// Every metamethod and iterator yields, and the script gives the same output as when nothing yields (the design's
    /// "suspending in the middle of every kind of instruction" risk).
    /// </summary>
    [Fact]
    public void Yielding_inside_every_metamethod_kind_changes_nothing_but_the_yields()
    {
        const string script = """
            local Y = ...
            local log = {}
            local function note(s) log[#log + 1] = s end
            local mt = {}
            local function V(n) return setmetatable({ n = n }, mt) end
            mt.__index = function(t, k) Y() return k .. "!" end
            mt.__newindex = function(t, k, v) Y() rawset(t, k, v * 2) end
            mt.__add = function(a, b) Y() return V(a.n + b.n) end
            mt.__sub = function(a, b) Y() return V(a.n - b.n) end
            mt.__mul = function(a, b) Y() return V(a.n * b.n) end
            mt.__div = function(a, b) Y() return V(a.n / b.n) end
            mt.__mod = function(a, b) Y() return V(a.n % b.n) end
            mt.__pow = function(a, b) Y() return V(a.n ^ b.n) end
            mt.__unm = function(a) Y() return V(-a.n) end
            mt.__len = function(a) Y() return 99 end
            mt.__concat = function(a, b)
              Y()
              local x = type(a) == "table" and a.n or a
              local y = type(b) == "table" and b.n or b
              return x .. "~" .. y
            end
            mt.__eq = function(a, b) Y() return a.n == b.n end
            mt.__lt = function(a, b) Y() return a.n < b.n end
            mt.__le = function(a, b) Y() return a.n <= b.n end
            mt.__call = function(self, a) Y() return self.n + a end
            mt.__tostring = function(self) Y() return "V" .. self.n end
            local a, b = V(6), V(3)
            note(a.missing)
            a.k = 5 note(rawget(a, "k"))
            note((a + b).n) note((a - b).n) note((a * b).n) note((a / b).n) note((a % b).n) note((a ^ b).n)
            note((-a).n) note(#a)
            note(a .. b) note("s" .. a .. "t" .. b)
            note(tostring(a == V(6))) note(tostring(a ~= b)) note(tostring(a < b)) note(tostring(a <= b))
            note(tostring(a > b)) note(tostring(a >= b))
            if a < b then note("lt") else note("not lt") end
            if not (a <= b) then note("not le") end
            while V(1) < V(0) do note("never") end
            note(a(10))
            note(tostring(a))
            local function iter(s, i) Y() if i < 3 then return i + 1, i * 10 end end
            for i, v in iter, nil, 0 do note(i .. "=" .. v) end
            for k, v in pairs({ x = 1 }) do Y() note(k .. v) end
            note(select(2, pcall(function() Y() error("e", 0) end)))
            note(select(2, xpcall(function() Y() error("x", 0) end, function(m) return m .. "h" end)))
            local t = setmetatable({}, { __index = function(_, k) Y() return k * 2 end })
            local sum = 0
            for i = 1, 5 do sum = sum + t[i] end
            note(sum)
            return table and nil or (function()
              local s = ""
              for i = 1, #log do s = s .. tostring(log[i]) .. "\n" end
              return s
            end)()
            """;
        var lua = new Lua();
        var chunk = lua.Compile(script);

        // Each Y also checks coroutine.isyieldable (add-luajit-extensions 3.5): false on the main thread, true at every
        // point inside the coroutine where the yield then succeeds.
        var plain = lua.Engine.Call(chunk, lua.Engine.Call(lua.Compile("return function() assert(not coroutine.isyieldable()) end")));

        var thread = lua.Engine.CreateThread(chunk);
        Span<LuaValue> results = new LuaValue[1];
        var yields = 0;
        var yieldingY = lua.Engine.Call(lua.Compile("return function() assert(coroutine.isyieldable()) return coroutine.yield() end"));
        var result = thread.Resume([yieldingY], results);
        while (result.Kind == LuaResumeKind.Yielded)
        {
            yields++;
            result = thread.Resume([], results);
        }

        Assert.True(result.Kind == LuaResumeKind.Completed, result.Error.ToString());
        Assert.Equal(plain.ToString(), results[0].ToString());
        Assert.Equal(35, yields); // one per metamethod call; 5.1 ignores __len on tables
    }

    [Fact]
    public void A_host_resumes_each_frame_and_tells_yields_completion_and_errors_apart()
    {
        var lua = new Lua();
        var function = lua.Compile("local n = ... for i = 1, 3 do assert(coroutine.isyieldable()) n = n + coroutine.yield(i) end return n");
        var thread = lua.Engine.CreateThread(function);
        Span<LuaValue> results = new LuaValue[2];
        Assert.Equal(LuaThreadStatus.Suspended, thread.Status);

        var r = thread.Resume([10], results);
        Assert.Equal((LuaResumeKind.Yielded, 1, 1.0), (r.Kind, r.Count, results[0].AsNumber()));
        r = thread.Resume([1], results);
        Assert.Equal((LuaResumeKind.Yielded, 2.0), (r.Kind, results[0].AsNumber()));
        r = thread.Resume([1], results);
        r = thread.Resume([1], results);
        Assert.Equal((LuaResumeKind.Completed, 1, 13.0), (r.Kind, r.Count, results[0].AsNumber()));
        Assert.Equal(LuaThreadStatus.Dead, thread.Status);

        r = thread.Resume([], results);
        Assert.Equal(LuaResumeKind.Failed, r.Kind);
        Assert.Equal("cannot resume dead coroutine", r.Error.ToString());

        var failing = lua.Engine.CreateThread(lua.Compile("error('bad', 0)"));
        r = failing.Resume([], results);
        Assert.Equal((LuaResumeKind.Failed, "bad"), (r.Kind, r.Error.ToString()));
        Assert.NotNull(r.Exception);
    }

    [Fact]
    public void The_main_thread_cannot_be_resumed_or_yield()
    {
        var lua = new Lua();
        Assert.Equal("nil\n", lua.Run("print(coroutine.running())"));
        // A host function's exception reaches the caller as a Lua error that wraps it (D-028).
        var e = Assert.Throws<LuaException>(() => lua.Engine.Call(lua.Engine.CreateFunction("r", static (ref LuaCallContext c) =>
        {
            c.Resume(c.Thread, []);
            return 0;
        })));
        Assert.IsType<ArgumentException>(e.InnerException);
        Assert.Throws<InvalidOperationException>(() => lua.Engine.Call(lua.Compile("return coroutine.running()")).AsThread());
    }

    [Fact]
    public void An_error_handler_cannot_yield()
    {
        // xpcall's handler runs as a nested call from .NET, so its yield fails, and a failing handler gives this.
        Assert.Equal("false\terror in error handling\nfalse\n", new Lua().Run("""
            local yieldable
            local co = coroutine.wrap(function()
              return xpcall(function() error("x") end, function(m) yieldable = coroutine.isyieldable() coroutine.yield() return m end)
            end)
            print(co())
            print(yieldable)
            """));
    }

    [Fact]
    public void Resume_and_yield_allocate_nothing_when_warm()
    {
        var lua = new Lua();
        var loop = lua.Engine.Call(lua.Compile("""
            local gen = coroutine.wrap(function() local i = 0 while true do i = i + 1 coroutine.yield(i) end end)
            local co = coroutine.create(function(...) while true do coroutine.yield(...) end end)
            return function()
              for i = 1, 100 do gen() coroutine.resume(co, i, i) end
            end
            """));
        lua.Engine.Call(loop);
        lua.Engine.Call(loop);
        var before = GC.GetAllocatedBytesForCurrentThread();
        lua.Engine.Call(loop);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
