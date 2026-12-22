namespace Looah.StdLib.Tests;

/// <summary>
/// The LuaJIT library additions of add-luajit-extensions tasks 3.1, 3.2 and 3.5 that the recorded scripts under
/// <c>tests/conformance/luajit</c> can't show: allocation, the order libraries open in, and the host API.
/// </summary>
public sealed class LuaJitLibraryTests
{
    // Each chunk returns the loop to measure, which makes 10,000 calls (testing R5, design D6).
    [Theory]
    [InlineData("tobit", "bit.tobit(x + 0.5)")]
    [InlineData("tohex", "bit.tohex(255)")]
    [InlineData("tohex(n)", "bit.tohex(-1, -4)")]
    [InlineData("bnot", "bit.bnot(x)")]
    [InlineData("band", "bit.band(x, 0xff, 0x0f)")]
    [InlineData("bor", "bit.bor(x, 1)")]
    [InlineData("bxor", "bit.bxor(x, 3, 5, 7)")]
    [InlineData("lshift", "bit.lshift(x, 3)")]
    [InlineData("rshift", "bit.rshift(-x, 3)")]
    [InlineData("arshift", "bit.arshift(-x, 3)")]
    [InlineData("rol", "bit.rol(x, 7)")]
    [InlineData("ror", "bit.ror(x, 7)")]
    [InlineData("bswap", "bit.bswap(x)")]
    [InlineData("numeric string", "bit.band('255', x)")]
    [InlineData("math.log base", "math.log(x, 2)")]
    [InlineData("isyieldable", "coroutine.isyieldable()")]
    [InlineData("table.move", "table.move(t, 1, 3, 2)")]
    public void Allocates_nothing_when_warm(string name, string call)
    {
        _ = name;
        var lua = new Lua();
        var loop = lua.Engine.Call(lua.Compile($"local t = {{ 1, 2, 3, 4 }} return function() for x = 1, 10000 do {call} end end"));
        lua.Engine.Call(loop);
        lua.Engine.Call(loop);
        var before = GC.GetAllocatedBytesForCurrentThread();
        lua.Engine.Call(loop);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void Filling_a_table_from_table_new_allocates_nothing_beyond_the_table()
    {
        var lua = WithPackage();
        var fill = lua.Engine.Call(lua.Compile("""
            local new = require "table.new"
            return function() local t = new(100, 0) for i = 1, 100 do t[i] = i end return t end
            """));
        var presized = lua.Engine.Call(lua.Compile("return function() return (require 'table.new')(100, 0) end"));
        lua.Engine.Call(fill);
        lua.Engine.Call(presized);
        var before = GC.GetAllocatedBytesForCurrentThread();
        lua.Engine.Call(presized);
        var table = GC.GetAllocatedBytesForCurrentThread() - before;

        before = GC.GetAllocatedBytesForCurrentThread();
        var t = lua.Engine.Call(fill).AsTable();
        Assert.Equal(table, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(100, t.Length);
    }

    [Fact]
    public void Clearing_a_table_of_1000_entries_empties_it_and_it_fills_again()
    {
        Assert.Equal("nil\t0\n1000\t1000\tb\nnil\n", WithPackage().Run("""
            local clear = require "table.clear"
            local t = {}
            for i = 1, 500 do t[i] = i t["k" .. i] = i end
            clear(t)
            print(next(t), #t)
            for i = 1, 1000 do t[i] = i end
            t.a = "b"
            print(#t, t[1000], t.a)
            clear(t)
            print(next(t))
            """));
    }

    [Fact]
    public void Clearing_a_refilled_table_allocates_nothing()
    {
        var lua = WithPackage();
        var loop = lua.Engine.Call(lua.Compile("""
            local clear = require "table.clear"
            local t = {}
            return function()
              for n = 1, 100 do
                for i = 1, 64 do t[i] = i end
                t.x, t.y = 1, 2
                clear(t)
              end
            end
            """));
        lua.Engine.Call(loop);
        lua.Engine.Call(loop);
        var before = GC.GetAllocatedBytesForCurrentThread();
        lua.Engine.Call(loop);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    // design D4: the table library registers table.new and table.clear in package.preload whichever opens first.
    [Fact]
    public void Table_new_and_clear_are_in_preload_whichever_library_opens_first()
    {
        const string script = """
            print(type(package.preload["table.new"]), type(package.preload["table.clear"]), table.new)
            local new = require "table.new"
            print(table.new == new, type(new(4, 4)), require("table.clear") == table.clear)
            """;
        const string expected = "function\tfunction\tnil\ntrue\ttable\ttrue\n";

        Assert.Equal(expected, WithPackage().Run(script));

        var output = new MemoryStream();
        var packageFirst = new LuaEngine(new LuaEngineOptions { Output = new StreamOutput(output) });
        packageFirst.Open(LuaLibraries.Base, LuaLibraries.Package(), LuaLibraries.Table);
        packageFirst.Call(((LuaLoadResult.Loaded)packageFirst.Load(script, "=test")).Function);
        Assert.Equal(expected, System.Text.Encoding.UTF8.GetString(output.ToArray()));
    }

    [Fact]
    public void Without_the_package_library_table_new_is_unreachable()
    {
        Assert.Equal("nil\tnil\tnil\n", new Lua().Run("print(table.new, table.clear, package)"));
    }

    // LuaJIT records bit in package.loaded with the other standard libraries, not in preload (luajit/bit.lua).
    [Fact]
    public void Require_bit_returns_the_global()
    {
        Assert.Equal("true\ttrue\tnil\n", WithPackage().Run("print(require('bit') == bit, package.loaded.bit == bit, package.preload.bit)"));
    }

    [Fact]
    public void Table_new_presizes_no_further_than_its_cap()
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        WithPackage().Run("local t = require('table.new')(2^27, 2^26) t[1] = 1");
        // Presized to the caps, about 16 MiB for the array part: far from the 2 GiB LuaJIT would reserve.
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 64L << 20);
    }

    [Fact]
    public void A_host_function_sees_whether_it_can_yield()
    {
        var lua = new Lua();
        lua.Engine.Globals[lua.Engine.CreateString("can")] = lua.Engine.CreateFunction("can", static (ref LuaCallContext c) => c.Return(c.IsYieldable));
        lua.Engine.Globals[lua.Engine.CreateString("through")] = lua.Engine.CreateFunction("through", static (ref LuaCallContext c) =>
        {
            Span<LuaValue> results = new LuaValue[1];
            c.Call(c[0], [], results);
            return c.Return(results[0]);
        });

        Assert.Equal("false\ttrue\tfalse\tfalse\n", lua.Run("""
            print(can(), coroutine.wrap(can)(), coroutine.wrap(function() return through(can) end)(), through(can))
            """));
    }

    private static Lua WithPackage()
    {
        var lua = new Lua();
        lua.Engine.Open(LuaLibraries.Package());
        return lua;
    }
}
