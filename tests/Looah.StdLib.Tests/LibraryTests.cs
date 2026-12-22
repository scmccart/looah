namespace Looah.StdLib.Tests;

/// <summary>Opening libraries, the output port and what the base library refuses (add-base-library D1, D4, D7).</summary>
public sealed class LibraryTests
{
    [Fact]
    public void A_new_engine_has_no_globals()
    {
        var engine = new LuaEngine();
        Assert.Empty(engine.Globals);
    }

    [Fact]
    public void A_host_written_library_installs()
    {
        var engine = new LuaEngine();
        engine.Open(new Greeting());
        var result = engine.Call(engine.Globals[engine.CreateString("greet")], engine.CreateString("host"));
        Assert.Equal("hello, host", result.AsString().ToString());
    }

    [Fact]
    public void Opening_a_library_twice_reinstalls_it()
    {
        var lua = new Lua();
        lua.Run("print = nil");
        lua.Engine.Open(LuaLibraries.Base);
        Assert.Equal("back\n", lua.Run("print('back')"));
    }

    [Fact]
    public void A_null_library_is_host_misuse()
    {
        var engine = new LuaEngine();
        Assert.Throws<ArgumentNullException>(() => engine.Open(LuaLibraries.Base, null!));
    }

    [Fact]
    public void The_safe_set_is_a_new_array_each_time()
    {
        var safe = LuaLibraries.Safe;
        safe[0] = new Greeting();
        Assert.Same(LuaLibraries.Base, LuaLibraries.Safe[0]);
    }

    [Fact]
    public void File_loaders_are_absent()
    {
        Assert.Equal("nil\tnil\n", new Lua().Run("print(dofile, loadfile)"));
    }

    [Fact]
    public void Libraries_are_separate_per_engine()
    {
        var first = new Lua();
        var second = new Lua();
        first.Run("print = function() end _G.tostring = nil");
        Assert.Equal("still here\n", second.Run("print(tostring('still here'))"));
    }

    [Fact]
    public void Print_without_an_output_discards_its_text()
    {
        var engine = new LuaEngine();
        engine.Open(LuaLibraries.Safe);
        var result = engine.Call(engine.Load("print('x', 1, nil) return 'done'", "=test") is LuaLoadResult.Loaded l ? l.Function : throw new InvalidOperationException());
        Assert.Equal("done", result.AsString().ToString());
    }

    [Fact]
    public void Print_writes_each_line_once()
    {
        var output = new Recording();
        var engine = new LuaEngine(new LuaEngineOptions { Output = output });
        engine.Open(LuaLibraries.Safe);
        // The last line is longer than print's stack buffer.
        var source = $"print(1, nil, setmetatable({{}}, {{ __tostring = function() return 'T' end }})) print() print('{new string('x', 600)}')";
        engine.Call(((LuaLoadResult.Loaded)engine.Load(source, "=test")).Function);
        Assert.Equal(["1\tnil\tT\n", "\n", new string('x', 600) + "\n"], output.Lines);
    }

    [Theory]
    [InlineData("return loadstring('\\27Lua')")]
    [InlineData("local done return load(function() if not done then done = true return '\\27Lua' end end)")]
    [InlineData("return loadstring('\\27LuaQ\\0\\1\\4\\8\\4\\8\\0')")]
    public void Precompiled_chunks_are_refused(string source)
    {
        var lua = new Lua();
        var results = new LuaValue[2];
        var count = lua.Engine.Call(lua.Compile(source), [], results);
        Assert.Equal(2, count);
        Assert.True(results[0].IsNil);
        Assert.True(results[1].IsString);
    }

    [Fact]
    public void Environment_functions_are_opened_apart_from_the_safe_set()
    {
        var lua = new Lua();
        Assert.Equal("nil\tnil\n", lua.Run("print(getfenv, setfenv)"));
        lua.Engine.Open(LuaLibraries.Environments);
        Assert.Equal("true\ttrue\n", lua.Run("print(getfenv() == _G, getfenv(print) == _G)"));
    }

    [Fact]
    public void Setfenv_level_zero_is_refused()
    {
        // The engine's globals are fixed (D-066): changing the thread's environment is PUC-Rio's only use of level 0.
        var lua = new Lua();
        lua.Engine.Open(LuaLibraries.Environments);
        Assert.Equal("false\t'setfenv' cannot change environment of given object\n", lua.Run("print(pcall(setfenv, 0, {}))"));
    }

    [Fact]
    public void Load_caps_its_source_at_the_string_limit()
    {
        var lua = new Lua(new LuaEngineOptions { MaxStringLength = 1000 });
        // A reader that never ends.
        Assert.Equal(
            "false\tmemory allocation error: block too big\n",
            lua.Run("print(pcall(load, function() return '-- 123456789 123456789 123456789\\n' end))"));
        Assert.Equal("function\n", lua.Run("local n = 0 print(type(load(function() n = n + 1 if n < 20 then return 'x = 1 ' end end)))"));
    }

    [Fact]
    public void Print_caps_a_line_at_the_string_limit()
    {
        var output = new Recording();
        var engine = new LuaEngine(new LuaEngineOptions { Output = output, MaxStringLength = 1000 });
        engine.Open(LuaLibraries.Safe);
        var s = new string('x', 400);
        var source = $"local s = '{s}' print(s, s) print(pcall(print, s, s, s))";
        engine.Call(((LuaLoadResult.Loaded)engine.Load(source, "=test")).Function);
        Assert.Equal([s + "\t" + s + "\n", "false\tmemory allocation error: block too big\n"], output.Lines);
    }

    private sealed class Greeting : LuaLibrary
    {
        public override string Name => "greeting";

        public override void Install(LuaEngine engine) =>
            engine.Globals[engine.CreateString("greet")] = engine.CreateFunction("greet", static (ref LuaCallContext c) =>
                c.Return(c.Engine.CreateString("hello, " + c.CheckString(0))));
    }

    private sealed class Recording : ILuaOutput
    {
        public List<string> Lines { get; } = [];

        public void Write(ReadOnlySpan<byte> text) => Lines.Add(System.Text.Encoding.UTF8.GetString(text));
    }
}
