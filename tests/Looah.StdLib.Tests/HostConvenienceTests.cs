using System.Text;

namespace Looah.StdLib.Tests;

/// <summary>
/// The short ways to run a script and share globals, and what a disposed engine refuses (host-engine-api "Running a script
/// in one call", "Globals by name", "Disposed engine"; D-106).
/// </summary>
public sealed class HostConvenienceTests
{
    private readonly LuaEngine _engine = new Lua().Engine;

    [Fact]
    public void Run_gives_the_first_result()
    {
        Assert.Equal(42, _engine.Run("return 6 * 7, 'more'").AsNumber());
        Assert.True(_engine.Run("x = 1").IsNil);
    }

    [Theory]
    [InlineData("error('no')", "script", "script:1: no")]
    [InlineData("error('no')", "mods/a.lua", "mods/a.lua:1: no")]
    [InlineData("error('no')", "=odd", "=odd:1: no")] // a file's name, not a chunk name
    [InlineData("return return", "a.lua", "a.lua:1: unexpected symbol near 'return'")]
    public void Run_throws_errors_with_the_name(string source, string name, string message) =>
        Assert.Equal(message, Assert.Throws<LuaException>(() => _engine.Run(source, name)).Message);

    [Fact]
    public void LoadOrThrow_loads_as_Load_does_and_throws_what_it_rejects()
    {
        var environment = _engine.CreateTable();
        environment[_engine.CreateString("x")] = 5;
        Assert.Equal(5, _engine.Call(_engine.LoadOrThrow("return x", "=a", environment)).AsNumber());
        Assert.Equal(5, _engine.Call(_engine.LoadOrThrow("return x"u8.ToArray(), "=a", environment)).AsNumber());

        const string Source = "x = = 1";
        var rejected = (LuaLoadResult.Rejected)_engine.Load(Source, "=a");
        Assert.Equal(rejected.Message, Assert.Throws<LuaException>(() => _engine.LoadOrThrow(Source, "=a")).Message);
        Assert.Equal(rejected.Message, Assert.Throws<LuaException>(() => _engine.LoadOrThrow(Encoding.UTF8.GetBytes(Source), "=a")).Message);
        Assert.Equal("a: attempt to load a binary chunk", Assert.Throws<LuaException>(() => _engine.LoadOrThrow("\x1bLua", "=a")).Message);
    }

    [Fact]
    public void A_script_catches_the_error_of_one_that_a_function_runs()
    {
        _engine.SetGlobal("run", _engine.CreateFunction("run", static (ref LuaCallContext c) => c.Return(c.Engine.Run(c.CheckString(0).ToString(), "inner"))));
        Assert.Equal("inner:1: unexpected symbol near '='", _engine.Run("return select(2, pcall(run, '='))").AsString().ToString());
        Assert.Equal("table", _engine.Run("return type(select(2, pcall(run, 'error({})')))").AsString().ToString());
    }

    [Fact]
    public void Globals_convert_both_ways()
    {
        _engine.SetGlobal("n", 1.5);
        _engine.SetGlobal("s", "text");
        _engine.SetGlobal("day", DayOfWeek.Friday);
        _engine.SetGlobal<int?>("none", null);
        _engine.SetGlobal<string?>("nothing", null);
        _engine.SetGlobal("f", _engine.CreateFunction("f", static (ref LuaCallContext c) => c.Return(7)));
        Assert.Equal("1.5 text 5 nil nil 7", _engine.Run("return table.concat({ n, s, day, tostring(none), tostring(nothing), f() }, ' ')").ToString());

        Assert.Equal(1.5, _engine.GetGlobal<double>("n"));
        Assert.Equal("text", _engine.GetGlobal<string>("s"));
        Assert.Equal(DayOfWeek.Friday, _engine.GetGlobal<DayOfWeek>("day"));
        Assert.Null(_engine.GetGlobal<int?>("none"));
        Assert.True(_engine.GetGlobal<LuaValue>("absent").IsNil);
        Assert.Equal(7, _engine.Invoke<int>(_engine.GetGlobal<LuaFunction>("f")));
    }

    [Fact]
    public void Globals_are_raw()
    {
        _engine.Run("setmetatable(_G, { __index = function() error('read') end, __newindex = function() error('written') end })");
        Assert.True(_engine.GetGlobal<LuaValue>("absent").IsNil);
        _engine.SetGlobal("fresh", 1);
        Assert.Equal(1, _engine.GetGlobal<int>("fresh"));
    }

    [Fact]
    public void A_global_that_does_not_convert_is_an_error()
    {
        _engine.Run("t = {} half = 1.5");
        Assert.Equal("global 't' is a table where a number was expected", Assert.Throws<LuaException>(() => _engine.GetGlobal<double>("t")).Message);
        Assert.Equal("global 'half' is the number 1.5 where a whole number that fits int was expected", Assert.Throws<LuaException>(() => _engine.GetGlobal<int>("half")).Message);
        Assert.Equal("global 'absent' is nil where a string was expected", Assert.Throws<LuaException>(() => _engine.GetGlobal<string>("absent")).Message);
        Assert.Throws<InvalidOperationException>(() => _engine.GetGlobal<Uri>("t"));
        Assert.Throws<InvalidOperationException>(() => _engine.SetGlobal("u", new Uri("mod:a")));
    }

    // script-containment: a table of one engine must not reach another's scripts as an error object.
    [Fact]
    public void An_error_of_a_conversion_is_text_in_another_engine()
    {
        var other = new Lua().Engine;
        other.RegisterMarshaler<Uri, Failing>();
        _engine.SetGlobal("set", _engine.CreateFunction("set", (ref LuaCallContext c) =>
        {
            other.SetGlobal("u", new Uri("mod:a"));
            return 0;
        }));
        _engine.SetGlobal("get", _engine.CreateFunction("get", (ref LuaCallContext c) =>
        {
            other.GetGlobal<Uri>("u");
            return 0;
        }));
        Assert.Equal("string string", _engine.Run("return type(select(2, pcall(set))) .. ' ' .. type(select(2, pcall(get)))").ToString());
    }

    private sealed class Failing : ILuaMarshaler<Uri>
    {
        public static string Expected => "a uri";

        public static LuaValue ToLua(LuaEngine engine, Uri value) => throw new LuaException(engine.CreateTable());

        public static bool TryFromLua(ref LuaReading reading, LuaValue value, out Uri result) =>
            throw new LuaException(reading.Engine.CreateTable());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_disposed_engine_runs_nothing(bool checkedMode)
    {
        var engine = new Lua(new LuaEngineOptions { CheckedMode = checkedMode }).Engine;
        var function = engine.LoadOrThrow("ran = (ran or 0) + 1", "=f");
        var thread = engine.CreateThread(function);
        engine.Call(function);
        engine.Dispose();

        Assert.Throws<ObjectDisposedException>(() => engine.Load("return 1", "=x"));
        Assert.Throws<ObjectDisposedException>(() => engine.Load(static () => default, "=x"));
        Assert.Throws<ObjectDisposedException>(() => engine.LoadOrThrow("return 1", "=x"));
        Assert.Throws<ObjectDisposedException>(() => engine.Run("return 1"));
        Assert.Throws<ObjectDisposedException>(() => engine.Call(function));
        Assert.Throws<ObjectDisposedException>(() => engine.TryCall(function, [], []));
        Assert.Throws<ObjectDisposedException>(() => engine.Invoke(function));
        Assert.Throws<ObjectDisposedException>(() => thread.Resume([], []));
        Assert.Throws<ObjectDisposedException>(() => engine.SetGlobal("x", 1));
        Assert.Equal(1, engine.Globals[engine.CreateString("ran")].AsNumber()); // what the host has can still be read
        engine.RunFinalizers();
        engine.Dispose();
    }

    [Fact]
    public void A_scheduler_can_be_disposed_after_its_engine()
    {
        var lua = new Lua();
        var scheduler = new LuaScheduler(lua.Engine);
        lua.Engine.Open(scheduler);
        var job = scheduler.Start(lua.Compile("wait(1)"));
        lua.Engine.Dispose();
        scheduler.Dispose();
        job.Stop();
        Assert.True(job.IsDone);
    }

    [Fact]
    public void A_script_that_disposes_its_engine_ends_in_order()
    {
        foreach (var options in new[] { new LuaEngineOptions(), new LuaEngineOptions { CheckedMode = true } })
        {
            var engine = new Lua(options).Engine;
            engine.SetGlobal("dispose", engine.CreateFunction("dispose", static (ref LuaCallContext c) =>
            {
                c.Engine.Dispose();
                return 0;
            }));
            Assert.Equal("1,2 X 5 7", engine.Run("""
                dispose()
                local t = { 2, 1 }
                table.sort(t, function(a, b) return a < b end)
                local upper = ('x'):gsub('x', function(s) return s:upper() end)
                local shown = ('%s'):format(tostring(setmetatable({}, { __tostring = function() return '5' end })))
                return table.concat(t, ',') .. ' ' .. upper .. ' ' .. shown .. ' ' .. loadstring('return 7')()
                """).ToString());
            Assert.Throws<ObjectDisposedException>(() => engine.Run("return 1"));
        }
    }
}
