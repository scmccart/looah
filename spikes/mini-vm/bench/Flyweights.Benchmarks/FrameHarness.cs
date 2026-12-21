using System.Diagnostics;
using System.Globalization;
using MiniVm;

namespace Flyweights;

/// <summary>One frame workload under one configuration: something that can run a frame and give a checksum.</summary>
public interface IFrameWorkload
{
    void Frame(double dt);

    double Checksum();
}

public sealed class ScriptWorkload(FrameRunner r) : IFrameWorkload
{
    public void Frame(double dt) => r.Frame(dt);

    public double Checksum() => r.Checksum();
}

public sealed class HostWorkload(InteropWorkload w) : IFrameWorkload
{
    public void Frame(double dt) => w.Frame(dt);

    public double Checksum() => w.Checksum();
}

/// <summary>What one measured run gave (design D1).</summary>
public readonly record struct FrameStats(
    double BytesPerFrame,
    double P50Us,
    double P99Us,
    double MaxUs,
    double Gen0Per1000,
    double Gen1Per1000,
    double Gen2Per1000,
    double TotalPauseMs,
    double MaxPauseMs,
    double PeakHeapMb,
    double Checksum);

/// <summary>
/// The frame harness (flyweights spike, design D1): warm up, collect fully, then run a fixed number of frames,
/// recording each frame's time and allocated bytes, and the collections and pauses over the run.
/// </summary>
public static class FrameHarness
{
    public static readonly string[] Scripts = ["particles", "ui", "ai", "events"];

    public static readonly (string Name, EngineOptions Options)[] Configs =
    [
        ("off", EngineOptions.Default),
        ("shapes", new() { TableShapes = true }),
        ("strings", new() { StringFlyweights = true }),
        ("pool:objectpool", new() { CoroutinePool = PoolKind.ObjectPool }),
        ("pool:freelist", new() { CoroutinePool = PoolKind.FreeList }),
        ("all", new() { TableShapes = true, StringFlyweights = true, CoroutinePool = PoolKind.FreeList }),
    ];

    public static string CorpusPath(string sub, string name) => Path.Combine(AppContext.BaseDirectory, "corpus", sub, name + ".lua");

    /// <summary>The workloads: the four scripts, then the interop script in each form.</summary>
    public static IEnumerable<(string Name, Func<EngineOptions, IFrameWorkload> Make)> Workloads()
    {
        foreach (var s in Scripts)
        {
            var src = File.ReadAllText(CorpusPath("frames", s));
            yield return (s, o => new ScriptWorkload(new FrameRunner(src, o)));
        }

        var interop = File.ReadAllText(CorpusPath("frames-host", "interop"));
        foreach (var form in Enum.GetValues<InteropForm>())
            yield return ("interop:" + form.ToString().ToLowerInvariant(), o => new HostWorkload(new InteropWorkload(interop, o, form)));
    }

    public static FrameStats Measure(IFrameWorkload w, int warmup = 200, int frames = 2000)
    {
        const double dt = 1.0 / 60;
        for (var i = 0; i < warmup; i++) w.Frame(dt);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var ticks = new long[frames];
        var bytes = new long[frames];
        var g0 = GC.CollectionCount(0);
        var g1 = GC.CollectionCount(1);
        var g2 = GC.CollectionCount(2);
        var pause0 = GC.GetTotalPauseDuration();
        var maxPause = TimeSpan.Zero;
        var peakHeap = 0L;
        var lastGc = GC.CollectionCount(0);
        for (var i = 0; i < frames; i++)
        {
            var a0 = GC.GetAllocatedBytesForCurrentThread();
            var t0 = Stopwatch.GetTimestamp();
            w.Frame(dt);
            ticks[i] = Stopwatch.GetTimestamp() - t0;
            bytes[i] = GC.GetAllocatedBytesForCurrentThread() - a0;

            // GetGCMemoryInfo allocates, so it is read only after a collection, outside the frame's own numbers.
            var gcs = GC.CollectionCount(0);
            if (gcs != lastGc)
            {
                lastGc = gcs;
                var info = GC.GetGCMemoryInfo(GCKind.Any);
                foreach (var p in info.PauseDurations)
                    if (p > maxPause)
                        maxPause = p;
                peakHeap = Math.Max(peakHeap, info.HeapSizeBytes);
            }
        }

        var total = GC.GetTotalPauseDuration() - pause0;
        peakHeap = Math.Max(peakHeap, GC.GetTotalMemory(false));
        var us = ticks.Select(t => t * 1e6 / Stopwatch.Frequency).Order().ToArray();
        var per1000 = 1000.0 / frames;
        return new FrameStats(
            bytes.Average(),
            us[frames / 2],
            us[(int)(frames * 0.99)],
            us[^1],
            (GC.CollectionCount(0) - g0) * per1000,
            (GC.CollectionCount(1) - g1) * per1000,
            (GC.CollectionCount(2) - g2) * per1000,
            total.TotalMilliseconds,
            maxPause.TotalMilliseconds,
            peakHeap / (1024.0 * 1024),
            w.Checksum());
    }

    /// <summary>Medians over <paramref name="repeat"/> runs, each on a fresh engine; returns the spread of bytes/frame too.</summary>
    public static (FrameStats Median, double BytesMin, double BytesMax) MeasureRepeated(Func<IFrameWorkload> make, int repeat, int frames)
    {
        var runs = new List<FrameStats>();
        for (var i = 0; i < repeat; i++) runs.Add(Measure(make(), frames: frames));
        static double Med(IEnumerable<double> xs)
        {
            var a = xs.Order().ToArray();
            return a[a.Length / 2];
        }

        var m = new FrameStats(
            Med(runs.Select(r => r.BytesPerFrame)),
            Med(runs.Select(r => r.P50Us)),
            Med(runs.Select(r => r.P99Us)),
            Med(runs.Select(r => r.MaxUs)),
            Med(runs.Select(r => r.Gen0Per1000)),
            Med(runs.Select(r => r.Gen1Per1000)),
            Med(runs.Select(r => r.Gen2Per1000)),
            Med(runs.Select(r => r.TotalPauseMs)),
            Med(runs.Select(r => r.MaxPauseMs)),
            Med(runs.Select(r => r.PeakHeapMb)),
            runs[0].Checksum);
        return (m, runs.Min(r => r.BytesPerFrame), runs.Max(r => r.BytesPerFrame));
    }

    /// <summary>Runs every workload under every configuration and prints a markdown table per workload.</summary>
    public static void RunAll(TextWriter o, int repeat = 5, int frames = 2000, Func<string, bool>? filter = null)
    {
        foreach (var (name, make) in Workloads())
        {
            if (filter is not null && !filter(name)) continue;
            o.WriteLine($"### {name}");
            o.WriteLine();
            o.WriteLine("| Config | B/frame (min–max) | p50 µs | p99 µs | max µs | gen0/1k | gen1/1k | gen2/1k | pause ms (total) | max pause ms | peak heap MB | checksum |");
            o.WriteLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |");
            foreach (var (cname, options) in Configs)
            {
                var (s, lo, hi) = MeasureRepeated(() => make(options), repeat, frames);
                o.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"| {cname} | {s.BytesPerFrame:N0} ({lo:N0}–{hi:N0}) | {s.P50Us:F1} | {s.P99Us:F1} | {s.MaxUs:F1} | {s.Gen0Per1000:F1} | {s.Gen1Per1000:F2} | {s.Gen2Per1000:F2} | {s.TotalPauseMs:F2} | {s.MaxPauseMs:F2} | {s.PeakHeapMb:F1} | {s.Checksum:R} |"));
                o.Flush();
            }

            o.WriteLine();
        }
    }
}
