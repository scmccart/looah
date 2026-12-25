namespace Looah.StdLib.Tests;

/// <summary>
/// The debug library's scenarios that the recorded corpus (tests/conformance/debug) can't show: what looah decides
/// apart from PUC-Rio, and what it keeps fixed (add-debug-and-package-libraries D5, spec debug-library).
/// </summary>
public sealed class DebugLibraryTests
{
    private static Lua WithDebug()
    {
        var lua = new Lua();
        lua.Engine.Open(LuaLibraries.Debug);
        return lua;
    }

    [Fact]
    public void The_safe_set_has_no_debug_library()
    {
        Assert.Equal("nil\n", new Lua().Run("print(debug)"));
        Assert.DoesNotContain(LuaLibraries.Debug, LuaLibraries.Safe);
    }

    [Fact]
    public void There_is_no_console()
    {
        Assert.Equal("nil\n", WithDebug().Run("print(debug.debug)"));
    }

    [Fact]
    public void The_spec_scenarios_hold()
    {
        var lua = WithDebug();
        lua.Engine.Call(lua.Compile(
            "local function f() return debug.getinfo(1, 'nSlu') end local i = f() print(i.name, i.namewhat, i.what, i.source, i.currentline, i.linedefined, i.nups)",
            "=(command line)"));
        Assert.Equal("f\tlocal\tLua\t=(command line)\t1\t1\t0\n", lua.Output);
        Assert.Equal("nil\n", lua.Run("print(debug.getinfo(1000))"));
        Assert.Equal("x\t5\n", lua.Run("local x = 5 print(debug.getlocal(1, 1))"));
        Assert.Equal("n\t10\n", lua.Run("local n = 1 local function f() return n end print(debug.setupvalue(f, 1, 10), f())"));
    }

    // A constructor's table sits in a temporary while a call inside it runs; overwriting it would hand SETLIST a
    // non-table, a fault inside looah that pcall must not see as a Lua error. Temporaries can be read, not written.
    [Fact]
    public void A_temporary_can_be_read_but_not_written()
    {
        var lua = WithDebug();
        Assert.Equal("(*temporary)\tnil\tok\t3\n", lua.Run("""
            local seen, wrote
            local function g()
              seen = debug.getlocal(2, 1)
              for i = 1, 10 do wrote = wrote or debug.setlocal(2, i, 'x') end
              return 3
            end
            local ok, t = pcall(function() return {1, 2, g()} end)
            print(seen, wrote, ok and 'ok' or t, #t)
            """));
    }

    [Fact]
    public void A_traceback_message_past_the_string_limit_is_refused()
    {
        var lua = new Lua(new LuaEngineOptions { MaxStringLength = 1000 });
        lua.Engine.Open(LuaLibraries.Debug);
        lua.Engine.Open(LuaLibraries.String);
        Assert.Contains("string length overflow", lua.Run(
            "local s = string.rep('x', 400) print(pcall(debug.traceback, s, s, s))"));
    }

    [Fact]
    public void Setfenv_takes_no_level()
    {
        var lua = WithDebug();
        Assert.Equal("false\t'setfenv' cannot change environment of given object\n", lua.Run("print(pcall(debug.setfenv, 0, {}))"));
        Assert.Equal("true\n", lua.Run("print(debug.getfenv(print) == _G)"));
    }

    // Divergences from PUC-Rio, decided in looah: userdata have no environments, and .NET functions keep theirs.
    [Fact]
    public void Only_Lua_functions_and_threads_have_changeable_environments()
    {
        var lua = WithDebug();
        lua.Engine.Globals[lua.Engine.CreateString("ud")] = lua.Engine.CreateUserdata(new object());
        Assert.Equal("nil\n", lua.Run("print(debug.getfenv(ud))"));
        Assert.Equal("false\t'setfenv' cannot change environment of given object\n", lua.Run("print(pcall(debug.setfenv, print, {}))"));
        Assert.Equal("false\t'setfenv' cannot change environment of given object\n", lua.Run("print(pcall(debug.setfenv, ud, {}))"));
    }

    // A divergence: PUC-Rio's traceback has the callback and its error too. Here a call from .NET drops its frames as the
    // error leaves it, so what is left of the coroutine starts at the .NET function that made the call.
    [Fact]
    public void A_coroutine_that_failed_in_a_callback_keeps_the_frames_below_it()
    {
        var lua = WithDebug();
        Assert.Equal(
            "test:1: stop\nstack traceback:\n\t[C]: in function 'gsub'\n\ttest:1: in function <test:1>\n",
            lua.Run("local co = coroutine.create(function() string.gsub('a', 'a', function() error('stop') end) end) print(select(2, coroutine.resume(co))) print(debug.traceback(co))"));
    }

    // PUC-Rio writes a C function's arguments too; here they are read-only, as every temporary is (D-075).
    [Fact]
    public void A_NET_frame_s_arguments_can_be_read_but_not_written()
    {
        var lua = WithDebug();
        Assert.Equal("(*temporary)\t0\n", lua.Run("print(debug.getlocal(0, 1))"));
        Assert.Equal("nil\n", lua.Run("print(debug.setlocal(0, 1, 1))"));
        Assert.Equal("nil\tkept\n", lua.Run("""
            local wrote
            local s = string.gsub("kept", "k", function(c) wrote = debug.setlocal(2, 1, "changed") return c end)
            print(wrote, s)
            """));
    }

    [Fact]
    public void Load_s_buffer_is_not_among_its_arguments()
    {
        // load pushes its buffer as a userdata while it calls the reader: no script may reach it.
        var lua = WithDebug();
        Assert.Equal("function\tnil\tnil\tnil\tnil\n", lua.Run("""
            local seen = {}
            local done
            load(function()
              if done then return nil end
              done = true
              for i = 1, 5 do seen[i] = type(select(2, debug.getlocal(2, i))) end
              return "x = 1"
            end)
            for i = 1, 5 do if seen[i] == "nil" then seen[i] = nil end end
            print(seen[1], seen[2], seen[3], seen[4], seen[5])
            """));
    }

    [Fact]
    public void Type_metatables_belong_to_the_engine()
    {
        var one = WithDebug();
        var two = WithDebug();
        one.Run("debug.setmetatable(1, {__index = function() return 'one' end})");
        Assert.Equal("one\n", one.Run("print((1).x)"));
        Assert.Equal("false\ttest:1: attempt to index a number value\n", two.Run("print(pcall(function() return (1).x end))"));
    }

    [Fact]
    public void Each_engine_has_its_own_registry()
    {
        var one = WithDebug();
        var two = WithDebug();
        one.Run("debug.getregistry().x = 1");
        Assert.Equal("1\tnil\n", one.Run("print(debug.getregistry().x, next(debug.getregistry(), 'x'))"));
        Assert.Equal("nil\n", two.Run("print(next(debug.getregistry()))"));
    }

    [Fact]
    public void A_negative_traceback_level_is_bounded()
    {
        var lua = WithDebug();
        var lines = lua.Run("print(debug.traceback('m', -1000000))").Split('\n');
        // m, the header, the 100 lost levels at most, traceback, the main chunk, [C], and print's newline.
        Assert.Equal(100 + 6, lines.Length);
        Assert.Equal("\t(tail call): ?", lines[2]);
    }

    [Fact]
    public void Traceback_keeps_a_message_that_is_not_UTF8()
    {
        var lua = WithDebug();
        var result = lua.Engine.Call(lua.Compile("return debug.traceback('\\255', 1)"));
        Assert.Equal((byte)0xFF, result.AsString().AsSpan()[0]);
    }

    [Fact]
    public void Traceback_is_capped_by_the_string_length()
    {
        var lua = new Lua(new LuaEngineOptions { MaxStringLength = 1000 });
        lua.Engine.Open(LuaLibraries.Debug);
        Assert.Equal("false\tstring length overflow\n", lua.Run("print(pcall(debug.traceback, string.rep('x', 999)))"));
    }

    [Fact]
    public void Upvalueid_is_one_userdata_per_variable_across_1000_closures()
    {
        // add-luajit-extensions D4: 1,000 closures sharing one variable give one id; 1,000 with their own give 1,000.
        var lua = WithDebug();
        Assert.Equal("1\t1000\ttrue\n", lua.Run("""
            local shared = 0
            local same, own = {}, {}
            for i = 1, 1000 do
              same[i] = function() return shared end
              own[i] = function() return i end
            end
            local function count(fs)
              local seen, n = {}, 0
              for _, f in ipairs(fs) do
                local id = debug.upvalueid(f, 1)
                if not seen[id] then seen[id] = true n = n + 1 end
              end
              return n
            end
            print(count(same), count(own), rawequal(debug.upvalueid(same[1], 1), debug.upvalueid(same[1000], 1)))
            """));
    }

    [Fact]
    public void Upvalueid_s_cache_keeps_no_variable_alive()
    {
        // The cache is weak (D6): a variable whose closures are gone is collected with its id.
        var lua = WithDebug();
        var weak = Collectable(lua);
        lua.Engine.Collect();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(weak.TryGetTarget(out _));

        static WeakReference<LuaFunction> Collectable(Lua lua)
        {
            var f = (LuaFunction)lua.Engine.Call(lua.Compile("local x = {} local f = function() return x end debug.upvalueid(f, 1) return f")).AsObject()!;
            Assert.NotNull(f.GetUpvalueIdentity(1));
            return new WeakReference<LuaFunction>(f);
        }
    }

    [Fact]
    public void Upvaluejoin_shares_the_variable_both_ways()
    {
        var lua = WithDebug();
        Assert.Equal("2\t2\ttrue\n", lua.Run("""
            local a, b = 1, 2
            local function f() return a end
            local function g() return b end
            local function setg(v) b = v end
            debug.upvaluejoin(f, 1, g, 1)
            local before = f()
            setg(2)
            print(before, f(), debug.upvalueid(f, 1) == debug.upvalueid(setg, 1))
            """));
    }
}
