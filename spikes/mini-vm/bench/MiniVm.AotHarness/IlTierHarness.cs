using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using MiniVm;
using MiniVm.IlTier;

namespace MiniVm.AotHarness;

internal static class IlTierHarness
{
    public static void Run()
    {
        long sum = 23;
        var compiled = 0;
        Console.WriteLine("| Script | ms (median of 5) | result |");
        Console.WriteLine("| --- | ---: | ---: |");
        foreach (var script in new[] { "fib", "loops", "closures", "strings", "nbody", "spectral" })
        {
            var e = new LuaEngine(Variant.Resumable);
            if (RuntimeFeature.IsDynamicCodeSupported && TierFeature.IsEnabled)
                compiled += Install(e);
            e.Run(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "corpus", "bench", script + ".lua")));
            var bench = (LuaFunction)e.Globals["bench"].Ref!;
            var result = e.Call(bench).Number;
            var times = new double[5];
            for (var i = 0; i < times.Length; i++)
            {
                var sw = Stopwatch.StartNew();
                result = e.Call(bench).Number;
                times[i] = sw.Elapsed.TotalMilliseconds;
            }

            Array.Sort(times);
            sum = (sum * 31) + BitConverter.DoubleToInt64Bits(result);
            Console.WriteLine($"| {script} | {times[2]:F1} | {result:R} |");
        }

        var present = TierTypePresent();
        Console.WriteLine();
        Console.WriteLine($"Tier engaged: {compiled > 0}");
        Console.WriteLine($"IlCompiler type present: {present}");
        Console.WriteLine($"Checksum: {sum:X16}");
    }

    /// <summary>Whether the tier's type survived trimming. The name is assembled at run time so the trimmer can't see it as a constant and keep the type for it.</summary>
    [UnconditionalSuppressMessage("Trimming", "IL2057", Justification = "The probe exists to observe whether trimming removed the type.")]
    private static bool TierTypePresent()
    {
        var name = string.Join(".", new[] { "MiniVm", "IlTier", "IlCompiler" }) + ", " + string.Concat("MiniVm.", "IlTier");
        return Type.GetType(name, throwOnError: false) is not null;
    }

    [RequiresDynamicCode("Installs the IL tier.")]
    private static int Install(LuaEngine e)
    {
        IlCompiler.Install(e, new TierOptions { CallThreshold = 1 });
        return 1;
    }
}
