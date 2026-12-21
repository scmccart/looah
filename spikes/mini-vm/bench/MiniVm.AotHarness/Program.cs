using System.Diagnostics;
using MiniVm;
using MiniVm.AotHarness;

// Task 4.3: runs the benchmark scripts on every variant with a Stopwatch, under the JIT
// (`dotnet run -c Release`) or as a NativeAOT binary, prints a markdown table, and a
// checksum of the results that must match between the two builds. Also measures how deep
// Lua recursion gets on a 1 MB thread with the reentrant frame model.

var aot = System.Runtime.JitInfo.GetCompiledMethodCount() == 0;
Console.WriteLine($"Runtime: {(aot ? "NativeAOT" : "JIT")}, {Environment.Version}");
Console.WriteLine();

if (args is ["calls"])
{
    // Calls-and-coroutines spike (task 5.1): coroutines, generated adapters, the scheduler and the error model,
    // each checked, plus the calls-bench scripts timed; the checksum must match between JIT and NativeAOT.
    CallsHarness.Run();
    return;
}

if (args is ["tailcalls"])
{
    // Tail-call spike (task 3.2): the tail-call corpus on every interpreter variant, compared with PUC-Rio's output.
    // The IL tier is trimmed away under NativeAOT, so this checks the interpreters' frame replacement.
    var failed = 0;
    foreach (var script in new[] { "deep", "method", "coroutines", "protected" })
    {
        var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "corpus", "tailcalls", script + ".lua"));
        var expected = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "corpus", "tailcalls", script + ".puc")).ReplaceLineEndings("\n");
        foreach (var variant in Enum.GetValues<Variant>())
        {
            if (script is "coroutines" or "protected" && variant != Variant.Resumable) continue;
            if (script == "method" && variant is Variant.HandlerTable or Variant.Stack) continue;
            var w = new StringWriter { NewLine = "\n" };
            try
            {
                new LuaEngine(variant, w).Run(source);
            }
            catch (LuaException ex)
            {
                w.Write("error: " + ex.Message + "\n");
            }

            var ok = w.ToString() == expected;
            if (!ok) failed++;
            Console.WriteLine($"{script,-11} {variant,-22} {(ok ? "matches PUC-Rio" : "DIFFERS: " + w.ToString().Split('\n')[0])}");
        }
    }

    Console.WriteLine(failed == 0 ? "All match." : $"{failed} differ.");
    return;
}

if (args is ["frames"])
{
    // Flyweights spike (task 3.2): the frame workloads under each candidate, same harness as the JIT run.
    Flyweights.FrameHarness.RunAll(Console.Out, repeat: 5, frames: 2000);
    return;
}

if (args is ["iltier"])
{
    // Tiered IL compiler spike (task 3.3): the tier is installed only under the dynamic-code guard and the feature
    // switch, so a NativeAOT build drops it and runs interpreter-only, with the same results.
    IlTierHarness.Run();
    return;
}

if (args is ["tables"])
{
    // Table spike (task 4.2): the table workloads on each layout, same Stopwatch method and checksum rule.
    var layouts = Enum.GetValues<TableLayout>();
    Console.WriteLine("| Script | " + string.Join(" | ", layouts) + " |");
    Console.WriteLine("| --- |" + string.Concat(Enumerable.Repeat(" ---: |", layouts.Length)));
    long tsum = 17;
    foreach (var script in new[] { "array", "hash_str", "hash_num", "globals", "oop", "iterate", "binary_trees", "nbody" })
    {
        var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "corpus", "tables-bench", script + ".lua"));
        var cells = new List<string>();
        foreach (var layout in layouts)
        {
            var (ms, result) = Measure(new LuaEngine(Variant.SwitchPacked, layout: layout), source);
            cells.Add(ms);
            tsum = (tsum * 31) + BitConverter.DoubleToInt64Bits(result);
        }

        Console.WriteLine($"| {script} (median ms) | " + string.Join(" | ", cells) + " |");
    }

    Console.WriteLine();
    Console.WriteLine($"Checksum: {tsum:X16}");
    return;
}

static (string Ms, double Result) Measure(LuaEngine e, string source)
{
    e.Run(source);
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
    return (times[times.Length / 2].ToString("F2", System.Globalization.CultureInfo.InvariantCulture), result);
}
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
