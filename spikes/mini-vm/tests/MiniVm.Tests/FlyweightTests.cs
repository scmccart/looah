using System.Globalization;

namespace MiniVm.Tests;

/// <summary>Flyweights spike: every candidate keeps Lua 5.1's results (design D7).</summary>
public class FlyweightTests
{
    public static readonly Dictionary<string, EngineOptions> Configs = new()
    {
        ["off"] = EngineOptions.Default,
        ["shapes"] = new() { TableShapes = true },
        ["strings"] = new() { StringFlyweights = true },
        ["pool-objectpool"] = new() { CoroutinePool = PoolKind.ObjectPool },
        ["pool-freelist"] = new() { CoroutinePool = PoolKind.FreeList },
        ["all"] = new() { TableShapes = true, StringFlyweights = true, CoroutinePool = PoolKind.FreeList },
    };

    public static TheoryData<string, string> FrameCases()
    {
        var d = new TheoryData<string, string>();
        foreach (var c in Configs.Keys)
        foreach (var s in new[] { "particles", "ui", "ai", "events" })
            d.Add(c, s);
        return d;
    }

    public static TheoryData<string, string> ConformanceCases()
    {
        var d = new TheoryData<string, string>();
        foreach (var c in Configs.Keys)
        foreach (var f in Directory.GetFiles(Corpus.Dir("conformance"), "*.lua").Order())
            d.Add(c, Path.GetFileNameWithoutExtension(f));
        return d;
    }

    [Theory]
    [MemberData(nameof(FrameCases))]
    public void Frame_workloads_match_PUC_Rio(string config, string script)
    {
        var expected = double.Parse(Corpus.Puc("frames", script).Trim(), CultureInfo.InvariantCulture);
        var got = FrameRunner.Run(Corpus.Read("frames", script), Configs[config]);
        Assert.True(Math.Abs(got - expected) <= 1e-9 * Math.Max(1, Math.Abs(expected)), $"{got} vs PUC-Rio {expected}");
    }

    [Theory]
    [MemberData(nameof(ConformanceCases))]
    public void Conformance_corpus_passes_with_each_candidate(string config, string name)
    {
        var w = new StringWriter { NewLine = "\n" };
        var e = new LuaEngine(Variant.Resumable, w) { Options = Configs[config] };
        try
        {
            e.Run(Corpus.Read("conformance", name));
        }
        catch (LuaException ex)
        {
            w.Write("error: " + ex.Message + "\n");
        }

        Assert.Equal(Corpus.Expected(name), w.ToString());
    }

    /// <summary>Design D5: PUC-Rio 5.1 makes a new closure for every evaluation, so sharing upvalue-free closures (F3) would be visible.</summary>
    [Fact]
    public void Closure_identity_matches_PUC_Rio_so_closures_are_not_shared()
    {
        var w = new StringWriter { NewLine = "\n" };
        new LuaEngine(Variant.Resumable, w).Run(Corpus.Read("frames", "closure_identity"));
        Assert.Equal(Corpus.Puc("frames", "closure_identity"), w.ToString());
    }

    [Fact]
    public void Interop_forms_give_the_same_checksum_under_every_candidate()
    {
        var source = File.ReadAllText(Path.Combine(Corpus.Dir("frames-host"), "interop.lua"));
        double? reference = null;
        foreach (var options in Configs.Values)
        foreach (var form in Enum.GetValues<InteropForm>())
        {
            var w = new InteropWorkload(source, options, form);
            for (var i = 0; i < 100; i++) w.Frame(1.0 / 60);
            reference ??= w.Checksum();
            Assert.Equal(reference.Value, w.Checksum());
        }
    }

    // ---- F1: table shapes ----

    [Fact]
    public void Tables_with_the_same_keys_share_one_shape()
    {
        var e = new LuaEngine(Variant.Resumable) { Options = new() { TableShapes = true } };
        e.Run("A = { x = 1, y = 2 }  B = { x = 3, y = 4 }  C = {}  C.x = 5  C.y = 6");
        var a = (ShapedTable)e.Globals["A"].Ref!;
        var b = (ShapedTable)e.Globals["B"].Ref!;
        var c = (ShapedTable)e.Globals["C"].Ref!;
        Assert.Same(a.Shape, b.Shape);
        Assert.Same(a.Shape, c.Shape);
        Assert.Equal(2, a.Shape.Count);
    }

    [Fact]
    public void A_non_string_key_or_too_many_keys_falls_back_and_keeps_every_value()
    {
        var e = new LuaEngine(Variant.Resumable) { Options = new() { TableShapes = true } };
        e.Run("""
              A = { x = 1 }  A[1] = "one"
              B = {}  for i = 1, 20 do B["k" .. i] = i end
              """);
        var a = (ShapedTable)e.Globals["A"].Ref!;
        var b = (ShapedTable)e.Globals["B"].Ref!;
        Assert.False(a.IsShaped);
        Assert.False(b.IsShaped);
        Assert.Equal(1, a.Get("x").Number);
        Assert.Equal("one", a.Get(1).Ref);
        for (var i = 1; i <= 20; i++) Assert.Equal(i, b.Get("k" + i).Number);
    }

    [Fact]
    public void Clearing_fields_during_a_traversal_keeps_the_table_shaped()
    {
        var w = new StringWriter { NewLine = "\n" };
        var e = new LuaEngine(Variant.Resumable, w) { Options = new() { TableShapes = true } };
        e.Run("""
              T = { a = 1, b = 2, c = 3 }
              local n = 0
              for k in pairs(T) do T[k] = nil n = n + 1 end
              print(n, next(T))
              T.b = 5
              print(T.b, T.a)
              """);
        Assert.True(((ShapedTable)e.Globals["T"].Ref!).IsShaped);
        Assert.Equal("3\tnil\n5\tnil\n", w.ToString());
    }

    // ---- F2: string flyweights ----

    [Fact]
    public void Cached_concatenation_and_tostring_give_the_same_text_as_the_plain_path()
    {
        var cache = new StringCache();
        Value[] samples = ["", "a", "unit42", 0.0, -0.0, 1.0, -7.0, 1024.0, 1025.0, 99999999999999.0, 1e14, 1.5, -2.25, 1e100, double.NaN, new string('x', 39)];
        foreach (var a in samples)
        foreach (var b in samples)
            Assert.Equal(Ops.Concat(a, b).Ref, cache.Concat(a, b).Ref);
        foreach (var n in new[] { 0.0, -0.0, 5.0, -1024.0, 2048.0, 1e14, 0.1, double.PositiveInfinity })
            Assert.Equal(Value.FormatNumber(n), cache.FromNumber(n));
    }

    [Fact]
    public void A_cached_concatenation_returns_the_same_string_without_allocating()
    {
        var cache = new StringCache();
        Value a = "hp: ";
        Value b = 42.0;
        var first = cache.Concat(a, b).Ref;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++) Assert.Same(first, cache.Concat(a, b).Ref);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void The_string_cache_is_bounded_and_evicted_strings_are_collected()
    {
        var cache = new StringCache();
        var weak = Evicted(cache);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(weak.TryGetTarget(out _));
        Assert.True(cache.Misses > 100_000);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference<string> Evicted(StringCache cache)
    {
        var s = cache.Get("first entry");
        var weak = new WeakReference<string>(s);
        // 200,000 distinct strings through a 4,096-entry cache: the first one cannot survive in its slot.
        for (var i = 0; i < 200_000; i++) cache.Get("k" + i.ToString(CultureInfo.InvariantCulture));
        return weak;
    }

    // ---- F4: coroutine pooling ----

    public static TheoryData<PoolKind> Pools() => new(PoolKind.ObjectPool, PoolKind.FreeList);

    [Theory]
    [MemberData(nameof(Pools))]
    public void A_wrapped_coroutine_s_thread_is_reused_after_it_dies(PoolKind pool)
    {
        var e = new LuaEngine(Variant.Resumable) { Options = new() { CoroutinePool = pool } };
        var first = e.NewPoolableCoroutine(e.Load("return 1"));
        e.Resume(first, [], new Value[1], out _);
        e.ReleaseCoroutine(first);
        Assert.Same(first, e.NewPoolableCoroutine(e.Load("return 2")));
    }

    [Theory]
    [MemberData(nameof(Pools))]
    public void A_reused_thread_carries_nothing_from_its_last_coroutine(PoolKind pool)
    {
        var w = new StringWriter { NewLine = "\n" };
        var e = new LuaEngine(Variant.Resumable, w) { Options = new() { CoroutinePool = pool } };
        e.Run("""
              -- The first coroutine leaves a closure over one of its locals, then dies.
              local f = coroutine.wrap(function() local secret = "first" Leak = function() return secret end end)
              f()
              -- The second reuses the thread and writes the same stack slots.
              local g = coroutine.wrap(function() local other = "second" coroutine.yield(other) end)
              print(g(), Leak())
              local ok, err = pcall(f)
              print(ok, err)
              """);
        Assert.Equal("second\tfirst\nfalse\tcannot resume dead coroutine\n", w.ToString());
    }

    [Theory]
    [MemberData(nameof(Pools))]
    public void A_coroutine_Lua_obtained_with_running_is_never_pooled(PoolKind pool)
    {
        var e = new LuaEngine(Variant.Resumable) { Options = new() { CoroutinePool = pool } };
        e.Run("""
              local f = coroutine.wrap(function() Seen = coroutine.running() end)
              f()
              local g = coroutine.wrap(function() Next = coroutine.running() end)
              g()
              """);
        var seen = e.Globals["Seen"].Ref;
        Assert.IsType<LuaThread>(seen);
        Assert.NotSame(seen, e.Globals["Next"].Ref);
        Assert.Equal(CoStatus.Dead, ((LuaThread)seen!).Status);
    }

    /// <summary>A coroutine that calls its own wrapper: the inner call fails, but the coroutine stays alive (PUC-Rio output).</summary>
    [Theory]
    [InlineData(PoolKind.None)]
    [InlineData(PoolKind.ObjectPool)]
    [InlineData(PoolKind.FreeList)]
    public void A_coroutine_resuming_its_own_wrapper_fails_without_killing_it(PoolKind pool)
    {
        var w = new StringWriter { NewLine = "\n" };
        var e = new LuaEngine(Variant.Resumable, w) { Options = new() { CoroutinePool = pool } };
        e.Run("""
              local f
              f = coroutine.wrap(function()
                local ok, e = pcall(f)
                print(ok, e)
                coroutine.yield(1)
                local ok2 = pcall(f)
                print(ok2)
                return 2
              end)
              print(f())
              print(f())
              local ok, err = pcall(f)
              print(ok, err)
              """);
        Assert.Equal("false\tcannot resume running coroutine\n1\nfalse\n2\nfalse\tcannot resume dead coroutine\n", w.ToString());
    }

    [Fact]
    public void Coroutines_from_create_are_never_pooled()
    {
        var e = new LuaEngine(Variant.Resumable) { Options = new() { CoroutinePool = PoolKind.FreeList } };
        e.Run("""
              A = coroutine.create(function() end)
              coroutine.resume(A)
              B = coroutine.create(function() end)
              """);
        Assert.NotSame(e.Globals["A"].Ref, e.Globals["B"].Ref);
    }
}
