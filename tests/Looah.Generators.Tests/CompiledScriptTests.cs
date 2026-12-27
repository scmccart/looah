using System.Diagnostics;
using Looah.CompilerServices;
using Looah.StdLib.Tests;

namespace Looah.Generators.Tests;

[LuaScripts("Scripts")]
internal static partial class GameScripts;

/// <summary>Scripts compiled with this project, as a host uses them (add-build-time-lua).</summary>
public sealed class CompiledScriptTests
{
    // A Debug build has only the sources (D6).
#if DEBUG
    private const bool HasFunctions = false;
#else
    private const bool HasFunctions = true;
#endif

    private readonly List<int> _frames = [];

    // An engine where frames() notes how many generated functions are on the .NET stack.
    private Lua WithScripts(LuaScriptSet? scripts = null, LuaPackageOptions? options = null, LuaEngineOptions? engineOptions = null)
    {
        var lua = new Lua(engineOptions);
        lua.Engine.Open(LuaLibraries.Package(null, options ?? new LuaPackageOptions { Scripts = scripts ?? GameScripts.All }));
        lua.Set("frames", lua.Engine.CreateFunction("frames", (ref LuaCallContext _) =>
        {
            _frames.Add(new StackTrace().GetFrames().Count(f => f.GetMethod()?.DeclaringType?.BaseType == typeof(CompiledData)));
            return 0;
        }));
        return lua;
    }

    private static LuaFunction Loaded(LuaLoadResult result) => Assert.IsType<LuaLoadResult.Loaded>(result).Function;

    [Fact]
    public void A_set_has_the_scripts_of_its_folder_by_module_name()
    {
        Assert.Equal(["ai", "ui", "ui.button"], GameScripts.All.Select(s => s.Name));
        Assert.Equal(["@ai.lua", "@ui/init.lua", "@ui/button.lua"], GameScripts.All.Select(s => s.ChunkName));
        Assert.Equal(3, GameScripts.All.Count);
        Assert.Same(GameScripts.All["ui"], GameScripts.All.Single(s => s.Name == "ui"));
        Assert.False(GameScripts.All.TryGet("ui.init", out _));
        Assert.Throws<KeyNotFoundException>(() => GameScripts.All["nope"]);
        Assert.Throws<ArgumentException>(() => new LuaScriptSet([.. GameScripts.All, GameScripts.All["ai"]]));
    }

    [Fact]
    public void Generated_functions_run()
    {
        var lua = WithScripts();
        lua.Run("local ai = require('ai') for i = 1, 3 do assert(ai.think(i) == i + 1) end");
        Assert.Equal(Enumerable.Repeat(HasFunctions ? 1 : 0, 3), _frames);
    }

    [Fact]
    public void Require_finds_the_modules_and_they_see_their_names()
    {
        var lua = WithScripts();
        lua.AssertGives("ui\tui.button\té ☃\tai", "require('ui').title, require('ui').button.module, require('ui').button.text, require('ai').name");
        Assert.Equal("false\tui/button.lua:2: pressed\n", lua.Run("print(pcall(require('ui.button').broken))"));
        Assert.Equal(
            "false\tai.lua:21: attempt to index field 'missing' (a nil value)\n", lua.Run("print(pcall(require('ai').fail, {}))"));
    }

    [Fact]
    public void An_override_comes_before_a_script_and_a_script_before_the_source()
    {
        var files = new LuaMemoryFileSystem();
        files.AddFile("ai.lua", "return 'file'"u8.ToArray());
        files.AddFile("other.lua", "return 'file'"u8.ToArray());
        var overrides = new Dictionary<string, ReadOnlyMemory<byte>> { ["ui.button"] = "return 'mod'"u8.ToArray() };
        var lua = new Lua();
        lua.Engine.Open(LuaLibraries.Package(
            LuaModuleSources.FromFileSystem(files), new LuaPackageOptions { Scripts = GameScripts.All, Overrides = overrides }));
        lua.AssertGives("mod\tmod\tai\tfile", "require('ui.button'), require('ui').button, require('ai').name, require('other')");
    }

    [Fact]
    public void A_script_loads_with_an_environment()
    {
        var lua = WithScripts();
        var environment = lua.Engine.CreateTable();
        var ai = lua.Engine.Call(Loaded(lua.Engine.Load(GameScripts.All["ai"], environment))).AsTable();
        var e = Assert.Throws<LuaException>(() => lua.Engine.Call(ai[lua.Engine.CreateString("think")], 1));
        Assert.Contains("attempt to call global 'frames' (a nil value)", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_generated_function_yields_and_goes_on()
    {
        var lua = WithScripts();
        Assert.Equal("0 2 6 12 done 12\n", lua.Run("""
            local co = coroutine.wrap(require('ai').count)
            local out = { co(3) }
            for i = 1, 3 do out[#out + 1] = co(2) end
            print(table.concat(out, ' ') .. ' done ' .. out[4])
            """));
    }

    [Fact]
    public void Count_events_come_where_they_do_from_source()
    {
        var expected = Events(static (engine, script) => engine.Load(script.Source.ToArray(), script.ChunkName));
        Assert.Equal(expected, Events(static (engine, script) => engine.Load(script)));
        Assert.True(expected.Count > 50);

        static List<string> Events(Func<LuaEngine, LuaScript, LuaLoadResult> load)
        {
            var lua = new Lua();
            var spin = lua.Engine.Call(Loaded(load(lua.Engine, GameScripts.All["ai"]))).AsTable()[lua.Engine.CreateString("spin")];
            lua.Engine.Call(spin, 100);
            var events = new List<string>();
            lua.Engine.MainThread.SetHook(
                lua.Engine.CreateFunction("hook", (ref LuaCallContext c) =>
                {
                    events.Add(c.Traceback(level: 1));
                    return 0;
                }),
                LuaHookMask.Count, 13);
            lua.Engine.Call(spin, 100);
            return events;
        }
    }

    // Without a compiler, with one, and with scripts it compiles beside the generated ones.
    [Fact]
    public void Generated_interpreted_and_runtime_compiled_functions_call_each_other()
    {
        foreach (var compiler in new[] { null, TestTier.Create("warming") })
        {
            var lua = WithScripts(engineOptions: new LuaEngineOptions { Compiler = compiler });
            Assert.Equal("150\t2\n", lua.Run("""
                local ai = require('ai')
                local function twice(f, x) return f(x) + f(x) end
                local sum = 0
                for i = 1, 5 do sum = sum + twice(ai.recurse, i * 5) end
                setmetatable(ai, { __index = function(t, k) return k end })
                print(sum, ai.recurse(1) + ai.recurse(1))
                """));
        }
    }

    [Fact]
    public void Deep_recursion_ends_at_the_same_limit()
    {
        const string code = "local ai = require('ai') print(ai.recurse(10000)) print(select(2, pcall(ai.recurse, 1e7)):match('stack overflow'))";
        Assert.Equal("10000\nstack overflow\n", TestThread.Run(() => WithScripts().Run(code), 256 * 1024));
    }

    [Fact]
    public void A_warm_script_allocates_nothing() =>
        WithScripts().AssertWarmLoopAllocatesNothing("""
            local spin, recurse = require('ai').spin, require('ai').recurse
            spin(10)
            return function() for i = 1, 100 do recurse(10) end end
            """);

    [Fact]
    public void A_script_generated_from_other_instructions_is_interpreted()
    {
        var script = GameScripts.All["ai"];
        var lua = WithScripts(new LuaScriptSet([new LuaScript("ai", "@ai.lua", new Stale(script.Code))]));
        lua.Run("assert(require('ai').think(1) == 2)");
        Assert.Equal([0], _frames);
    }

    private sealed class Stale(CompiledScript script) : CompiledScript
    {
        public override ReadOnlySpan<byte> Source => script.Source;

        public override ulong Fingerprint => script.Fingerprint + 1;

        public override void Bind(CompiledFunctions functions) => throw new InvalidOperationException("bound");
    }

#if !DEBUG
    // What binds a load's functions to their code isn't script memory, so it has a limit of its own.
    [Fact]
    public void Scripts_loaded_too_often_are_interpreted_until_loads_are_dropped()
    {
        var lua = WithScripts();
        var think = lua.Engine.CreateString("think");
        var kept = new List<LuaFunction>();
        bool LoadsCompiled()
        {
            lua.Engine.Call(lua.Engine.Call(Loaded(lua.Engine.Load(GameScripts.All["ai"]))).AsTable()[think], 1);
            return _frames[^1] == 1;
        }

        while (LoadsCompiled())
        {
            Assert.InRange(kept.Count, 0, 100_000);
            for (var i = 0; i < 500; i++)
            {
                kept.Add(Loaded(lua.Engine.Load(GameScripts.All["ai"])));
            }
        }

        Assert.InRange(kept.Count, 2_000, 100_000);
        kept = [];
        var compiled = false;
        for (var i = 0; i < 100 && !compiled; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            compiled = LoadsCompiled();
        }

        Assert.True(compiled);
    }
#endif

    [Fact]
    public void A_script_with_an_empty_chunk_name_can_be_required()
    {
        var lua = WithScripts(new LuaScriptSet([new LuaScript("ai", "", GameScripts.All["ai"].Code)]));
        lua.AssertGives("ai", "require('ai').name");
    }

    [Fact]
    public void A_script_that_does_not_fit_in_memory_is_rejected()
    {
        var lua = WithScripts(engineOptions: new LuaEngineOptions { MaxMemory = 1 << 20 });
        lua.Run("kept = {} pcall(function() while true do kept[#kept + 1] = string.rep('x', 500) .. #kept end end)");
        Assert.Equal("not enough memory", Assert.IsType<LuaLoadResult.Rejected>(lua.Engine.Load(GameScripts.All["ai"])).Message);
        lua.Set("kept", LuaValue.Nil);
        Loaded(lua.Engine.Load(GameScripts.All["ai"]));
    }
}
