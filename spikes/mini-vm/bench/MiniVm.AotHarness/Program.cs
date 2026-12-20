using System.Diagnostics;
using MiniVm;

// Task 4.3: runs the benchmark scripts on every variant with a Stopwatch, under the JIT
// (`dotnet run -c Release`) or as a NativeAOT binary, prints a markdown table, and a
// checksum of the results that must match between the two builds. Also measures how deep
// Lua recursion gets on a 1 MB thread with the reentrant frame model.

var aot = System.Runtime.JitInfo.GetCompiledMethodCount() == 0;
Console.WriteLine($"Runtime: {(aot ? "NativeAOT" : "JIT")}, {Environment.Version}");
Console.WriteLine();
Console.WriteLine("| Script | " + string.Join(" | ", Enum.GetNames<Variant>()) + " |");
Console.WriteLine("| --- |" + string.Concat(Enumerable.Repeat(" ---: |", Enum.GetValues<Variant>().Length)));

long checksum = 17;
foreach (var script in new[] { "fib", "loops", "closures", "strings", "nbody", "spectral" })
{
    var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "corpus", "bench", script + ".lua"));
    var cells = new List<string>();
    foreach (var v in Enum.GetValues<Variant>())
    {
        var e = new LuaEngine(v);
        e.Run(source);
        var bench = (LuaFunction)e.Globals["bench"].Ref!;
        var result = 0.0;
        for (var i = 0; i < 3; i++) result = e.Call(bench).Number; // warm-up (lets the JIT reach tier 1)
        var times = new double[9];
        for (var i = 0; i < times.Length; i++)
        {
            var sw = Stopwatch.StartNew();
            result = e.Call(bench).Number;
            times[i] = sw.Elapsed.TotalMilliseconds;
        }

        Array.Sort(times);
        cells.Add(times[times.Length / 2].ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
        checksum = (checksum * 31) + BitConverter.DoubleToInt64Bits(result);
    }

    Console.WriteLine($"| {script} (median ms) | " + string.Join(" | ", cells) + " |");
}

Console.WriteLine();
foreach (var v in new[] { Variant.SwitchPackedReentrant, Variant.SwitchStructReentrant })
{
    // Warm the interpreter first so the JIT case measures tier-1 frames, as a long-running host would see.
    var warm = new LuaEngine(v);
    warm.Run(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "corpus", "bench", "fib.lua")));
    for (var i = 0; i < 5; i++) warm.Call((LuaFunction)warm.Globals["bench"].Ref!);

    var depth = 0;
    var t = new Thread(() =>
    {
        var e = new LuaEngine(v, maxDepth: int.MaxValue);
        try
        {
            e.Run("local function f(n) return f(n + 1) + 1 end return f(1)");
        }
        catch (LuaException)
        {
            depth = e.ReentrantDepth;
        }
    }, 1024 * 1024);
    t.Start();
    t.Join();
    Console.WriteLine($"{v}: Lua recursion depth on a 1 MB thread before the execution-stack guard: {depth}");
}

Console.WriteLine();
Console.WriteLine($"Checksum: {checksum:X16}");
