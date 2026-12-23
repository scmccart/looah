using System.Text;

namespace Looah.StdLib.Tests;

/// <summary>
/// load's reader function, compiled as it is read: what <c>tests/conformance/base/load-pieces.lua</c> can't record,
/// because the limit or the message is looah's own, and hostile readers (testing R11).
/// </summary>
public sealed class LoadReaderTests
{
    private const string TooBig = "memory allocation error: block too big";

    [Theory]
    [InlineData("return '-- 123456789 123456789 123456789\\n'")] // nothing to compile
    [InlineData("return 'x = 1 '")]
    [InlineData("return 'x'")] // one name that never ends
    [InlineData("n = (n or 0) + 1 return n == 1 and 'x = [[' or 'more '")]
    [InlineData("n = (n or 0) + 1 return n == 1 and '--[[' or 'more '")]
    [InlineData("return 7")]
    [InlineData("return ('x'):rep(600)")]
    public void An_endless_reader_stops_at_the_string_limit(string body)
    {
        var lua = new Lua(new LuaEngineOptions { MaxStringLength = 1000 });
        Assert.Equal($"false\t{TooBig}\n", lua.Run($"print(pcall(load, function() {body} end))"));
        Assert.Equal("1\n", lua.Run("print(load(function() if not done then done = true return 'return 1' end end)())"));
    }

    [Fact]
    public void A_source_as_long_as_the_limit_loads()
    {
        var lua = new Lua(new LuaEngineOptions { MaxStringLength = 1000 });
        Assert.Equal("function\n", lua.Run(
            "local n = 0 print(type(load(function() n = n + 1 if n <= 100 then return '-- 34567.\\n' end end)))"));
    }

    [Fact]
    public void An_endless_reader_stops_at_a_syntax_error_first()
    {
        var lua = new Lua(new LuaEngineOptions { MaxStringLength = 1000 });
        Assert.Equal("nil\t(load):1: '=' expected near 'x'\n", lua.Run("print(load(function() return 'x ' end))"));
    }

    [Fact]
    public void A_binary_chunk_that_never_ends_is_refused_after_its_header()
    {
        var lua = new Lua();
        Assert.Equal("nil\t(load): attempt to load a binary chunk\t12\n", lua.Run(
            "local n = 0 local f, m = load(function() n = n + 1 return '\\27' end) print(f, m, n)"));
        // After an empty first piece, too, where PUC-Rio has already taken the chunk for text and finds a bad symbol.
        Assert.Equal("nil\t(load): attempt to load a binary chunk\n", lua.Run(
            "local n = 0 print(load(function() n = n + 1 return ({ '', '\\27Lua' })[n] end))"));
    }

    [Fact]
    public void A_yield_inside_the_reader_is_refused_as_a_result()
    {
        var lua = new Lua();
        Assert.Equal("true\tnil\tattempt to yield across a .NET call boundary\ndead\n", lua.Run("""
            local co = coroutine.create(function()
              return load(function() coroutine.yield() return 'return 1' end)
            end)
            print(coroutine.resume(co))
            print(coroutine.status(co))
            """));
    }

    // Every level nests a load in the reader of the one before, from as deep in the parser as it goes: the nesting
    // limit or the stack guard stops it, on a thread as small as a host may use, and the engine still works. How many
    // parentheses fit on the small thread depends on how far the JIT has optimised the parser (D-067), so 150 may stop
    // the first load there; 20 always fit, so loads must nest.
    [Theory]
    [InlineData(256 * 1024, 150, false)]
    [InlineData(256 * 1024, 20, true)]
    [InlineData(1024 * 1024, 150, true)]
    public void Loads_inside_readers_stop_at_the_nesting_limit(int stackSize, int parentheses, bool mustNest)
    {
        var output = "";
        var thread = new Thread(
            () =>
            {
                var lua = new Lua();
                output = lua.Run($$"""
                    local depth, deepest = 0, 0
                    local function reader()
                      depth = depth + 1
                      deepest = math.max(deepest, depth)
                      local n = 0
                      local f, message = load(function()
                        n = n + 1
                        if n == 1 then return "return " .. ("("):rep({{parentheses}}) end
                        return reader()
                      end)
                      depth = depth - 1
                      error(message, 0)
                    end
                    local f, message = load(reader)
                    print(f, message, deepest > 1, deepest < 1000)
                    print(load("return 'alive'")())
                    """);
            },
            stackSize);
        thread.Start();
        thread.Join();
        var nested = mustNest ? "true" : "(true|false)";
        Assert.Matches($"^nil\t[^\n]*(C stack overflow|too many syntax levels)[^\n]*\t{nested}\ttrue\nalive\n$", output);
    }

    [Fact]
    public void A_reader_may_collect_change_hooks_and_load_other_chunks()
    {
        var lua = new Lua();
        lua.Engine.Open(LuaLibraries.Debug);
        Assert.Equal("6\n", lua.Run("""
            local n, pieces = 0, { "return ", "1 + ", "2 + ", "3" }
            print(load(function()
              n = n + 1
              collectgarbage()
              debug.sethook(function() end, "", n)
              assert(load("return " .. n)() == n)
              return pieces[n]
            end)())
            debug.sethook()
            """));
    }

    [Fact]
    public void A_host_exception_in_the_reader_is_its_error()
    {
        var lua = new Lua();
        var failure = new InvalidOperationException("host");
        lua.Engine.Globals[lua.Engine.CreateString("fail")] =
            lua.Engine.CreateFunction("fail", (ref LuaCallContext c) => throw failure);
        var results = new LuaValue[2];
        Assert.Equal(2, lua.Engine.Call(lua.Compile("return load(fail)"), [], results));
        Assert.True(results[0].IsNil);
        Assert.Same(failure, results[1].AsUserdata().Value);
    }

    [Fact]
    public void An_exit_in_the_reader_ends_the_script()
    {
        var lua = new Lua();
        lua.Engine.Globals[lua.Engine.CreateString("exit")] =
            lua.Engine.CreateFunction("exit", static (ref LuaCallContext c) => throw new LuaExitException(3));
        Assert.Equal(3, Assert.Throws<LuaExitException>(() => lua.Run("load(exit) print('not reached')")).Code);
        Assert.Equal("", lua.Output);
    }
}
