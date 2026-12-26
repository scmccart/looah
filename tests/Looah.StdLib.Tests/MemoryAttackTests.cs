using System.Runtime.CompilerServices;

namespace Looah.StdLib.Tests;

/// <summary>
/// Scripts that try to use up the host's memory (engine R4, testing R11, D-080): each ends with a catchable "not enough
/// memory", and leaves an engine that works.
/// </summary>
/// <remarks>
/// The tests run beside others in one process, so the budget is small: what an attack does near a limit doesn't depend
/// on how large the limit is.
/// </remarks>
public static class MemoryAttacks
{
    public const string Refused = "not enough memory";

    public const long Budget = 16 << 20;

    /// <summary>Each keeps what it makes in the global <c>hold</c>, so catching the error doesn't free it.</summary>
    private static readonly Dictionary<string, string> Sources = new()
    {
        ["string doubled"] = "hold = 'x' while true do hold = hold .. hold end",
        ["string.rep once"] = "hold = ('x'):rep(2.5e8)",
        ["string.rep"] = "hold = {} for i = 1, 1e9 do hold[i] = ('x'):rep(1e6) end",
        ["gsub"] = "local s = ('x'):rep(1e3) hold = {} for i = 1, 1e9 do hold[i] = s:gsub('x', ('y'):rep(1000)) end",
        ["table.concat"] = "local s = ('x'):rep(1e4) local t = {} for i = 1, 200 do t[i] = s end hold = {} for i = 1, 1e9 do hold[i] = table.concat(t) end",
        ["string.format"] = "hold = {} for i = 1, 1e9 do hold[i] = ('%99d'):format(i) end",
        ["short strings"] = "hold = {} for i = 1, 1e9 do hold[i] = 'k' .. i end",
        ["array"] = "hold = {} for i = 1, 1e9 do hold[i] = i end",
        ["string keys"] = "hold = {} for i = 1, 1e8 do hold['k' .. i] = i end",
        ["number keys"] = "hold = {} for i = 1, 1e9 do hold[i + 0.5] = i end",
        ["small tables"] = "hold = {} for i = 1, 1e9 do hold[i] = {} end",
        ["records"] = "hold = {} for i = 1, 1e9 do hold[i] = { x = i, y = i } end",
        ["nested tables"] = "hold = {} while true do hold = { hold } end",
        ["metatables"] = "hold = {} for i = 1, 1e9 do hold[i] = setmetatable({}, {}) end",
        ["weak tables"] = "hold = {} local m = { __mode = 'k' } for i = 1, 1e9 do hold[i] = setmetatable({}, m) end",
        ["table.new"] = "local new = require 'table.new' hold = {} for i = 1, 1e9 do hold[i] = new(1000, 0) end",
        ["table.new once"] = "hold = require 'table.new'(6e7, 0)",
        ["coroutines"] = """
            local function deep(n) if n > 0 then return 1 + deep(n - 1) end coroutine.yield() return 0 end
            hold = {}
            for i = 1, 1e6 do local co = coroutine.create(deep) coroutine.resume(co, 50) hold[i] = co end
            """,
        ["wraps"] = "hold = {} for i = 1, 1e7 do local f = coroutine.wrap(function() local t = {} coroutine.yield() return t end) f() hold[i] = f end",
        ["a deep stack"] = "local function f(...) hold = coroutine.running() return 1 + f(1, 2, 3, ...) end f()",
        ["closures"] = "hold = {} for i = 1, 1e9 do local a, b = i, i hold[i] = function() return a + b end end",
        ["gmatch iterators"] = "hold = {} for i = 1, 1e9 do hold[i] = (i .. ('x'):rep(1e4)):gmatch('x') end",
        ["newproxy"] = "hold = {} for i = 1, 1e9 do hold[i] = newproxy(true) end",
        ["tostring ids"] = "hold = {} for i = 1, 1e9 do local t = {} tostring(t) hold[i] = t end",
        ["weak values"] = "hold = {} local w = setmetatable({}, { __mode = 'v' }) for i = 1, 1e9 do local t = {} hold[i] = t w[i] = t end",
        ["weak keys"] = "hold = {} local w = setmetatable({}, { __mode = 'k' }) hold[0] = w for i = 1, 1e9 do local k = {} hold[i] = k w[k] = { k } end",
        ["weak keys their values lead to"] = "hold = setmetatable({}, { __mode = 'k' }) for i = 1, 1e9 do local k = {} hold[k] = { k } end",
        ["weak tables their values lead to"] = "hold = {} local m = { __mode = 'k' } for i = 1, 1e9 do local k, w = {}, setmetatable({}, m) w[k] = { k } hold[i] = w end",
        ["upvalue ids"] = "hold = {} for i = 1, 1e9 do local u = i local function f() return u end debug.upvalueid(f, 1) hold[i] = f end",
        ["strings in a weak table"] = "hold = setmetatable({}, { __mode = 'v' }) for i = 1, 1e9 do hold[i] = ('x'):rep(100) .. i end",
        ["loadstring once"] = "local s = ('x=1 '):rep(1e6) hold = assert(loadstring(s))",
        ["loadstring"] = "local s = ('x=1 '):rep(1e4) hold = {} for i = 1, 1e9 do hold[i] = assert(loadstring(s)) end",
        ["chunk names"] = "local s = ('x'):rep(1e6) hold = {} for i = 1, 1e9 do hold[i] = assert(loadstring('return function() end', i .. s))() end",
        ["an endless reader"] = "hold = assert(load(function() return 'x=1 ' end))",
        ["an endless reader of spaces"] = "local s = (' '):rep(1e4) hold = assert(load(function() return s end))",
        ["an endless reader of one string"] = "local first, s = true, ('x'):rep(1e4) hold = assert(load(function() if first then first = false return 'x=[[' end return s end))",
        ["an endless reader of one name"] = "local s = ('x'):rep(1e4) hold = assert(load(function() return s end))",
        ["nested loads"] = """
            local s = (' '):rep(1e6)
            local function nest(d)
              local n = 0
              return assert(load(function()
                n = n + 1
                if n == 1 then return s end
                if d > 0 then nest(d - 1) end
              end))
            end
            hold = nest(100)
            """,
        ["io reads"] = "hold = {} for i = 1, 1e9 do local f = io.open('big') hold[i] = f:read('*a') f:close() end",
        ["open files"] = "hold = {} for i = 1, 1e9 do hold[i] = io.open('big') hold[i]:read(1) end",
        ["io.lines formats"] = "local t = {} for i = 1, 200 do t[i] = 1 end hold = {} local f = io.open('big') for i = 1, 1e9 do hold[i] = f:lines(unpack(t)) end",
        ["module files"] = "hold = {} for i = 1, 1e9 do package.loaded.big = nil hold[i] = require 'big' end",
        ["loadfile"] = "hold = {} for i = 1, 1e9 do hold[i] = assert(loadfile('big.lua')) end",
        ["package.loaded, hidden"] = "local t = package.loaded package.loaded = nil hold = t for i = 1, 1e9 do t[i] = i end",
        ["the debug registry"] = "local r = debug.getregistry() hold = r for i = 1, 1e9 do r[i] = {} end",
        ["file metatable"] = "local m = getmetatable(io.stdout) hold = m for i = 1, 1e9 do m[i] = {} end",
        ["below zero"] = "hold = {} for i = 1, 5e4 do hold[-i] = i end while true do table.insert(hold, -6e4, {}) hold[#hold + 1] = ('x'):rep(1e5) end",
        ["backtracking"] = "local p, s = ('x?'):rep(1.5e5), ('x'):rep(1.5e5) hold = {} while true do hold[#hold + 1] = { s:find(p), (s .. #hold) } end",
    };

    public static TheoryData<string> Names { get; } = [.. Sources.Keys];

    public static string Source(string name) => Sources[name];

    /// <summary>An engine with everything the attacks use, and an upper bound on the files open at once that memory reaches first.</summary>
    internal static Lua Lua(long budget = Budget)
    {
        var lua = new Lua(new LuaEngineOptions { MaxMemory = budget });
        var files = new LuaMemoryFileSystem();
        files.AddFile("big", new byte[1 << 20]);
        files.AddFile("big.lua", ("return '" + new string('x', 1 << 20) + "'").Select(c => (byte)c).ToArray());
        lua.Engine.Open(
            LuaLibraries.Io(files, new LuaIoOptions { MaxOpenFiles = 1_000_000 }),
            LuaLibraries.Package(LuaModuleSources.FromFileSystem(files)),
            LuaLibraries.FileLoading(files),
            LuaLibraries.Debug);
        return lua;
    }

    /// <summary>Runs a chunk whose uncaught error is returned as its message.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static string? Error(Lua lua, string source)
    {
        try
        {
            lua.Run(source);
            return null;
        }
        catch (LuaException e)
        {
            return e.Message;
        }
    }

    /// <summary>What a host does after a refusal: drops the script's data through the API. Later scripts then run.</summary>
    internal static void AssertUsable(Lua lua)
    {
        lua.Engine.Globals[lua.Engine.CreateString("hold")] = LuaValue.Nil;
        Assert.Equal("1000\n", lua.Run("local t = {} for i = 1, 1000 do t[i] = { 'a' .. i } end print(#t)"));
    }
}

public sealed class MemoryAttackTests
{
    [Theory]
    [MemberData(nameof(MemoryAttacks.Names), MemberType = typeof(MemoryAttacks))]
    public void An_attack_is_refused_and_the_engine_still_works(string name)
    {
        var lua = MemoryAttacks.Lua();
        Assert.EndsWith(MemoryAttacks.Refused, MemoryAttacks.Error(lua, MemoryAttacks.Source(name)), StringComparison.Ordinal);
        Assert.InRange(lua.Engine.MeasureMemory(), 0, MemoryAttacks.Budget * 9 / 8);
        MemoryAttacks.AssertUsable(lua);
    }

    // The error is caught where the attack is, so what it holds is still held, and it goes on.
    [Theory]
    [InlineData("array")]
    [InlineData("small tables")]
    [InlineData("string.rep")]
    [InlineData("closures")]
    [InlineData("coroutines")]
    [InlineData("loadstring")]
    [InlineData("an endless reader")]
    public void Catching_the_error_and_going_on_gains_nothing(string name)
    {
        var lua = MemoryAttacks.Lua();
        Assert.Equal("20\ttrue\n", lua.Run($$"""
            local function attack() {{MemoryAttacks.Source(name)}} end
            local refused, message, kept = 0, nil, {}
            local function more() while true do kept = { kept, {} } end end
            pcall(attack)
            local first = hold
            for i = 1, 20 do
              local ok, e = pcall(more)
              if not ok then refused, message = refused + 1, e end
            end
            first, kept, hold = nil, nil, nil
            print(refused, message == "{{MemoryAttacks.Refused}}")
            """));
        Assert.InRange(lua.Engine.MeasureMemory(), 0, MemoryAttacks.Budget * 9 / 8);
        MemoryAttacks.AssertUsable(lua);
    }

    [Theory]
    [InlineData("coroutine", "local co = coroutine.create(attack) print(coroutine.resume(co))")]
    [InlineData("wrap", "print(pcall(coroutine.wrap(attack)))")]
    [InlineData("nested coroutines", "print(coroutine.resume(coroutine.create(function() return error(select(2, coroutine.resume(coroutine.create(attack))), 0) end)))")]
    [InlineData("__index", "local t = setmetatable({}, { __index = attack }) print(pcall(function() return t.x end))")]
    [InlineData("__add", "local t = setmetatable({}, { __add = attack }) print(pcall(function() return t + 1 end))")]
    [InlineData("__concat", "local t = setmetatable({}, { __concat = attack }) print(pcall(function() return t .. 'x' end))")]
    [InlineData("__tostring", "print(pcall(tostring, setmetatable({}, { __tostring = attack })))")]
    [InlineData("table.sort", "print(pcall(table.sort, { 3, 2, 1 }, attack))")]
    [InlineData("gsub replacement", "print(pcall(string.gsub, 'x', 'x', attack))")]
    [InlineData("load reader", "local f, e = load(attack) print(f == nil and false, e)")]
    [InlineData("xpcall handler", "local ok, e = xpcall(attack, function(e) return e end) print(ok, e)")]
    [InlineData("iterator", "print(pcall(function() for _ in attack do end end))")]
    public void It_is_caught_wherever_the_attack_runs(string place, string call)
    {
        Assert.NotEmpty(place);
        foreach (var name in new[] { "small tables", "string.rep" })
        {
            var lua = MemoryAttacks.Lua();
            Assert.Equal($"false\t{MemoryAttacks.Refused}\n", lua.Run($"local function attack() {MemoryAttacks.Source(name)} end {call}"));
            MemoryAttacks.AssertUsable(lua);
        }
    }

    // Ids that lead to their own variables stay for as long as the engine (D-081), so here a host must drop the engine.
    [Fact]
    public void Upvalue_ids_that_keep_themselves_are_refused()
    {
        var lua = MemoryAttacks.Lua();
        Assert.EndsWith(MemoryAttacks.Refused, MemoryAttacks.Error(lua, "for i = 1, 1e9 do local f f = function() return f end debug.setmetatable(debug.upvalueid(f, 1), { f, ('x'):rep(1000) }) end"), StringComparison.Ordinal);
        Assert.InRange(lua.Engine.MeasureMemory(), 0, MemoryAttacks.Budget * 9 / 8);
    }

    [Fact]
    public void Upvalue_ids_of_dropped_variables_make_room()
    {
        var lua = MemoryAttacks.Lua(budget: 8 << 20);
        Assert.Equal("true\n", lua.Run("for i = 1, 3e5 do local f = function() return i end debug.setmetatable(debug.upvalueid(f, 1), { i }) end print(true)"));
    }

    [Fact]
    public void An_error_handler_that_attacks_too_ends_cleanly()
    {
        var lua = MemoryAttacks.Lua();
        lua.Run($"local function attack() {MemoryAttacks.Source("small tables")} end print(xpcall(attack, attack))");
        Assert.StartsWith("false\t", lua.Output, StringComparison.Ordinal);
        MemoryAttacks.AssertUsable(lua);
    }

    [Theory]
    [InlineData("tables", "local s = 0 for i = 1, 1e6 do local t = { x = i, y = i } s = s + t.x end return s")]
    [InlineData("strings", "local n = 0 for i = 1, 3e5 do local s = 'item ' .. i .. ' of many, long enough to miss the cache' n = n + #s end return n")]
    [InlineData("large strings", "local n = 0 for i = 1, 200 do n = n + #('x'):rep(1e6) end return n")]
    [InlineData("arrays", "local n = 0 for i = 1, 20 do local t = {} for j = 1, 1e5 do t[j] = j end n = n + #t end return n")]
    [InlineData("closures", "local s = 0 for i = 1, 1e6 do local f = function() return i end s = s + f() end return s")]
    [InlineData("a queue", "local q = {} for i = 1, 5e5 do q[i] = { i } q[i - 1000] = nil end return 1")]
    [InlineData("wraps", "local n = 0 for i = 1, 1e5 do local f = coroutine.wrap(function(a) n = n + coroutine.yield(a) end) f(1) f(1) end return n")]
    [InlineData("weak keys", "local memo = setmetatable({}, { __mode = 'k' }) for i = 1, 5000 do memo[{}] = ('x'):rep(1e5) end return 1")]
    [InlineData("tostring", "local n = 0 for i = 1, 3e5 do n = n + #tostring({}) end return n")]
    [InlineData("proxies", "for i = 1, 3e5 do newproxy(true) end return 1")]
    [InlineData("chunks", "for i = 1, 2000 do assert(loadstring('return ' .. i .. (' + 1'):rep(100)))() end return 1")]
    [InlineData("prints", "for i = 1, 100 do print(('x'):rep(1e5)) end return 1")]
    public void A_script_may_allocate_far_more_than_the_budget(string what, string source)
    {
        Assert.NotEmpty(what);
        var engine = new LuaEngine(new LuaEngineOptions { MaxMemory = 8 << 20 });
        engine.Open(LuaLibraries.Safe);
        var chunk = Assert.IsType<LuaLoadResult.Loaded>(engine.Load(source, "=churn"));
        Assert.True(engine.Call(chunk.Function).AsNumber() >= 1);
    }
}

/// <summary>What .NET's heap says of the same attacks. It counts the whole process, so these run alone (testing R7).</summary>
[Collection(nameof(ProcessCollections))]
public sealed class MemoryAttackHeapTests
{
    // The budget is an estimate; no attack may find something it counts at much less than it takes.
    [Theory]
    [MemberData(nameof(MemoryAttacks.Names), MemberType = typeof(MemoryAttacks))]
    public void What_an_attack_leaves_is_near_the_budget_and_goes_with_the_engine(string name)
    {
        var before = Heap();
        var (held, engine) = Attack(name, before);
        Assert.InRange(held, 0, MemoryAttacks.Budget * 3 / 2);
        Assert.InRange(Heap() - before, long.MinValue, 4 << 20);
        Assert.False(engine.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (long Held, WeakReference Engine) Attack(string name, long before)
    {
        var lua = MemoryAttacks.Lua();
        Assert.NotNull(MemoryAttacks.Error(lua, MemoryAttacks.Source(name)));
        var held = Heap() - before;
        GC.KeepAlive(lua);
        return (held, new WeakReference(lua.Engine));
    }

    // Three times: the first collection runs the finalizers of userdata, and the second those of weak tables, which wait for
    // a collection without any of the former.
    private static long Heap()
    {
        for (var i = 0; i < 2; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        return GC.GetTotalMemory(forceFullCollection: true);
    }
}
