using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Looah.Interop;
using Boss = Looah.StdLib.Tests.EmbeddingSampleTests.BindingSamples.Boss;
using Camp =Looah.StdLib.Tests.EmbeddingSampleTests.BindingSamples.Camp;
using Caster = Looah.StdLib.Tests.EmbeddingSampleTests.BindingSamples.Caster;
using ElementLua = Looah.StdLib.Tests.EmbeddingSampleTests.BindingSamples.ElementLua;
using FloatFunctions = Looah.StdLib.Tests.EmbeddingSampleTests.BindingSamples.FloatFunctions;
using GameApi = Looah.StdLib.Tests.EmbeddingSampleTests.BindingSamples.GameApi;
using GameScripts = Looah.StdLib.Tests.EmbeddingSampleTests.BindingSamples.GameScripts;
using Hero = Looah.StdLib.Tests.EmbeddingSampleTests.BindingSamples.Hero;
using Level = Looah.StdLib.Tests.EmbeddingSampleTests.BindingSamples.Level;
using Player = Looah.StdLib.Tests.EmbeddingSampleTests.BindingSamples.Player;
using IEnemy = Looah.StdLib.Tests.EmbeddingSampleTests.BindingSamples.IEnemy;
using IEnemyLua = Looah.StdLib.Tests.EmbeddingSampleTests.BindingSamples.IEnemyLua;
using Shop = Looah.StdLib.Tests.EmbeddingSampleTests.BindingSamples.Shop;
using Spell = Looah.StdLib.Tests.EmbeddingSampleTests.BindingSamples.Spell;
using Tower = Looah.StdLib.Tests.EmbeddingSampleTests.BindingSamples.Tower;
using UnitView =Looah.StdLib.Tests.EmbeddingSampleTests.BindingSamples.UnitView;
using World = Looah.StdLib.Tests.EmbeddingSampleTests.BindingSamples.World;

namespace Looah.StdLib.Tests;

/// <summary>
/// The C# samples of <c>README.md</c>, <c>docs/guide/</c> and the agent plugin's skills, each copied verbatim into a test here
/// and run, with its printed lines checked. <see cref="Every_sample_is_tested"/> fails if a page and these copies drift apart.
/// </summary>
public sealed partial class EmbeddingSampleTests
{
    public static TheoryData<string> Pages =>
    [
        "README.md",
        .. Directory.GetFiles(Path.Combine(RepositoryRoot(), "docs", "guide"), "*.md").Select(p => "docs/guide/" + Path.GetFileName(p)).Order(StringComparer.Ordinal),
        .. PluginExampleTests.PluginPages(),
    ];

    [Theory]
    [MemberData(nameof(Pages))]
    public void Every_sample_is_tested(string page)
    {
        var text = File.ReadAllText(Path.Combine(RepositoryRoot(), page)).ReplaceLineEndings("\n");
        var here = File.ReadAllText(ThisFile()).ReplaceLineEndings("\n");
        var samples = SampleBlock().Matches(text).Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(text.Split("```csharp").Length - 1, samples.Count);
        foreach (var sample in samples)
        {
            // The copies here are indented by eight spaces, inside a test method.
            var indented = string.Join("\n", sample.TrimEnd('\n').Split('\n').Select(l => l.Length == 0 ? l : "        " + l));
            Assert.True(here.Contains(indented, StringComparison.Ordinal), "Not tested verbatim:\n" + sample);
        }
    }

    [Fact]
    public void Readme()
    {
        var Console = new Output();
        using var engine = new LuaEngine();
        engine.Open(LuaLibraries.Safe); // string, table, math and the like: nothing that reaches outside the engine
        engine.Globals[engine.CreateString("tower")] = engine.Binding<Tower.LuaBinding>().ToLua(new Tower());

        var mod = (LuaLoadResult.Loaded)engine.Load(
            """
            function on_wave(number)
              if number % 5 == 0 then return tower:upgrade(1) end
              return "wave " .. number
            end
            """,
            "@mod.lua");
        engine.Call(mod.Function);

        LuaValue onWave = engine.Globals[engine.CreateString("on_wave")];
        Console.WriteLine(engine.Invoke<int, string>(onWave, 4)); // wave 4
        Console.WriteLine(engine.Invoke<int, string>(onWave, 5)); // range is now 7

        Assert.Equal(["wave 4", "range is now 7"], Console.Lines);
    }

    [Fact]
    public void Get_started_with_a_script()
    {
        var Console = new Output();
        using var engine = new LuaEngine();
        engine.Open(LuaLibraries.Safe);
        var hello = (LuaLoadResult.Loaded)engine.Load("return ('hello '):rep(2) .. 'world'", "=hello");
        Console.WriteLine(engine.Call(hello.Function).AsString()); // hello hello world

        Assert.Equal(["hello hello world"], Console.Lines);
    }

    [Fact]
    public void Get_started_with_mistakes()
    {
        var Console = new Output();
        using var engine = new LuaEngine();
        engine.Open(LuaLibraries.Safe);
        foreach (var source in new[] { "return 1 +", "return missing.field" })
        {
            switch (engine.Load(source, "@mod.lua"))
            {
                case LuaLoadResult.Loaded loaded:
                    LuaCallResult result = engine.TryCall(loaded.Function, [], []);
                    Console.WriteLine(result.Succeeded ? "fine" : result.Error);
                    break;
                case LuaLoadResult.Rejected rejected:
                    Console.WriteLine(rejected.Message);
                    break;
            }
        }

        // mod.lua:1: unexpected symbol near '<eof>'
        // mod.lua:1: attempt to index global 'missing' (a nil value)

        Assert.Equal(["mod.lua:1: unexpected symbol near '<eof>'", "mod.lua:1: attempt to index global 'missing' (a nil value)"], Console.Lines);
    }

    [Fact]
    public void Get_started_with_an_object()
    {
        var Console = new Output();
        using var engine = new LuaEngine();
        engine.Open(LuaLibraries.Safe);
        var hero = new Hero();
        engine.Globals[engine.CreateString("hero")] = engine.Binding<Hero.LuaBinding>().ToLua(hero);
        var quest = (LuaLoadResult.Loaded)engine.Load("hero:earn(20) return hero.name .. ' has ' .. hero.gold", "=quest");
        Console.WriteLine(engine.Call(quest.Function).AsString()); // Ada has 20
        Console.WriteLine(hero.Gold); // 20

        Assert.Equal(["Ada has 20", "20"], Console.Lines);
    }

    [Fact]
    public void Get_started_with_a_call()
    {
        var Console = new Output();
        using var engine = new LuaEngine();
        var script = (LuaLoadResult.Loaded)engine.Load("function damage(base, armor) return base * 10 / (10 + armor) end", "=rules");
        engine.Call(script.Function); // runs the script, which defines the function
        LuaValue damage = engine.Globals[engine.CreateString("damage")];
        Console.WriteLine(engine.Invoke<double, double, double>(damage, 30, 5)); // 20

        Assert.Equal(["20"], Console.Lines);
    }

    [Fact]
    public void Run_a_script()
    {
        var Console = new Output();
        var engine = new LuaEngine();
        switch (engine.Load("return 6 * 7", "@answer.lua"))
        {
            case LuaLoadResult.Loaded loaded:
                LuaValue result = engine.Call(loaded.Function);
                Console.WriteLine(result.AsNumber()); // 42
                break;
            case LuaLoadResult.Rejected rejected:
                Console.WriteLine(rejected.Message);  // e.g. answer.lua:1: unexpected symbol near '*'
                break;
        }

        Assert.Equal(["42"], Console.Lines);
    }

    [Fact]
    public void Limit_memory_and_recover()
    {
        var Console = new Output();
        var engine = new LuaEngine(new LuaEngineOptions { MaxMemory = 8 << 20 }); // 8 MB
        var greedy = (LuaLoadResult.Loaded)engine.Load("kept = {} for i = 1, 1e9 do kept[i] = { i } end", "=mod");
        LuaCallResult r = engine.TryCall(greedy.Function, [], []);
        Console.WriteLine(r.Error.AsString()); // not enough memory
        engine.Globals[engine.CreateString("kept")] = LuaValue.Nil; // let go of what the script kept
        var next = (LuaLoadResult.Loaded)engine.Load("local t = {} for i = 1, 1000 do t[i] = i end return #t", "=mod");
        Console.WriteLine(engine.Call(next.Function).AsNumber()); // 1000

        Assert.Equal(["not enough memory", "1000"], Console.Lines);
    }

    [Fact]
    public void Compile_hot_functions()
    {
        var Console = new Output();
        var options = new LuaEngineOptions();
        if (RuntimeFeature.IsDynamicCodeSupported && LuaIlCompiler.IsEnabled)
        {
            options = options with { Compiler = new LuaIlCompiler() };
        }

        var engine = new LuaEngine(options);
        var sum = (LuaLoadResult.Loaded)engine.Load("local s = 0 for i = 1, 1e6 do s = s + i end return s", "=sum");
        Console.WriteLine(engine.Call(sum.Function).AsNumber()); // 500000500000

        Assert.Equal(["500000500000"], Console.Lines);
        Assert.NotNull(options.Compiler);
    }

    [Fact]
    public void Compile_scripts_with_the_program()
    {
        var Console = new Output();
        var engine = new LuaEngine();
        engine.Open(LuaLibraries.Safe);
        engine.Open(LuaLibraries.Package(options: new LuaPackageOptions { Scripts = GameScripts.All }));
        var main = (LuaLoadResult.Loaded)engine.Load(GameScripts.All["main"]);
        Console.WriteLine(engine.Call(main.Function).AsString()); // [start]

        Assert.Equal(["[start]"], Console.Lines);
    }

    [Fact]
    public void Open_the_standard_library()
    {
        var Console = new Output();
        var log = new MemoryStream(); // or Console.OpenStandardOutput()
        var engine = new LuaEngine(new LuaEngineOptions { Output = new LuaStreamOutput(log) });
        engine.Open(LuaLibraries.Safe);
        var chunk = (LuaLoadResult.Loaded)engine.Load("print('hello', 6 * 7, nil)", "=sample");
        engine.Call(chunk.Function);
        Console.Write(Encoding.UTF8.GetString(log.ToArray())); // hello	42	nil

        Assert.Equal(["hello\t42\tnil\n"], Console.Lines);
    }

    [Fact]
    public void The_dialect()
    {
        var Console = new Output();
        var log = new MemoryStream();
        var engine = new LuaEngine(new LuaEngineOptions { Output = new LuaStreamOutput(log) });
        engine.Open(LuaLibraries.Safe);
        var chunk = (LuaLoadResult.Loaded)engine.Load("""
            const items = { { name = "sword" }, {}, { name = "shield" } }
            for i, item in ipairs(items) do
              if !item.name then continue end
              print(i, item.name, #item.name > 5 ? "long" : "short", item.owner?.name ?? "nobody", 0b110 & i)
            end
            """, "=sample");
        engine.Call(chunk.Function);
        Console.Write(Encoding.UTF8.GetString(log.ToArray())); // 1 sword short nobody 0, then 3 shield long nobody 2

        Assert.Equal(["1\tsword\tshort\tnobody\t0\n3\tshield\tlong\tnobody\t2\n"], Console.Lines);
    }

    [Fact]
    public void Whose_code_it_is()
    {
        var Console = new Output();
        var engine = new LuaEngine();
        var chunk = (LuaLoadResult.Loaded)engine.Load("# 1 \"host/core.lua\"\nreturn function() end", "@mod.lua");
        LuaFunction f = engine.Call(chunk.Function).AsFunction();
        Console.WriteLine($"{f.ShortSource} {f.ChunkName}"); // host/core.lua @mod.lua

        Assert.Equal(["host/core.lua @mod.lua"], Console.Lines);
    }

    [Fact]
    public void Typed_calls()
    {
        var Console = new Output();
        var engine = new LuaEngine();
        var chunk = (LuaLoadResult.Loaded)engine.Load("function add(a, b) return a + b, a - b end", "=sample");
        engine.Call(chunk.Function);

        LuaValue add = engine.Globals[engine.CreateString("add")];
        double sum = engine.Invoke<double, double, double>(add, 10, 4);
        (int s, int d) = engine.Invoke<int, int, int, int>(add, 10, 4);
        Console.WriteLine($"{sum} {s} {d}"); // 14 14 6

        Assert.Equal(["14 14 6"], Console.Lines);
    }

    [Fact]
    public void Run_coroutines()
    {
        var Console = new Output();
        var engine = new LuaEngine();
        engine.Open(LuaLibraries.Safe);
        var script = (LuaLoadResult.Loaded)engine.Load("for i = 1, 3 do coroutine.yield(i * 10) end return 'done'", "=sample");
        LuaThread thread = engine.CreateThread(script.Function);
        Span<LuaValue> results = new LuaValue[1];
        while (thread.Status == LuaThreadStatus.Suspended)
        {
            LuaResumeResult r = thread.Resume([], results);
            Console.WriteLine($"{r.Kind} {results[0]}"); // Yielded 10, Yielded 20, Yielded 30, Completed done
        }

        Assert.Equal(["Yielded 10", "Yielded 20", "Yielded 30", "Completed done"], Console.Lines);
    }

    [Fact]
    public void Yield_from_a_NET_function()
    {
        var Console = new Output();
        var engine = new LuaEngine();
        engine.Open(LuaLibraries.Safe);
        engine.Globals[engine.CreateString("ask")] = engine.CreateFunction("ask", static (ref LuaCallContext c) =>
            c.Yield([c[0]], static (ref LuaCallContext c, bool succeeded, int count) =>
                c.Return(c.Pushed(count)[0])));
        var script = (LuaLoadResult.Loaded)engine.Load("return 'hello, ' .. ask('name?')", "=sample");
        LuaThread thread = engine.CreateThread(script.Function);
        Span<LuaValue> results = new LuaValue[1];
        thread.Resume([], results);
        Console.WriteLine(results[0]); // name?
        thread.Resume([engine.CreateString("Ada")], results);
        Console.WriteLine(results[0]); // hello, Ada

        Assert.Equal(["name?", "hello, Ada"], Console.Lines);
    }

#pragma warning disable xUnit1031, xUnit1051 // The task is done when its result is read, and the guide has no test to cancel.
    [Fact]
    public void Run_jobs()
    {
        var Console = new Output();
        var file = new TaskCompletionSource<int>();
        var engine = new LuaEngine(new LuaEngineOptions { HandlerError = e => Console.WriteLine("script: " + e.Message) });
        var scheduler = new LuaScheduler(engine);
        engine.Open(new World(name => file.Task), scheduler);
        var chunk = (LuaLoadResult.Loaded)engine.Load(
            """
            local enemies = world.load_level("forest") -- until the task is done
            wait(2)                                    -- until two seconds have passed
            return enemies
            """,
            "=sample");
        Task<int> intro = scheduler.RunAsync<int>(chunk.Function);
        scheduler.Tick(0.5);  // once a frame, with the time since the last one
        file.SetResult(3);    // any thread may complete a task
        scheduler.Tick(0.5);  // now the script goes on, and sleeps
        Console.WriteLine(intro.IsCompleted); // False
        scheduler.Tick(2);
        Console.WriteLine(intro.Result); // 3

        Assert.Equal(["False", "3"], Console.Lines);
    }
#pragma warning restore xUnit1031, xUnit1051

    [Fact]
    public void Run_finalizers()
    {
        var Console = new Output();
        var engine = new LuaEngine(new LuaEngineOptions { HandlerError = e => Console.WriteLine("script: " + e.Message) });
        engine.Open(LuaLibraries.Safe);
        var chunk = (LuaLoadResult.Loaded)engine.Load(
            """
            local guard = newproxy(true)
            getmetatable(guard).__gc = function() closed = true end
            """,
            "=sample");
        engine.Call(chunk.Function);
        engine.RunFinalizers();   // once a frame: runs those of what .NET has collected by itself, and costs nothing if there is none
        engine.Collect();         // has .NET collect now, and runs them too: for a loading screen
        Console.WriteLine(engine.Globals[engine.CreateString("closed")].AsBoolean()); // True

        Assert.Equal(["True"], Console.Lines);
    }

    [Fact]
    public void Raise_an_error()
    {
        var Console = new Output();
        var engine = new LuaEngine();
        engine.Open(LuaLibraries.Safe);
        engine.Globals[engine.CreateString("take")] = engine.CreateFunction("take", static (ref LuaCallContext c) =>
            c.CheckNumber(0) > 10 ? c.Raise(c.Engine.CreateString("not enough gold"), level: 1) : c.Return(true));
        var chunk = (LuaLoadResult.Loaded)engine.Load("local ok, message = pcall(function() take(50) end) return message", "=sample");
        Console.WriteLine(engine.Call(chunk.Function).AsString()); // sample:1: not enough gold

        Assert.Equal(["sample:1: not enough gold"], Console.Lines);
    }

    [Fact]
    public void Call_Lua_and_continue()
    {
        var Console = new Output();
        var engine = new LuaEngine();
        engine.Globals[engine.CreateString("twice")] = engine.CreateFunction("twice", static (ref LuaCallContext c) =>
            c.CallThen(c[0], [c[1]], static (ref LuaCallContext c, bool succeeded, int count) =>
                c.Return(count > 0 ? c.Pushed(count)[0].AsNumber() * 2 : 0)));
        var chunk = (LuaLoadResult.Loaded)engine.Load("return twice(function(x) return x + 1 end, 20)", "=sample");
        Console.WriteLine(engine.Call(chunk.Function).AsNumber()); // 42

        Assert.Equal(["42"], Console.Lines);
    }

    [Fact]
    public void Call_Lua_from_NET()
    {
        var Console = new Output();
        var engine = new LuaEngine();
        var chunk = (LuaLoadResult.Loaded)engine.Load("function add(a, b) return a + b, a - b end", "=sample");
        engine.Call(chunk.Function);

        LuaValue add = engine.Globals[engine.CreateString("add")];
        LuaValue[] results = new LuaValue[2]; // allocate once, reuse for every call
        int count = engine.Call(add, [10, 4], results);
        Console.WriteLine($"{count}: {results[0].AsNumber()}, {results[1].AsNumber()}"); // 2: 14, 6

        Assert.Equal(["2: 14, 6"], Console.Lines);
    }

    [Fact]
    public void Expose_a_NET_function()
    {
        var Console = new Output();
        var engine = new LuaEngine();
        engine.Globals[engine.CreateString("spawn")] = engine.CreateFunction("spawn", static (ref LuaCallContext c) =>
        {
            double x = c.CheckNumber(0);
            double y = c.OptionalNumber(1, 0);
            return c.Return(x + y); // the number of results
        });

        var good = (LuaLoadResult.Loaded)engine.Load("return spawn(1, 2)", "=sample");
        Console.WriteLine(engine.Call(good.Function).AsNumber()); // 3

        var bad = (LuaLoadResult.Loaded)engine.Load("spawn('x')", "=sample");
        try
        {
            engine.Call(bad.Function);
        }
        catch (LuaException e)
        {
            Console.WriteLine(e.Message); // sample:1: bad argument #1 to 'spawn' (number expected, got string)
        }

        Assert.Equal(["3", "sample:1: bad argument #1 to 'spawn' (number expected, got string)"], Console.Lines);
    }

    [Fact]
    public void Expose_a_library()
    {
        var Console = new Output();
        var spawned = new List<string>();
        var engine = new LuaEngine();
        engine.Open(new GameApi(spawned), new FloatFunctions());
        var chunk = (LuaLoadResult.Loaded)engine.Load(
            """
            for i = 1, game.max_players / 4 do game.spawn("orc", i) end
            return game.distance(3, 4) + float.cbrt(8)
            """,
            "=sample");
        Console.WriteLine(engine.Call(chunk.Function)); // 7
        Console.WriteLine(string.Join(", ", spawned)); // 1 orc, 2 orc

        Assert.Equal(["7", "1 orc, 2 orc"], Console.Lines);
    }

    [Fact]
    public void Handle_errors()
    {
        var Console = new Output();
        var engine = new LuaEngine();
        var chunk = (LuaLoadResult.Loaded)engine.Load("local t = nil\nreturn t.x", "@mod.lua");
        try
        {
            engine.Call(chunk.Function);
        }
        catch (LuaException e)
        {
            Console.WriteLine(e.Message);       // mod.lua:2: attempt to index local 't' (a nil value)
            Console.WriteLine(e.LuaTraceback);  // stack traceback: ...
        }

        Assert.Equal("mod.lua:2: attempt to index local 't' (a nil value)", Console.Lines[0]);
        Assert.Equal("stack traceback:\n\tmod.lua:2: in main chunk\n\t[C]: ?", Console.Lines[1]);
    }

    [Fact]
    public void Handle_errors_with_TryCall()
    {
        var Console = new Output();
        var engine = new LuaEngine();
        var chunk = (LuaLoadResult.Loaded)engine.Load("local t = nil return t.x", "=sample");
        Span<LuaValue> results = new LuaValue[1];
        LuaCallResult r = engine.TryCall(chunk.Function, [], results);
        Console.WriteLine(r.Succeeded);           // False
        Console.WriteLine(r.Error.AsString());    // sample:1: attempt to index local 't' (a nil value)

        Assert.Equal(["False", "sample:1: attempt to index local 't' (a nil value)"], Console.Lines);
    }

    [Fact]
    public void Limits()
    {
        var Console = new Output();
        var engine = new LuaEngine(new LuaEngineOptions
        {
            MaxCallDepth = 10_000,   // frames per thread (default 200,000)
            MaxNesting = 100,        // .NET-to-Lua re-entries (default 200)
            CheckedMode = true,      // throw if two .NET threads use the engine at once
        });
        var chunk = (LuaLoadResult.Loaded)engine.Load("local function f() return 1 + f() end f()", "=sample");
        LuaCallResult r = engine.TryCall(chunk.Function, [], []);
        Console.WriteLine(r.Error.AsString()); // sample:1: stack overflow

        Assert.Equal(["sample:1: stack overflow"], Console.Lines);
    }

    [Fact]
    public void Random_numbers()
    {
        var Console = new Output();
        var engine = new LuaEngine(new LuaEngineOptions { RandomSeed = 42 });
        engine.Open(LuaLibraries.Safe);
        var roll = (LuaLoadResult.Loaded)engine.Load("return math.random(6)", "=roll");
        Span<byte> saved = stackalloc byte[LuaRandom.StateSize];
        engine.Random.SaveState(saved);         // 32 bytes, the same layout on every platform
        double first = engine.Call(roll.Function).AsNumber();
        engine.Random.RestoreState(saved);      // the next draws repeat
        double again = engine.Call(roll.Function).AsNumber();
        Console.WriteLine(first == again);      // True
        double r = engine.Random.NextDouble();  // the host can draw from the same stream

        Assert.Equal(["True"], Console.Lines);
        Assert.InRange(r, 0, 1);
    }

    [Fact]
    public void Give_scripts_files()
    {
        var Console = new Output();
        var files = new LuaMemoryFileSystem(); // or new LuaFolder(modRoot) for a folder on disk
        files.AddFile("config.txt", "speed=3\n"u8);
        using var engine = new LuaEngine();
        engine.Open(LuaLibraries.Safe);
        engine.Open(LuaLibraries.Io(files, new LuaIoOptions { MaxBytesWritten = 1 << 20 }));
        var chunk = (LuaLoadResult.Loaded)engine.Load("""
            local f = assert(io.open("config.txt"))
            local speed = f:read("*l")
            f:close()
            local log = assert(io.open("log.txt", "w"))
            log:write("loaded ", speed, "\n")
            log:close()
            return select(2, io.open("../secret.txt"))
            """, "=sample");
        Console.WriteLine(engine.Call(chunk.Function));            // ../secret.txt: path not allowed
        Console.Write(Encoding.UTF8.GetString(files.GetFile("log.txt")!)); // loaded speed=3

        Assert.Equal(["../secret.txt: path not allowed", "loaded speed=3\n"], Console.Lines);
    }

    [Fact]
    public void Load_modules()
    {
        var Console = new Output();
        var modules = LuaModuleSources.FromDictionary(new Dictionary<string, string>
        {
            ["util.lua"] = "return { double = function(x) return 2 * x end }",
        });
        var engine = new LuaEngine();
        engine.Open(LuaLibraries.Safe);
        engine.Open(LuaLibraries.Package(modules)); // last: package.loaded lists the libraries already open
        var chunk = (LuaLoadResult.Loaded)engine.Load("return require('util').double(21)", "=sample");
        Console.WriteLine(engine.Call(chunk.Function)); // 42

        Assert.Equal(["42"], Console.Lines);
    }

    [Fact]
    public void A_time_limit()
    {
        var Console = new Output();
        var TimeProvider = new { System = new SteppingClock() };
        var engine = new LuaEngine(new LuaEngineOptions
        {
            AllowCollect = false,
            MaxMemory = 64 << 20,       // what the mod may keep
            MaxStringLength = 1 << 20,  // these two bound a single library call, which no hook can interrupt
            MaxPatternSteps = 100_000,
        });
        engine.Open(LuaLibraries.Safe);

        var clock = TimeProvider.System;
        var limit = TimeSpan.FromMilliseconds(50);
        long start = 0;
        LuaValue watch = engine.CreateFunction("time limit", (ref LuaCallContext c) =>
            clock.GetElapsedTime(start) < limit ? 0 : throw new LuaExitException(1));
        engine.MainThread.SetHook(watch, LuaHookMask.Count, count: 1_000); // once, before there are coroutines or jobs

        var mod = (LuaLoadResult.Loaded)engine.Load("while true do pcall(function() while true do end end) end", "=mod");
        try
        {
            start = clock.GetTimestamp(); // each time you enter Lua
            engine.TryCall(mod.Function, [], []);
        }
        catch (LuaExitException)
        {
            Console.WriteLine("stopped"); // the engine can still be used
        }

        Assert.Equal(["stopped"], Console.Lines);

        // What the page says of coroutines: they have the limit too, and a new start time renews it without a new hook.
        var body = (LuaLoadResult.Loaded)engine.Load("while true do for i = 1, 5000 do end coroutine.yield() end", "=job");
        var thread = engine.CreateThread(body.Function);
        for (var frame = 0; frame < 100; frame++)
        {
            start = clock.GetTimestamp();
            thread.Resume([], []);
        }

        var endless = engine.CreateThread(mod.Function);
        Assert.Throws<LuaExitException>(() => endless.Resume([], []));
    }

    // Each look at it finds a millisecond gone.
    private sealed class SteppingClock : TimeProvider
    {
        private long _now;

        public override long TimestampFrequency => 1_000;

        public override long GetTimestamp() => ++_now;
    }

    [Fact]
    public void An_instruction_budget()
    {
        var Console = new Output();
        var engine = new LuaEngine(new LuaEngineOptions { AllowCollect = false });
        engine.Open(LuaLibraries.Safe);
        LuaValue spent = engine.CreateFunction("budget", static (ref LuaCallContext c) => throw new LuaExitException(1));
        var stubborn = (LuaLoadResult.Loaded)engine.Load("while true do pcall(function() while true do end end) end", "=mod");
        try
        {
            engine.MainThread.SetHook(spent, LuaHookMask.Count, count: 1_000_000); // before each call: the count starts again
            engine.TryCall(stubborn.Function, [], []);
        }
        catch (LuaExitException)
        {
            Console.WriteLine("stopped"); // the engine can still be used
        }

        Assert.Equal(["stopped"], Console.Lines);

        // What the page says of an honest script: with the hook set again it never reaches the count, however often it runs.
        var honest = (LuaLoadResult.Loaded)engine.Load("for i = 1, 1000 do end return true", "=honest");
        for (var call = 0; call < 2_000; call++)
        {
            engine.MainThread.SetHook(spent, LuaHookMask.Count, count: 1_000_000);
            Assert.True(engine.TryCall(honest.Function, [], []).Succeeded);
        }

        Assert.Throws<LuaExitException>(() =>
        {
            for (var call = 0; call < 2_000; call++)
            {
                engine.TryCall(honest.Function, [], []);
            }
        });
    }

    [Fact]
    public void Give_scripts_a_clock()
    {
        var Console = new Output();
        using var engine = new LuaEngine();
        engine.Open(LuaLibraries.OsTime(TimeProvider.System)); // or a clock that pauses with the game
        var chunk = (LuaLoadResult.Loaded)engine.Load("return os.date('!%Y-%m-%d %H:%M', 86400 + 90)", "=sample");
        Console.WriteLine(engine.Call(chunk.Function)); // 1970-01-02 00:01

        Assert.Equal(["1970-01-02 00:01"], Console.Lines);
    }

    [Fact]
    public void Expose_an_object()
    {
        var Console = new Output();
        var engine = new LuaEngine();
        var player = new Player();
        engine.Globals[engine.CreateString("player")] = engine.Binding<Player.LuaBinding>().ToLua(player);
        var chunk = (LuaLoadResult.Loaded)engine.Load("player.health = 5 player:heal(3) return player.health", "=sample");
        Console.WriteLine(engine.Call(chunk.Function).AsNumber()); // 8

        Assert.Equal(["8"], Console.Lines);
        engine.Open(LuaLibraries.Base);
        engine.Globals[engine.CreateString("version")] = engine.Binding<BindingSamples.VersionBinding>().ToLua(new Version(4, 2));
        engine.Globals[engine.CreateString("door")] = engine.Binding<BindingSamples.DoorBinding>().ToLua(new BindingSamples.Door());
        chunk = (LuaLoadResult.Loaded)engine.Load(
            """
            player:heal(99) player.friend = player door.angle = 10 door:push(5)
            assert(player.health == player.max_health and player.friend == player and not pcall(function() player.max_health = 1 end))
            assert(tostring(player) == "a player with 10 health")
            assert(version.major == 4 and version.minor_version == 2 and version:is_at_least(4) and version.text == "4.2")
            assert(door.angle == 15)
            """,
            "=sample");
        engine.Call(chunk.Function);
    }

    [Fact]
    public void Call_overloads()
    {
        var Console = new Output();
        var engine = new LuaEngine();
        engine.Globals[engine.CreateString("shop")] = engine.Binding<Shop.LuaBinding>().ToLua(new Shop());
        var chunk = (LuaLoadResult.Loaded)engine.Load(
            """
            local found, price = shop:try_get_price("rope")
            local prices = { 3, 1, 2 }
            shop:sort(prices)
            return shop:find(2) .. ", " .. shop:find("rope") .. ", " .. price .. ", " .. shop:pack("box", "a", "b") .. ", " .. prices[1]
            """,
            "=sample");
        Console.WriteLine(engine.Call(chunk.Function).AsString()); // shelf 2, 1 rope, 1.5, box: a+b, 1

        Assert.Equal(["shelf 2, 1 rope, 1.5, box: a+b, 1"], Console.Lines);
        var wrong = (LuaLoadResult.Loaded)engine.Load("return shop:find(true)", "=sample");
        var e = Assert.Throws<LuaException>(() => engine.Call(wrong.Function));
        Assert.EndsWith("no overload of 'find' takes (boolean): expected (integer) or (string [, integer])", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Give_scripts_a_class()
    {
        var Console = new Output();
        var engine = new LuaEngine();
        engine.Globals[engine.CreateString("Spell")] = engine.Binding<Spell.LuaBinding>().ClassObject;
        engine.Globals[engine.CreateString("Element")] = ElementLua.CreateTable(engine);
        engine.Globals[engine.CreateString("caster")] = engine.Binding<Caster.LuaBinding>().ToLua(new Caster());
        var chunk = (LuaLoadResult.Loaded)engine.Load(
            """
            local dark = Spell.new(Element.dark_matter, 3)
            local both = Spell.combine(dark, caster:get(Spell))
            return both.power .. " of " .. Spell.max_power .. ", " .. caster:get("string")
            """,
            "=sample");
        Console.WriteLine(engine.Call(chunk.Function).AsString()); // 7 of 9, a wand

        Assert.Equal(["7 of 9, a wand"], Console.Lines);
    }

    [Fact]
    public void Events_and_callbacks()
    {
        var Console = new Output();
        var engine = new LuaEngine(new LuaEngineOptions { HandlerError = e => Console.WriteLine("script: " + e.Message) });
        engine.Open(LuaLibraries.Safe);
        var boss = new Boss();
        engine.Globals[engine.CreateString("boss")] = engine.Binding<Boss.LuaBinding>().ToLua(boss);
        var chunk = (LuaLoadResult.Loaded)engine.Load(
            """
            local log = "hit for"
            local function on_damaged(amount) log = log .. " " .. amount end
            boss:add_damaged(on_damaged)
            boss:hit(3)
            boss:remove_damaged(on_damaged)
            boss:add_damaged(function() error("no more", 0) end)
            return boss:check(function(health) return health == 7 end) and log
            """,
            "=sample");
        Console.WriteLine(engine.Call(chunk.Function).AsString()); // hit for 3
        boss.Hit(1); // script: no more
        engine.Dispose();
        boss.Hit(1); // the script's handler is gone

        Assert.Equal(["hit for 3", "script: no more"], Console.Lines);
    }

    [Fact]
    public void Exchange_tables()
    {
        var Console = new Output();
        var engine = new LuaEngine();
        engine.RegisterMarshaler<Level, Level.LuaShape>();
        var file = (LuaLoadResult.Loaded)engine.Load("return { name = 'Cave', spawns = { { kind = 'bat', x = 1, y = 2 } } }", "=cave");
        Level level = engine.Invoke<Level>(file.Function);
        Console.WriteLine($"{level.Name} {level.Width} {level.Spawns[0].Kind}"); // Cave 80 bat
        var wrong = (LuaLoadResult.Loaded)engine.Load("return { name = 'Cave', spawns = { { kind = 'bat', x = 1 } } }", "=wrong");
        try
        {
            engine.Invoke<Level>(wrong.Function);
        }
        catch (LuaException e)
        {
            Console.WriteLine(e.Message); // result #1 of main chunk wrong: 'spawns[1].y' is nil: a number was expected
        }

        Assert.Equal(["Cave 80 bat", "result #1 of main chunk wrong: 'spawns[1].y' is nil: a number was expected"], Console.Lines);
    }

    [Fact]
    public void Use_a_table_in_place()
    {
        var Console = new Output();
        var engine = new LuaEngine();
        var script = (LuaLoadResult.Loaded)engine.Load("unit = { name = 'Ada', level = 7, at = { x = 1, y = 2 } } return unit", "=unit");
        var unit = new UnitView(engine, engine.Invoke<LuaTable>(script.Function));
        unit.Level++;
        unit.At.X = 5;
        var check = (LuaLoadResult.Loaded)engine.Load("return unit.level + unit.at.x", "=check");
        Console.WriteLine($"{unit.Name} {unit.Title ?? "no title"} {engine.Invoke<double>(check.Function)}"); // Ada no title 13

        Assert.Equal(["Ada no title 13"], Console.Lines);
    }

    [Fact]
    public void Use_a_table_as_an_interface()
    {
        var Console = new Output();

        var engine = new LuaEngine();
        engine.Open(LuaLibraries.Safe);
        engine.RegisterContract<IEnemy, IEnemyLua>();
        var script = (LuaLoadResult.Loaded)engine.Load(
            """
            local Goblin = {}
            Goblin.__index = Goblin
            function Goblin:score(distance, target) return self.greed / distance + #target end
            return setmetatable({ name = "Grub", greed = 10 }, Goblin)
            """,
            "=goblin");
        IEnemy enemy = engine.Invoke<IEnemy>(script.Function);
        enemy.OnTick(0.1);
        Console.WriteLine($"{enemy.Name} {enemy.Score(5, "you")}"); // Grub 5

        Assert.Equal(["Grub 5"], Console.Lines);
    }

    [Fact]
    public void Let_scripts_change_a_collection()
    {
        var Console = new Output();
        var engine = new LuaEngine();
        var camp = new Camp();
        engine.Globals[engine.CreateString("camp")] = engine.Binding<Camp.LuaBinding>().ToLua(camp);
        var chunk = (LuaLoadResult.Loaded)engine.Load(
            """
            local notes, stock = camp.notes, camp.stock
            notes[#notes + 1] = "rained"            -- or notes:insert("rained")
            stock.rope = stock.rope + 1
            stock.lamp = nil                        -- removes the entry
            for i, note in notes:iter() do stock[note] = i end
            """,
            "=sample");
        engine.Call(chunk.Function);
        Console.WriteLine($"{string.Join(", ", camp.Notes)}; {string.Join(", ", camp.Stock)}"); // arrived, rained; [rope, 3], [arrived, 1], [rained, 2]

        Assert.Equal(["arrived, rained; [rope, 3], [arrived, 1], [rained, 2]"], Console.Lines);
    }

    // The classes of the guide's samples, at the indentation the samples are looked for with.
    public static partial class BindingSamples
    {
        [LuaScripts("scripts")]
        internal static partial class GameScripts;

        [LuaObject]
        public partial class Tower
        {
            [LuaMember]
            public int Range { get; set; } = 5;

            [LuaMember]
            public string Upgrade(int levels)
            {
                Range += levels * 2;
                return $"range is now {Range}";
            }
        }

        [LuaObject]
        public partial class Hero
        {
            [LuaMember]
            public string Name { get; set; } = "Ada";

            [LuaMember]
            public int Gold { get; private set; }

            [LuaMember]
            public void Earn(int amount) => Gold += amount;
        }

        [LuaModule("world")]
        public partial class World(Func<string, Task<int>> load)
        {
            [LuaMember]
            public Task<int> LoadLevel(string name) => load(name); // or an async method
        }

        [LuaModule("game")]
        public partial class GameApi(List<string> spawned)
        {
            [LuaMember]
            public const int MaxPlayers = 8;

            [LuaMember]
            public int Spawn(string kind, int count = 1)
            {
                spawned.Add($"{count} {kind}");
                return spawned.Count;
            }

            [LuaMember]
            public static double Distance(double x, double y) => Math.Sqrt(x * x + y * y);
        }

        [LuaModule("float", Type = typeof(MathF))]
        [LuaInclude("Cbrt")]
        [LuaInclude("Log")]
        public partial class FloatFunctions;

        [LuaObject]
        public partial class Camp
        {
            [LuaMember]
            public IList<string> Notes { get; } = new List<string> { "arrived" };

            [LuaMember, LuaCollectionView]
            public Dictionary<string, int> Stock { get; } = new() { ["rope"] = 2, ["lamp"] = 1 };

            [LuaMember, LuaCollectionView(ReadOnly = true)]
            public List<string> Rules { get; } = ["no fires"];
        }

        [LuaTable]
        public partial class Level
        {
            public required string Name { get; set; } // the table must have it
            public int Width { get; set; } = 80;      // 80 if the table lacks it
            public List<Spawn> Spawns { get; set; } = [];
            public Dictionary<string, double>? Prices { get; set; }
        }

        [LuaTable(UnknownKeys = LuaUnknownKeys.Refuse)] // a misspelt key is an error
        public readonly partial record struct Spawn(string Kind, double X, double Y, int Count = 1);

        [LuaTableView]
        public readonly partial struct UnitView
        {
            public partial string Name { get; }
            public partial int Level { get; set; }
            public partial string? Title { get; set; } // null if the table lacks it
            public partial Position At { get; }
        }

        [LuaTableView]
        public sealed partial class Position
        {
            public partial double X { get; set; }
            public partial double Y { get; set; }
        }

        [LuaContract]
        public interface IEnemy
        {
            string Name { get; }
            double Score(double distance, string target);
            void OnTick(double delta) { } // has a body, so scripts can leave it out
        }

        [LuaObject]
        public partial class Player
        {
            [LuaMember]
            public double MaxHealth { get; private set; } = 10; // scripts can't assign to it either

            [LuaMember]
            public double Health { get; set; } = 1;

            [LuaMember]
            public Player? Friend { get; set; } // nil is null, as the type is nullable

            [LuaMember]
            public void Heal(double amount) => Health = Math.Min(Health + amount, MaxHealth);

            [LuaMetamethod(LuaMetamethod.ToString)]
            public static string Describe(Player player) => $"a player with {player.Health} health";
        }

        [LuaObject]
        public partial class Shop
        {
            private readonly Dictionary<string, double> _prices = new() { ["rope"] = 1.5 };

            [LuaMember]
            public string Find(int shelf) => $"shelf {shelf}";

            [LuaMember]
            public string Find(string name, int count = 1) => $"{count} {name}";

            [LuaMember]
            public bool TryGetPrice(string name, out double price) => _prices.TryGetValue(name, out price);

            [LuaMember]
            public string Pack(string box, params ReadOnlySpan<string> items) => $"{box}: {string.Join("+", items)}";

            [LuaMember]
            public void Sort(Span<double> prices) => prices.Sort(); // the script's table is sorted
        }

        [LuaEnum]
        public enum Element
        {
            Fire,
            DarkMatter,
        }

        [LuaObject]
        public partial class Spell
        {
            [LuaMember]
            public const int MaxPower = 9;

            [LuaMember]
            public Spell(Element element, int power = 1) => (Element, Power) = (element, power);

            [LuaMember]
            public Element Element { get; }

            [LuaMember]
            public int Power { get; }

            [LuaMember]
            public static Spell Combine(Spell a, Spell b) => new(a.Element, Math.Min(a.Power + b.Power, MaxPower));
        }

        [LuaObject]
        public partial class Caster
        {
            private readonly object[] _slots = [new Spell(Element.Fire, 4), "a wand"];

            [LuaMember]
            [LuaGeneric(typeof(Spell))]
            [LuaGeneric(typeof(string))]
            public T? Get<T>() => _slots.OfType<T>().FirstOrDefault();
        }

        [LuaObject]
        public partial class Boss
        {
            [LuaMember]
            public event Action<int>? Damaged;

            [LuaMember]
            public int Health { get; private set; } = 10;

            [LuaMember]
            public void Hit(int amount)
            {
                Health -= amount;
                Damaged?.Invoke(amount);
            }

            [LuaMember]
            public bool Check(Func<int, bool> test) => test(Health);
        }

        [LuaBinding(typeof(Version))]
        [LuaInclude(nameof(Version.Major))]
        [LuaInclude(nameof(Version.Minor), "minor_version")]
        public sealed partial class VersionBinding
        {
            [LuaMember]
            private static bool IsAtLeast(Version version, int major) => version.Major >= major;

            [LuaProperty("text")]
            private static string GetText(Version version) => version.ToString();
        }

        public sealed class Door
        {
            public double Angle { get; set; }

            public void Push(double degrees) => Angle += degrees;
        }

        public sealed class DoorBinding : LuaObjectBinding<Door>, ILuaBinding<DoorBinding>
        {
            private DoorBinding(LuaEngine engine)
                : base(engine, "Door")
            {
                DefineProperty("angle", id: 0, canWrite: true);
                DefineMethod("push", Push);
            }

            public static DoorBinding Create(LuaEngine engine) => new(engine);

            protected override LuaValue GetProperty(Door self, int id) => id switch
            {
                0 => self.Angle,
                _ => base.GetProperty(self, id),
            };

            protected override void SetProperty(Door self, int id, LuaAssignment value)
            {
                switch (id)
                {
                    case 0:
                        self.Angle = value.Convert<double>(); // or an error that says a number was expected
                        break;
                    default:
                        base.SetProperty(self, id, value);
                        break;
                }
            }

            private int Push(ref LuaCallContext c)
            {
                Self(ref c).Push(c.Argument<double>(1)); // argument 0 is the door
                return 0;
            }
        }
    }

    [GeneratedRegex("```csharp\n(.*?)```", RegexOptions.Singleline)]
    private static partial Regex SampleBlock();

    private static string ThisFile([CallerFilePath] string path = "") => path;

    internal static string RepositoryRoot() =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", ".."));

    // Stands in for System.Console in the samples, so the test reads what they print.
    private sealed class Output
    {
        public List<string> Lines { get; } = [];

        public void WriteLine(object? value) => Lines.Add(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "");

        public void Write(string text) => Lines.Add(text);
    }
}
