using Looah;
using Looah.Conformance.Tests;
using Looah.Runtime.Tests;
using Looah.Runtime.Tests.Interpreter;

if (HashProbe.Answer())
{
    return 0;
}

// The interpreter under NativeAOT (engine R6): the PUC-Rio fixtures, the conformance corpus, the official suite, the bench
// scripts' results, and the containment limits on a small stack. Prints nothing that differs between JIT and AOT, so CI
// can compare the two outputs; the exit code is 1 if a recording differs or an official suite file fails.
var aot = System.Runtime.JitInfo.GetCompiledMethodCount() == 0;
Console.Error.WriteLine($"Runtime: {(aot ? "NativeAOT" : "JIT")}, {Environment.Version}");

if (args is ["bench"])
{
    Looah.AotHarness.ScriptTimer.Run();
    return 0;
}

var failed = 0;
var fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures");
foreach (var name in new[] { "execution", "calls", "metatables", "errors", "tracebacks" })
{
    var expected = File.ReadAllText(Path.Combine(fixtures, name + ".puc")).ReplaceLineEndings("\n");
    var actual = TestLua.RunScript(Path.Combine(fixtures, name + ".lua")).ReplaceLineEndings("\n");
    var same = expected.TrimEnd('\n') == actual.TrimEnd('\n');
    failed += same ? 0 : 1;
    Console.WriteLine($"{name,-11} {(same ? "matches PUC-Rio" : "DIFFERS from PUC-Rio")}");
    if (!same)
    {
        Console.WriteLine(actual);
    }
}

foreach (var name in Conformance.Scripts())
{
    var script = ConformanceScript.Open(name);
    foreach (var tier in Tier.All)
    {
        var label = $"{tier.Name} {name}";
        if (script.SkipReason is { } reason)
        {
            Console.WriteLine($"{label,-36} skipped: {reason}");
            continue;
        }

        var difference = Conformance.Check(tier, script);
        failed += difference is null ? 0 : 1;
        // Against its .puc, or its .luajit when it has one (add-luajit-extensions D1).
        Console.WriteLine($"{label,-36} {(difference is null ? "matches its recording" : "DIFFERS from its recording")}");
        if (difference is not null)
        {
            Console.WriteLine(difference);
        }
    }
}

// The official Lua 5.1 suite (add-official-test-suite 5.1), with the counts the milestone reports give. What the files
// print isn't shown: it holds timings and addresses.
// It isn't compiled here: Looah.Generators.Tests does that.
foreach (var tier in Tier.All.Where(tier => tier.Compiled.Count == 0))
{
    var (passed, whole) = (0, 0);
    foreach (var file in OfficialSuite.Files)
    {
        var outcome = "passes";
        switch (OfficialSuite.Run(tier, file))
        {
            case OfficialResult.Passed:
                passed++;
                break;
            case OfficialResult.Skipped { Skip: var skip }:
                whole++;
                outcome = $"skipped: {skip.Category}";
                break;
            case OfficialResult.Failed failure:
                failed++;
                outcome = "FAILS: " + failure.Error;
                break;
        }

        Console.WriteLine($"{tier.Name + " official " + file.Name,-36} {outcome}");
    }

    Console.WriteLine($"{tier.Name} official: {OfficialSuite.Files.Count} files, {passed} pass, {whole} skipped whole");
}

foreach (var category in OfficialSuite.Skips.Where(skip => !skip.IsWholeFile).GroupBy(skip => skip.Category).OrderBy(group => group.Key, StringComparer.Ordinal))
{
    Console.WriteLine($"official lines skipped in files that run, {category.Key}: {category.Sum(skip => skip.Last - skip.First + 1)}");
}

foreach (var name in new[] { "fib", "loops", "closures", "strings", "nbody", "spectral", "tailcalls" })
{
    var script = Looah.AotHarness.BenchScripts.All[name];
    Console.WriteLine($"{name,-11} {Bench(engine => engine.Load(script.Source.ToArray(), script.ChunkName)):R}");
    Console.WriteLine($"{name,-11} {Bench(engine => engine.Load(script)):R} build-time");
}

static double Bench(Func<LuaEngine, LuaLoadResult> load)
{
    var engine = new LuaEngine();
    var math = engine.CreateTable();
    math[engine.CreateString("sqrt")] = engine.CreateFunction("sqrt", static (ref LuaCallContext c) => c.Return(Math.Sqrt(c.CheckNumber(0))));
    math[engine.CreateString("pi")] = Math.PI;
    engine.Globals[engine.CreateString("math")] = math;
    engine.Call(((LuaLoadResult.Loaded)load(engine)).Function);
    return engine.Call(engine.Globals[engine.CreateString("bench")]).AsNumber();
}

// Typed calls and conversions (add-coroutines-and-host-calls 4.1, 4.2): the typeof folds, enums through Unsafe.As, the
// registry and the failure messages must behave as under the JIT.
{
    var engine = TestLua.Engine();
    engine.Eval("function add(a, b) return a + b end function three() return 1, 'two', {} end function mirror(p) return p end");
    var add = engine.Globals[engine.CreateString("add")];
    var three = engine.Globals[engine.CreateString("three")];
    var mirror = engine.Globals[engine.CreateString("mirror")];
    engine.RegisterMarshaler<HarnessHandle, HarnessHandleMarshaler>();
    var checks = new (string Name, Func<bool> Check)[]
    {
        ("invoke double", () => engine.Invoke<double, double, double>(add, 1.5, 2) == 3.5),
        ("invoke pair", () => engine.Invoke<int, string>(three) == (1, "two")),
        ("invoke eight", () => engine.Invoke<int, int, int, int, int, int, int, int, int>(engine.Compile("local s = 0 for i = 1, select('#', ...) do s = s + select(i, ...) end return s"), 1, 2, 3, 4, 5, 6, 7, 8) == 36),
        ("int range", () => !LuaConvert<int>.TryFromLua(engine, 2147483648.0, out _) && !LuaConvert<int>.TryFromLua(engine, 1.5, out _) && LuaConvert<int>.TryFromLua(engine, -2147483648.0, out _)),
        ("nil nullable", () => LuaConvert<int?>.TryFromLua(engine, LuaValue.Nil, out var n) && n is null && !LuaConvert<int>.TryFromLua(engine, LuaValue.Nil, out _)),
        ("enum", () => engine.Invoke<DayOfWeek, DayOfWeek>(mirror, DayOfWeek.Friday) == DayOfWeek.Friday && !LuaConvert<ConsoleColor>.TryFromLua(engine, 1.5, out _)),
        ("nullable enum", () => engine.Invoke<DayOfWeek?, DayOfWeek?>(mirror, null) is null && engine.Invoke<DayOfWeek?, DayOfWeek?>(mirror, DayOfWeek.Monday) == DayOfWeek.Monday),
        ("byte enum", () => LuaConvert<HarnessSmall>.TryFromLua(engine, 200, out var s) && s == HarnessSmall.B && !LuaConvert<HarnessSmall>.TryFromLua(engine, 256, out _)),
        ("string", () => engine.Invoke<string, string>(mirror, "héllo") == "héllo"),
        ("registered", () => engine.Invoke<HarnessHandle, HarnessHandle>(mirror, new HarnessHandle(7)).Id == 7),
        ("unregistered", () => Throws<InvalidOperationException>(() => engine.Invoke<Version, int>(add, new Version(1, 0)))),
        ("wrong result", () => Throws<LuaException>(() => engine.Invoke<int, string, double>(three), "result #3 of 'three' is a table where a number was expected")),
    };
    foreach (var (name, check) in checks)
    {
        var ok = check();
        failed += ok ? 0 : 1;
        Console.WriteLine($"typed {name,-15} {(ok ? "ok" : "FAILED")}");
    }

    static bool Throws<TException>(Action action, string? message = null)
        where TException : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (TException e)
        {
            return message is null || e.Message == message;
        }
    }
}

// Generated bindings (add-interop-runtime, add-generated-objects): members, identity, a strict argument's message, a typed
// call, and a derived class.
{
    var engine = TestLua.Engine();
    var player = new HarnessPlayer { Health = 5 };
    var binding = engine.Binding<HarnessPlayer.LuaBinding>();
    engine.SetGlobal("p", player); // not registered: the object knows its binding (add-host-conveniences)
    engine.Globals[engine.CreateString("q")] = binding.ToLua(player);
    Console.WriteLine("bound global " + ReferenceEquals(engine.GetGlobal<HarnessPlayer>("p"), player));
    Console.WriteLine("bound " + engine.Eval("p.health = p.health + 1 p:heal(2) return p.health, p == q, p.other, pcall(p.heal, p, 'x')"));
    Console.WriteLine($"bound typed {engine.Invoke<HarnessPlayer, double>(engine.Compile("return (...).health"), player):R}");
    engine.Globals[engine.CreateString("m")] = binding.ToLua(new HarnessMage { Health = 1, Friend = player });
    Console.WriteLine("bound derived " + engine.Eval("m:heal(3) m.mana = 4 return m.health, m.mana, m.friend == p, p.mana, pcall(function() m.friend = 1 end)"));
    Console.WriteLine("bound methods " + engine.Eval("local v = {1, 2, 3} return p:give(1), p:give('x'), p:give(m), p:give(v), v[1], p:join('-', 'a', nil, 'c'), pcall(p.give, p, true)"));
    Console.WriteLine("bound out " + engine.Eval("return p:try_find('rope', 1)"));

    // Class objects (add-class-objects): constructors, static members, an enum's table, and a generic method closed for a
    // reference and a value type.
    engine.Globals[engine.CreateString("Mage")] = engine.Binding<HarnessMage.LuaBinding>().ClassObject;
    engine.Globals[engine.CreateString("Small")] = HarnessSmallLua.CreateTable(engine);
    Console.WriteLine("class " + engine.Eval("local x = Mage.new(4) Mage.made = Mage.made + 1 return x.mana, Mage.new().mana, Mage.made, Mage.limit, Mage.pick(Small.b), getmetatable(Mage), pcall(function() Mage.new = 1 end)"));
    Console.WriteLine("class generic " + engine.Eval("return Mage.new(4):get(Mage).mana, Mage.new(4):get('int'), pcall(m.get, m, 'x')"));

    // Events and delegate parameters (add-events): value and reference arguments, a result, the same function removed, a
    // handler's error, and events left behind by Dispose.
    var errors = new List<string>();
    engine = TestLua.Engine(new LuaEngineOptions { HandlerError = e => errors.Add(e.Message) });
    var mage = new HarnessMage { Mana = 3 };
    engine.Globals[engine.CreateString("m")] = engine.Binding<HarnessMage.LuaBinding>().ToLua(mage);
    engine.Globals[engine.CreateString("Mage")] = engine.Binding<HarnessMage.LuaBinding>().ClassObject;
    engine.Eval("log = '' function cast(spell, power, by) log = log .. spell .. power .. tostring(by == m) .. ' ' return power * 2 end m:add_cast(cast) Mage.add_tick(function(t) log = log .. t end)");
    var doubled = mage.RaiseCast("fire", 2.5);
    HarnessMage.RaiseTick(7);
    Console.WriteLine($"event {doubled:R} " + engine.Eval("return log, m:choose(function(mana) return mana == 3 end), pcall(m.choose, m, 1)"));
    engine.Eval("m:remove_cast(cast) m:add_cast(function() error('oops', 0) end)");
    Console.WriteLine($"event error {mage.RaiseCast("ice", 1):R} {string.Join(',', errors)}");
    engine.Dispose();
    Console.WriteLine($"event disposed {mage.RaiseCast("ice", 1)?.ToString() ?? "none"} {HarnessMage.RaiseTick(8)}");
}

// Generated libraries (add-generated-modules): functions of an object and of a class of .NET's, constants, an event, and what
// the host adds.
{
    var engine = TestLua.Engine();
    var module = new HarnessModule("oz");
    engine.Open(module, new HarnessMath());
    Console.WriteLine("module " + engine.Eval("return game.limit, game.world, game.say('hi'), game.say(2), game.Mage.new(4).mana, pcall(game.say, {})"));
    engine.Eval("game.add_saved(function(n) saved = n end)");
    module.Save(5);
    Console.WriteLine("module others " + engine.Eval("return saved, harness_math.clamp(7, 1, 3), harness_math.clamp(0.5, 1, 3), harness_math.pi"));
}

// Jobs (add-scheduler): one that waits for time, one that calls an async method, a failed task, results converted to value and
// reference types, and a stopped job. The host completes the tasks, so the order is always the same.
{
    var errors = new List<string>();
    var engine = TestLua.Engine(new LuaEngineOptions { HandlerError = e => errors.Add(e.Message) });
    using var scheduler = new LuaScheduler(engine);
    var files = new HarnessFiles();
    engine.Open(files, scheduler);
    engine.Eval("log = ''");
    scheduler.Start(engine.Compile("for i = 1, 3 do log = log .. i wait(1) end error('done', 0)"));
    var length = scheduler.RunAsync<int>(engine.Compile("local size, text = files.size('a'), files.read('b') log = log .. text return size + #text"));
    var failed2 = scheduler.RunAsync<string>(engine.Compile("local ok, e = pcall(files.fail) return tostring(e)"));
    var stopped = scheduler.RunAsync(engine.Compile("while true do wait() end"), default, new CancellationToken(canceled: true));
    files.Sizes.SetResult(40);
    scheduler.RunPending();
    files.Texts.SetResult("text");
    for (var i = 0; i < 3; i++)
    {
        scheduler.Tick(1);
    }

    Console.WriteLine($"jobs {length.Result} {failed2.Result} {stopped.IsCanceled} {scheduler.Count} {string.Join(',', errors)} " + engine.Eval("return log, pcall(wait, 1)"));
}

// Finalizers (add-userdata-finalizers): NativeAOT has a collector of its own build. Handlers in order, an error, a weak table
// that dies with its proxy and comes back, and proxies that a script drops while it runs.
{
    var engine = TestLua.Engine();
    engine.Open(LuaLibraries.Safe);
    Console.WriteLine("finalizers " + engine.Eval("""
        local log = {}
        local function proxy(gc) local p = newproxy(true) getmetatable(p).__gc = gc return p end
        local function drop()
          for i = 1, 3 do proxy(function() log[#log + 1] = i end) end
          local p = proxy(function(p) local w = getmetatable(p).w log[#log + 1] = w[p] .. w.name .. tostring(w.value) end)
          local w = setmetatable({}, { __mode = 'kv' })
          w[p], w.name, w.value = 'key ', 'name ', p
          getmetatable(p).w = w
        end
        drop()
        collectgarbage()
        local ok, message = pcall(function() proxy(function() error('raised', 0) end) collectgarbage() end)
        local n, made = 0, 0
        local function count() n = n + 1 end
        local function many() for i = 1, 200000 do proxy(count) made = made + 1 end end
        many()
        local during = n > 0
        collectgarbage()
        return table.concat(log, ' '), message, during, n == made
        """));
}

// Generated contracts (add-generated-contracts): a Lua class as an interface, with a property, a member that the interface has a
// body for, a contract as an argument, and an error.
{
    var engine = TestLua.Engine();
    engine.RegisterContract<IHarnessPlugin, IHarnessPluginLua>();
    var plugin = engine.Invoke<IHarnessPlugin>(engine.Compile(
        "Plugin = {} Plugin.__index = Plugin function Plugin:score(hp, other) return hp * self.speed + (other and other.speed or 0) end p = setmetatable({ speed = 2 }, Plugin) return p"));
    Console.WriteLine($"contract {plugin.Score(4, null):R} {plugin.Score(4, plugin):R} {plugin.Twice(3):R}");
    plugin.Speed = 5;
    engine.Eval("function Plugin:twice(hp) return -hp end");
    Console.WriteLine($"contract changed {plugin.Speed:R} {plugin.Twice(3):R} " + engine.Eval("return p.speed"));
    engine.Eval("p.score = 1");
    try
    {
        plugin.Score(1, null);
    }
    catch (LuaException e)
    {
        Console.WriteLine("contract error " + e.Message);
    }

    // Methods that return tasks (add-contract-tasks): results of value and reference types, none, a body, and an error.
    var scheduler = new LuaScheduler(engine);
    engine.Open(scheduler);
    engine.RegisterContract<IHarnessQuest, IHarnessQuestLua>(scheduler);
    var quest = engine.Invoke<IHarnessQuest>(engine.Compile(
        "return { size = function(self, n) wait(1) return n + 1 end, title = function() wait(1) return 'ring' end, rest = function() error('tired', 0) end }"));
    var (size, title, rest) = (quest.Size(4), quest.Title(), quest.Rest().AsTask());
    var waited = !size.IsCompleted;
    scheduler.Tick(1);
    Console.WriteLine($"contract tasks {waited} {size.Result} {title.Result} {quest.Rank().Result} {rest.Exception!.InnerException!.Message}");
}

// Generated table conversions (add-generated-tables): a shape with collections of value and reference types, init members set
// through an UnsafeAccessor, a member of a binding, a failure's place, and a table that contains itself.
{
    var engine = TestLua.Engine();
    engine.RegisterMarshaler<HarnessConfig, HarnessConfig.LuaShape>();
    var config = engine.Invoke<HarnessConfig>(engine.Compile(
        "return { name = 'c', sizes = { 1, 2 }, items = { { id = 1 }, { id = 2, tags = { 'a', 'b' } } }, moods = { [200] = 0.5 } }"));
    Console.WriteLine($"table {config.Name} {config.Level} {config.Sizes.Sum()} {config.Items[1].Id} {string.Join(',', config.Items[1].Tags!)} {config.Moods![HarnessSmall.B]:R}");
    config = engine.Invoke<HarnessConfig>(engine.Compile("return { name = 'c', level = 4, items = { { id = 1 }, { id = 2, tags = { 'a', 'b' }, count = 5 } }, moods = { [200] = 0.5 } }"));
    Console.WriteLine($"table init {config.Level} {config.Items[0].Count} {config.Items[1].Count}");
    var function = engine.Compile("local c = ... return c.name .. c.level .. #c.items .. c.items[2].tags[2] .. c.moods[200]");
    Console.WriteLine("table back " + engine.Invoke<HarnessConfig, string>(function, config));
    engine.Globals[engine.CreateString("p")] = engine.Binding<HarnessPlayer.LuaBinding>().ToLua(new HarnessPlayer());
    Console.WriteLine("table member " + engine.Eval("p.config = { name = 'd' } p.config.name = 'e' return p.config.name, pcall(function() p.config = { name = 'd', items = { { id = 'x' } } } end)"));
    Console.WriteLine("table cycle " + engine.Eval("local t = { name = 'd' } t.inner = t return pcall(function() p.config = t end)"));
}

// Live views (add-collection-views): elements of value and reference types, a read-only one, a key looked up without a
// string, a view copied, and a list made of a table.
{
    var engine = TestLua.Engine();
    var player = new HarnessPlayer();
    engine.Globals[engine.CreateString("p")] = engine.Binding<HarnessPlayer.LuaBinding>().ToLua(player);
    Console.WriteLine("view list " + engine.Eval("local v = p.marks v[1] = 5 v:insert(6) local s = 0 for i, x in v:iter() do s = s + i * x end return s, #v, v:remove(), pcall(function() v[9] = 1 end)"));
    Console.WriteLine("view dictionary " + engine.Eval("local d = p.stock d.rope = d.rope + 1 d.lamp = 'x' and 4 local s = 0 for k, x in d() do s = s + #k * x end d.rope = nil return s, #d, d.lamp"));
    Console.WriteLine("view read-only " + engine.Eval("return p.names[1], pcall(function() p.names[1] = 'x' end)"));
    Console.WriteLine("view exchanged " + engine.Eval("p.marks = { 1, 2, 3 } return p:total(p.marks), p:total({ 4 })"));
    Console.WriteLine($"view host {string.Join(',', player.Marks)} {string.Join(',', player.Stock)}");
}

// Typed views of a Lua table (add-table-views): numbers, strings, null, a nested struct and class, and a wrong entry.
{
    var engine = TestLua.Engine();
    var unit = new HarnessUnit(engine, engine.Invoke<LuaTable>(engine.Compile("unit = { name = 'a', level = 1, at = { x = 1.5 }, mount = { level = 2 } } return unit")));
    unit.Level += 2;
    unit.Title = unit.Name + "b";
    unit.Mount!.Level = 5;
    Console.WriteLine($"table view {unit.Name} {unit.Level} {unit.At.X:R} {unit.Rank?.ToString() ?? "none"} " + engine.Eval("return unit.level, unit.title, unit.mount.level"));
    unit.Mount = null;
    engine.Eval("unit.level = 'x'");
    try
    {
        Console.WriteLine($"table view FAILED: {unit.Level}");
        failed++;
    }
    catch (LuaException e)
    {
        Console.WriteLine($"table view error {e.Message}, {unit.Mount is null}");
    }
}

// Containment on a 256 KB thread: deep recursion completes, unbounded recursion and .NET nesting fail cleanly.
string containment = "";
var thread = new Thread(
    () =>
    {
        var engine = TestLua.Engine();
        var deep = engine.Eval("local function f(n) if n == 0 then return 0 end return 1 + f(n - 1) end return f(150000)");
        var overflow = engine.Eval("local function f() return 1 + f() end return pcall(f)");
        engine.Globals[engine.CreateString("host")] = engine.CreateFunction("host", static (ref LuaCallContext c) =>
        {
            Span<LuaValue> results = new LuaValue[1];
            c.Call(c[0], [c[0]], results);
            return 0;
        });
        var nesting = engine.Eval("local function f(self) host(self) end return pcall(f, f)");
        containment = $"deep {deep}\noverflow {overflow}\nnesting {nesting}";
    },
    256 * 1024);
thread.Start();
thread.Join();
Console.WriteLine(containment);

// The memory budget (engine R4, D-080): its sizes are right for this runtime's layouts, and a refusal comes at the same
// allocation under both.
foreach (var (name, charged, allocated) in Looah.Runtime.Tests.MemoryLayout.Check())
{
    failed += charged == allocated ? 0 : 1;
    Console.WriteLine($"size {name,-20} {charged} {(charged == allocated ? "ok" : $"FAILED: {allocated} allocated")}");
}

{
    var engine = TestLua.Engine(new LuaEngineOptions { MaxMemory = 4 << 20 });
    Console.WriteLine("memory " + engine.Eval("local n, t = 0, {} local ok, e = pcall(function() while true do n = n + 1 t[n] = { n } end end) t = nil return n, e"));
}

// Colliding keys (engine R4, D-082): the hash they fall back on is a secret of each process, and no order shows it. The
// digest is of the entries in order, so that the JIT's output and NativeAOT's are compared too.
{
    var first = HashProbe.FromAnotherProcess("Looah.AotHarness.dll");
    var second = HashProbe.FromAnotherProcess("Looah.AotHarness.dll");
    var keyed = first[0] != second[0];
    var ordered = first.AsSpan(1).SequenceEqual(second.AsSpan(1));
    failed += (keyed ? 0 : 1) + (ordered ? 0 : 1);
    Console.WriteLine($"keyed hash {(keyed ? "differs between processes" : "FAILED: is the same in two processes")}");
    var digest = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join('\n', first[1..])));
    Console.WriteLine($"order {(ordered ? "is the same" : "FAILED: differs")}, {first.Length - 1} lines, {Convert.ToHexStringLower(digest)}");
}

return failed == 0 ? 0 : 1;

[LuaEnum]
internal enum HarnessSmall : byte
{
    A,
    B = 200,
}

[LuaObject("Player")]
internal partial class HarnessPlayer
{
    [LuaMember]
    public double Health { get; set; }

    [LuaMember]
    public HarnessConfig? Config { get; set; }

    [LuaMember]
    public IList<int> Marks { get; set; } = new List<int> { 1 };

    [LuaMember, LuaCollectionView]
    public Dictionary<string, double> Stock { get; } = new() { ["rope"] = 1.5 };

    [LuaMember, LuaCollectionView(ReadOnly = true)]
    public string[] Names { get; } = ["ann"];

    [LuaMember]
    public int Total(int[] marks) => marks.Sum();

    [LuaMember]
    public void Heal(double amount) => Health += amount;

    [LuaMember]
    public string Give(int id) => "id " + id;

    [LuaMember]
    public string Give(string name, int count = 2) => name + " x" + count;

    [LuaMember]
    public string Give(HarnessPlayer to) => "to " + to.Health;

    [LuaMember]
    public int Give(Span<double> amounts)
    {
        amounts.Reverse();
        return amounts.Length;
    }

    [LuaMember]
    public bool TryFind(string name, out double price, ref int tries)
    {
        tries++;
        return Stock.TryGetValue(name, out price);
    }

    [LuaMember]
    public string Join(string separator, params ReadOnlySpan<string?> parts) => string.Join(separator, parts);
}

[LuaTable]
internal partial class HarnessConfig
{
    public required string Name { get; init; }

    public int Level { get; init; } = 3;

    public double[] Sizes { get; set; } = [];

    public List<HarnessItem> Items { get; set; } = [];

    public Dictionary<HarnessSmall, double>? Moods { get; set; }

    public HarnessConfig? Inner { get; set; }
}

[LuaTable]
internal readonly partial record struct HarnessItem(int Id, IReadOnlyList<string>? Tags = null)
{
    public int Count { get; init; } = 1;
}

[LuaTableView]
internal readonly partial struct HarnessUnit
{
    public partial string Name { get; }

    public partial int Level { get; set; }

    public partial string? Title { get; set; }

    public partial int? Rank { get; }

    public partial HarnessPosition At { get; }

    public partial HarnessMount? Mount { get; set; }
}

[LuaTableView]
internal readonly partial struct HarnessPosition
{
    public partial double X { get; set; }
}

[LuaTableView]
internal sealed partial class HarnessMount
{
    public partial int Level { get; set; }
}

[LuaObject("Mage")]
internal sealed partial class HarnessMage : HarnessPlayer
{
    [LuaMember]
    public const int Limit = 9;

    [LuaMember]
    public HarnessMage()
    {
    }

    [LuaMember]
    public HarnessMage(int mana) => Mana = mana;

    [LuaMember]
    public static int Made { get; set; }

    [LuaMember]
    public static HarnessSmall Pick(HarnessSmall small) => small;

    [LuaMember]
    [LuaGeneric(typeof(HarnessMage))]
    [LuaGeneric(typeof(int))]
    public T? Get<T>() => this is T self ? self : Mana is T mana ? mana : default;

    [LuaMember]
    public int Mana { get; set; }

    [LuaMember]
    public HarnessPlayer? Friend { get; set; }

    [LuaMember]
    public event Func<string, double, HarnessMage, double>? Cast;

    [LuaMember]
    public static event Action<int>? Tick;

    [LuaMember]
    public string Choose(Predicate<int> test) => test(Mana) ? "chosen" : "not chosen";

    public double? RaiseCast(string spell, double power) => Cast?.Invoke(spell, power, this);

    public static bool RaiseTick(int time)
    {
        Tick?.Invoke(time);
        return Tick is not null;
    }
}

[LuaModule("game")]
internal sealed partial class HarnessModule(string world)
{
    [LuaMember]
    public const int Limit = 9;

    [LuaMember]
    public readonly string World = world;

    [LuaMember]
    public event Action<int>? Saved;

    [LuaMember]
    public string Say(string text) => World + " " + text;

    [LuaMember]
    public static int Say(int number) => number * 2;

    public void Save(int slot) => Saved?.Invoke(slot);

    partial void OnInstall(LuaEngine engine, LuaTable table) =>
        table[engine.CreateString("Mage")] = engine.Binding<HarnessMage.LuaBinding>().ClassObject;
}

[LuaModule(Type = typeof(Math))]
[LuaInclude("Clamp", Parameters = new[] { typeof(double), typeof(double), typeof(double) })]
[LuaInclude("PI")]
internal sealed partial class HarnessMath;

[LuaModule("files")]
internal sealed partial class HarnessFiles
{
    public TaskCompletionSource<int> Sizes { get; } = new();

    public TaskCompletionSource<string> Texts { get; } = new();

    [LuaMember]
    public Task<int> Size(string name) => Sizes.Task;

    [LuaMember]
    public async ValueTask<string> Read(string name) => name + await Texts.Task;

    [LuaMember]
    public static Task Fail() => Task.FromException(new InvalidOperationException("no file"));
}

[LuaContract]
internal interface IHarnessPlugin
{
    double Speed { get; set; }

    double Score(double hp, IHarnessPlugin? other);

    double Twice(double hp) => 2 * Score(hp, this);
}

[LuaContract]
internal interface IHarnessQuest
{
    Task<int> Size(int more);

    Task<string> Title();

    ValueTask Rest();

    ValueTask<int> Rank() => new(3);
}

internal sealed record HarnessHandle(int Id);

internal readonly struct HarnessHandleMarshaler : ILuaMarshaler<HarnessHandle>
{
    public static string Expected => "a handle";

    public static LuaValue ToLua(LuaEngine engine, HarnessHandle value) => engine.CreateUserdata(value);

    public static bool TryFromLua(ref LuaReading reading, LuaValue value, out HarnessHandle result)
    {
        result = (value.TryGetUserdata(out var u) ? u.Value as HarnessHandle : null)!;
        return result is not null;
    }
}
