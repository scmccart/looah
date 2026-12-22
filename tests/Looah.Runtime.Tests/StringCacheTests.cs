using System.Runtime.CompilerServices;

namespace Looah.Runtime.Tests;

/// <summary>Sharing, replacement and release in an engine's string cache (design D2).</summary>
[Collection(nameof(ProcessMemory))]
public class StringCacheTests
{
    [Fact]
    public void Repeated_short_strings_are_shared()
    {
        var cache = new StringCache();
        Assert.Same(cache.Get("name"), cache.Get("name"u8));
        Assert.Same(cache.Get("ab"), cache.Concat(cache.Get("a"), cache.Get("b")));
        Assert.Same(LuaString.Empty, cache.Get(""u8));
    }

    [Fact]
    public void Long_strings_are_not_shared()
    {
        var cache = new StringCache();
        var text = new string('x', LuaString.ShortLength + 1);
        Assert.NotSame(cache.Get(text), cache.Get(text));
    }

    [Fact]
    public void A_disabled_cache_shares_nothing()
    {
        var cache = StringCache.Disabled();
        Assert.NotSame(cache.Get("name"), cache.Get("name"));
        Assert.NotSame(cache.Pin("name"u8, null), cache.Pin("name"u8, null));
    }

    [Fact]
    public void A_new_string_replaces_the_one_in_its_slot()
    {
        var cache = new StringCache(recentSize: 1);
        var first = cache.Get("first");
        cache.Get("second");
        Assert.NotSame(first, cache.Get("first"));
        Assert.Equal(first, cache.Get("first"));
    }

    [Fact]
    public void Pinned_constants_survive_any_number_of_other_strings()
    {
        var cache = new StringCache(recentSize: 16);
        var owner = new object();
        var constant = cache.Pin("field"u8, owner);
        for (var i = 0; i < 10_000; i++)
        {
            cache.Get("s" + i);
        }

        Assert.Same(constant, cache.Get("field"));
        Assert.Same(constant, cache.Pin("field"u8, new object()));
        GC.KeepAlive(owner);
    }

    [Fact]
    public void A_constant_already_in_the_recent_part_is_reused()
    {
        var cache = new StringCache();
        var runtime = cache.Get("x");
        Assert.Same(runtime, cache.Pin("x"u8, null));
    }

    [Fact]
    public void A_dropped_functions_constants_are_released()
    {
        var cache = new StringCache(recentSize: 1);
        var weak = PinForDroppedOwner(cache);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        // Pinning more forces the part to grow, and it sweeps dead owners first.
        var keep = new object();
        for (var i = 0; i < 64; i++)
        {
            cache.Pin(System.Text.Encoding.ASCII.GetBytes("live" + i), keep);
        }

        Assert.True(cache.PinnedCount <= 64);
        GC.Collect();
        Assert.False(weak.IsAlive);
        GC.KeepAlive(keep);
    }

    [Fact]
    public void A_sweep_releases_unloaded_constants_and_shrinks_the_pinned_part()
    {
        var cache = new StringCache();
        var kept = cache.Pin("kept"u8, null);
        var weak = PinManyForDroppedOwner(cache, 10_000);
        Assert.True(cache.PinnedCount > 10_000);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        cache.Sweep();
        Assert.Equal(1, cache.PinnedCount);
        Assert.Same(kept, cache.Get("kept"));
        GC.Collect();
        Assert.False(weak.IsAlive);
    }

    [Fact]
    public void Pinning_an_empty_constant_gives_the_empty_string() =>
        Assert.Same(LuaString.Empty, new StringCache().Pin(""u8, new object()));

    [Fact]
    public void The_default_limit_stops_doubling_well_before_memory_runs_out() =>
        Assert.Equal(256 * 1024 * 1024, new StringCache().MaxLength);

    [Fact]
    public void Host_names_stay_pinned_for_the_engine_life()
    {
        var cache = new StringCache(recentSize: 1);
        var name = cache.Pin("print"u8, null);
        for (var i = 0; i < 1000; i++)
        {
            cache.Pin(System.Text.Encoding.ASCII.GetBytes("k" + i), new object());
        }

        GC.Collect();
        cache.Pin("one more"u8, new object());
        Assert.Same(name, cache.Get("print"));
    }

    [Fact]
    public void A_pin_by_the_host_outlives_a_function_that_pinned_it_first()
    {
        var cache = new StringCache(recentSize: 1);
        var first = PinAndDrop(cache, "shared"u8.ToArray());
        cache.Pin("shared"u8, null);
        GC.Collect();
        for (var i = 0; i < 100; i++)
        {
            cache.Pin(System.Text.Encoding.ASCII.GetBytes("k" + i), null);
        }

        Assert.Same(first, cache.Get("shared"));
    }

    [Fact]
    public void Dropped_strings_are_collected()
    {
        var cache = new StringCache();
        Span<byte> buffer = stackalloc byte[16];
        for (var i = 0; i < 1000; i++)
        {
            cache.Get(Key(buffer, i));
        }

        var before = Collect();
        for (var i = 0; i < 10_000_000; i++)
        {
            cache.Get(Key(buffer, i));
        }

        var after = Collect();

        // The recent part holds at most 4,096 strings of under 100 bytes each, so growth beyond that is a leak.
        Assert.True(after - before < 1_000_000, $"memory grew by {after - before:N0} bytes");
        GC.KeepAlive(cache);
    }

    private static ReadOnlySpan<byte> Key(Span<byte> buffer, int i)
    {
        buffer[0] = (byte)'k';
        i.TryFormat(buffer[1..], out var written, provider: System.Globalization.CultureInfo.InvariantCulture);
        return buffer[..(written + 1)];
    }

    private static long Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        return GC.GetTotalMemory(forceFullCollection: true);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference PinForDroppedOwner(StringCache cache)
    {
        var constants = new object();
        return new WeakReference(cache.Pin("dropped"u8, constants));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference PinManyForDroppedOwner(StringCache cache, int count)
    {
        var constants = new object();
        LuaString? last = null;
        for (var i = 0; i < count; i++)
        {
            last = cache.Pin(System.Text.Encoding.ASCII.GetBytes("c" + i), constants);
        }

        return new WeakReference(last);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static LuaString PinAndDrop(StringCache cache, byte[] bytes) => cache.Pin(bytes, new object());
}
