using System.Diagnostics;
using System.Globalization;

namespace Looah.AotHarness;

/// <summary>
/// Times the bench scripts on looah alone, for comparing NativeAOT with the JIT by one method (add-official-test-suite
/// 5.2). BenchmarkDotNet can't publish the other engines as NativeAOT. Run it with the argument <c>bench</c>.
/// </summary>
internal static class ScriptTimer
{
    private const int Samples = 15;
    private static readonly TimeSpan _warmup = TimeSpan.FromMilliseconds(700);
    private static readonly TimeSpan _sample = TimeSpan.FromMilliseconds(50);

    /// <summary>Prints each script's median time per call in microseconds, and the bytes it allocates per call.</summary>
    public static void Run()
    {
        var scripts = Path.Combine(AppContext.BaseDirectory, "Scripts");
        foreach (var path in Directory.EnumerateFiles(scripts, "*.lua").Order(StringComparer.Ordinal))
        {
            var engine = new LuaEngine();
            engine.Open(LuaLibraries.Safe);
            engine.Open(LuaLibraries.Package(LuaModuleSources.FromFileSystem(new LuaMemoryFileSystem())));
            engine.Call(((LuaLoadResult.Loaded)engine.Load(File.ReadAllBytes(path), "=bench")).Function);
            var bench = engine.Globals[engine.CreateString("bench")];

            var (calls, elapsed) = CallFor(engine, bench, _warmup);
            var perSample = Math.Max(1, (int)(calls * (_sample / elapsed)));
            var times = new double[Samples];
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < Samples; i++)
            {
                var start = Stopwatch.GetTimestamp();
                for (var call = 0; call < perSample; call++)
                {
                    engine.Call(bench);
                }

                times[i] = Stopwatch.GetElapsedTime(start).TotalMicroseconds / perSample;
            }

            var bytes = (GC.GetAllocatedBytesForCurrentThread() - before) / (Samples * perSample);
            Array.Sort(times);
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture, $"{Path.GetFileNameWithoutExtension(path),-16} {times[Samples / 2],12:F1} us {bytes,12} B"));
        }
    }

    private static (int Calls, TimeSpan Elapsed) CallFor(LuaEngine engine, LuaValue bench, TimeSpan duration)
    {
        var start = Stopwatch.GetTimestamp();
        var calls = 0;
        do
        {
            engine.Call(bench);
            calls++;
        }
        while (Stopwatch.GetElapsedTime(start) < duration);

        return (calls, Stopwatch.GetElapsedTime(start));
    }
}
