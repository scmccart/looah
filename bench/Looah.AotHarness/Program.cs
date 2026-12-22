using Looah;
using Looah.Conformance.Tests;
using Looah.Runtime.Tests.Interpreter;

// The interpreter under NativeAOT (engine R6): the PUC-Rio fixtures, the bench scripts' results, and the containment
// limits on a small stack. Prints nothing that differs between JIT and AOT, so CI can compare the two outputs; the
// exit code is 1 if a fixture differs from PUC-Rio's recorded output.
var aot = System.Runtime.JitInfo.GetCompiledMethodCount() == 0;
Console.Error.WriteLine($"Runtime: {(aot ? "NativeAOT" : "JIT")}, {Environment.Version}");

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

foreach (var script in Conformance.Scripts())
{
    foreach (var tier in Tier.All)
    {
        var label = $"{tier.Name} {script}";
        if (Conformance.SkipReason(script) is { } reason)
        {
            Console.WriteLine($"{label,-36} skipped: {reason}");
            continue;
        }

        var difference = Conformance.Check(tier, script);
        failed += difference is null ? 0 : 1;
        Console.WriteLine($"{label,-36} {(difference is null ? "matches PUC-Rio" : "DIFFERS from PUC-Rio")}");
        if (difference is not null)
        {
            Console.WriteLine(difference);
        }
    }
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

return failed == 0 ? 0 : 1;
