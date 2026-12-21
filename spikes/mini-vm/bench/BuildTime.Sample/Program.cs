using System.Diagnostics;
using MiniVm;

// Runs each bench script interpreted and (if compiled in) compiled at build time; prints median ms and a checksum of
// the results, which must match between the two, and between the JIT and NativeAOT builds.
var aot = System.Runtime.JitInfo.GetCompiledMethodCount() == 0;
Console.WriteLine($"Runtime: {(aot ? "NativeAOT" : "JIT")}, {Environment.Version}; compiled modules: {CompiledChunks.Modules.Count}");
Console.WriteLine();
Console.WriteLine("| Script | Interpreted (ms) | Compiled at build time (ms) | Speedup |");
Console.WriteLine("| --- | ---: | ---: | ---: |");
long sum = 29;
foreach (var script in new[] { "fib", "loops", "closures", "strings", "nbody", "spectral" })
{
    var (interp, r1) = Measure(script, compiled: false);
    sum = (sum * 31) + BitConverter.DoubleToInt64Bits(r1);
    if (CompiledChunks.TryGet("bench/" + script, out _))
    {
        var (comp, r2) = Measure(script, compiled: true);
        if (r1 != r2) throw new InvalidOperationException($"{script}: compiled {r2} != interpreted {r1}");
        Console.WriteLine($"| {script} | {interp:F1} | {comp:F1} | {interp / comp:F2}× |");
    }
    else
    {
        Console.WriteLine($"| {script} | {interp:F1} | - | - |");
    }
}

Console.WriteLine();
Console.WriteLine($"Checksum: {sum:X16}");

static (double Ms, double Result) Measure(string script, bool compiled)
{
    var e = new LuaEngine(Variant.Resumable)
    {
        UseCompiledModules = compiled,
        ModuleLoader = n => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "corpus", n + ".lua")),
    };
    e.Call(e.LoadModule("bench/" + script, out var origin));
    if (origin != (compiled ? ModuleOrigin.Compiled : ModuleOrigin.Interpreted)) throw new InvalidOperationException(origin.ToString());
    var bench = (LuaFunction)e.Globals["bench"].Ref!;
    var result = 0.0;
    for (var i = 0; i < 3; i++) result = e.Call(bench).Number;
    var times = new double[9];
    for (var i = 0; i < times.Length; i++)
    {
        var sw = Stopwatch.StartNew();
        result = e.Call(bench).Number;
        times[i] = sw.Elapsed.TotalMilliseconds;
    }

    Array.Sort(times);
    return (times[4], result);
}
