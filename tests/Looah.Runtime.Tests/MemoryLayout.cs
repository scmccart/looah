namespace Looah.Runtime.Tests;

/// <summary>
/// The sizes the memory budget charges against what .NET allocates for the same objects (engine R4, D-080): run by the
/// runtime tests under the JIT and by the AOT harness under NativeAOT, whose layouts could differ. A field added to one
/// of these types changes its size, and its constant in <see cref="MemoryBudget"/> must follow.
/// </summary>
internal static class MemoryLayout
{
    public static IEnumerable<(string Name, long Charged, long Allocated)> Check()
    {
        var engine = new LuaEngine();
        LuaHostFunction body = static (ref LuaCallContext c) => 0;
        var function = engine.CreateFunction("f", body);
        var key = engine.CreateString("key");
        var content = new object();

        yield return ("table", MemoryBudget.TableSize, Measure(static () => new LuaTable()));
        yield return ("table with an array", MemoryBudget.TableSize + MemoryBudget.ValueArrayBytes(10), Measure(static () => new LuaTable(10, 0)));
        yield return ("string", MemoryBudget.StringBytes(41), Measure(static () => LuaString.Create(new byte[41].AsSpan())) - Measure(static () => new byte[41]));
        yield return ("closure", MemoryBudget.ClosureSize, Measure(static () => new LuaClosure(null!, null!, LuaClosure.NoUpvalues)));
        yield return ("upvalue", MemoryBudget.UpvalueSize, Measure(static () => Upvalue.Closed(default)));
        yield return ("userdata", MemoryBudget.UserdataSize, Measure(() => new LuaUserdata(content)));
        yield return ("userdata's finalizer", MemoryBudget.FinalizerObjectSize, Measure(() => engine.Memory.Finalizers.Add(null!)));
        yield return ("metamethod cache", MemoryBudget.MetaCacheSize, Measure(static () => new MetaCache()));
        yield return ("weak store", MemoryBudget.WeakStoreSize, Measure(() => new WeakStore(weakKeys: true, weakValues: false, engine.Memory.WeakSweeper)));
        yield return ("weak store grown to 8 slots", MemoryBudget.WeakStoreSize + (2 * MemoryBudget.ArrayHeader) + (8 * WeakStore.EntrySize), Measure(() =>
        {
            var store = new WeakStore(weakKeys: true, weakValues: false, engine.Memory.WeakSweeper);
            for (var i = 0; i < 4; i++)
            {
                store.Set(i, i);   // numbers, so no handles
            }

            return store;
        }));
        yield return ("coroutine", LuaThread.NewCoroutineBytes, Measure(() => new LuaThread(engine, function, engine.MainThread)));

        yield return ("host function", MemoryBudget.HostFunctionObjectSize, Measure(() => new HostFunction("f", body)));
        yield return ("shape", MemoryBudget.ShapeObjectSize + 8 + MemoryBudget.ArrayHeader, Measure(() => new Shape(engine.Shapes, engine.Shapes.Root, [key], id: 0)));
    }

    // The bytes one call allocates: the average of many, after one that runs what only happens once.
    private static long Measure(Func<object> make)
    {
        const int Count = 1000;
        var kept = new object[Count];
        kept[0] = make();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < Count; i++)
        {
            kept[i] = make();
        }

        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        GC.KeepAlive(kept);
        return bytes / Count;
    }
}
