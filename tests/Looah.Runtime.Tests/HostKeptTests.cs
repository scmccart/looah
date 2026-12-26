using System.Runtime.CompilerServices;

namespace Looah.Runtime.Tests;

/// <summary>The weak record of what conversions gave to the host (D-090).</summary>
[Collection(nameof(ProcessMemory))]
public sealed class HostKeptTests
{
    private readonly LuaEngine _engine = new();
    private readonly HostKept _kept = new();

    [Fact]
    public void An_object_counts_once_and_as_long_as_it_lives()
    {
        var held = new object();
        _kept.Keep(_engine.Memory, held, 1_000_000);
        _kept.Keep(_engine.Memory, held, 1_000_000);
        Fill(1000);
        GC.Collect();
        Assert.InRange(Measure(), 1_000_000, 1_100_000);
        GC.KeepAlive(held);
    }

    [Fact]
    public void The_places_of_dead_objects_are_used_again()
    {
        Fill(1000);
        GC.Collect();
        Fill(1000);
        GC.Collect();
        var before = _kept.Capacity;
        for (var round = 0; round < 20; round++)
        {
            Fill(500);
            GC.Collect();
        }

        Assert.Equal(before, _kept.Capacity);
    }

    [Fact]
    public void Room_goes_once_it_is_not_needed_or_is_much_of_the_limit()
    {
        Fill(1000);
        GC.Collect();
        Measure();
        Assert.Equal(1024, _kept.Capacity);
        Measure();
        Assert.Equal(16, _kept.Capacity);

        Fill(1000);
        GC.Collect();
        Measure(max: 1 << 20);
        Assert.Equal(16, _kept.Capacity);
    }

    [Fact]
    public void Live_objects_are_known_through_growth_and_shrinking()
    {
        var held = Enumerable.Range(0, 100).Select(_ => new object()).ToList();
        held.ForEach(o => _kept.Keep(_engine.Memory, o, 1000));
        Fill(10_000);
        GC.Collect();
        Measure();
        Measure();
        Assert.Equal(256, _kept.Capacity);
        held.ForEach(o => _kept.Keep(_engine.Memory, o, 1000));
        Assert.InRange(Measure(), 100_000, 120_000);
        GC.KeepAlive(held);
    }

    private long Measure(long max = 256 << 20)
    {
        var trace = new MemoryTrace();
        trace.Begin();
        _kept.MeasureMemory(trace, max);
        return trace.Finish();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Fill(int count)
    {
        for (var i = 0; i < count; i++)
        {
            _kept.Keep(_engine.Memory, new object(), 1000);
        }
    }
}
