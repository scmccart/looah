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
foreach (var tier in Tier.All)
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
    var engine = new LuaEngine();
    var math = engine.CreateTable();
    math[engine.CreateString("sqrt")] = engine.CreateFunction("sqrt", static (ref LuaCallContext c) => c.Return(Math.Sqrt(c.CheckNumber(0))));
    math[engine.CreateString("pi")] = Math.PI;
    engine.Globals[engine.CreateString("math")] = math;
    var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Scripts", name + ".lua"));
    engine.Call(((LuaLoadResult.Loaded)engine.Load(source, "=" + name)).Function);
    var result = engine.Call(engine.Globals[engine.CreateString("bench")]);
    Console.WriteLine($"{name,-11} {result.AsNumber():R}");
}

// Typed calls and conversions (add-coroutines-and-host-calls 4.1, 4.2): the typeof folds, enums through Unsafe.As, the
// registry and the failure messages must behave as under the JIT.
{
    var engine = TestLua.Engine();
    engine.Eval("function add(a, b) return a + b end function three() return 1, 'two', {} end function mirror(p) return p end");
    var add = engine.Globals[engine.CreateString("add")];
    var three = engine.Globals[engine.CreateString("three")];
    var mirror = engine.Globals[engine.CreateString("mirror")];
    engine.RegisterConversion(new HarnessHandleConverter());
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

// A bound object (add-interop-runtime): members, identity, a strict argument's message, and a typed call.
{
    var engine = TestLua.Engine();
    var player = new HarnessPlayer { Health = 5 };
    var binding = engine.Binding<HarnessPlayerBinding>();
    engine.Globals[engine.CreateString("p")] = binding.ToLua(player);
    engine.Globals[engine.CreateString("q")] = binding.ToLua(player);
    Console.WriteLine("bound " + engine.Eval("p.health = p.health + 1 p:heal(2) return p.health, p == q, p.other, pcall(p.heal, p, 'x')"));
    Console.WriteLine($"bound typed {engine.Invoke<HarnessPlayer, double>(engine.Compile("return (...).health"), player):R}");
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

internal enum HarnessSmall : byte
{
    A,
    B = 200,
}

internal sealed class HarnessPlayer
{
    public double Health { get; set; }
}

internal sealed class HarnessPlayerBinding : LuaObjectBinding<HarnessPlayer>, ILuaBinding<HarnessPlayerBinding>
{
    private HarnessPlayerBinding(LuaEngine engine)
        : base(engine, "Player")
    {
        DefineProperty("health", 0, canWrite: true);
        DefineMethod("heal", Heal);
    }

    public static HarnessPlayerBinding Create(LuaEngine engine) => new(engine);

    protected override LuaValue GetProperty(HarnessPlayer self, int id) => self.Health;

    protected override bool SetProperty(HarnessPlayer self, int id, LuaValue value)
    {
        if (!TryConvert<double>(value, out var health))
        {
            return false;
        }

        self.Health = health;
        return true;
    }

    private int Heal(ref LuaCallContext c)
    {
        Self(ref c).Health += c.Argument<double>(1);
        return 0;
    }
}

internal sealed record HarnessHandle(int Id);

internal sealed class HarnessHandleConverter : LuaConverter<HarnessHandle>
{
    public override LuaValue ToLua(LuaEngine engine, HarnessHandle value) => new LuaUserdata(value);

    public override bool TryFromLua(LuaEngine engine, LuaValue value, out HarnessHandle result)
    {
        result = (value.TryGetUserdata(out var u) ? u.Value as HarnessHandle : null)!;
        return result is not null;
    }
}
