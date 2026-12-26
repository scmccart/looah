using System.Runtime.InteropServices;

namespace Looah;

/// <summary>
/// Drops the values an engine's weak tables still hold for keys that have been collected (D-081). One per engine.
/// </summary>
/// <remarks>
/// <para>A weak-keyed entry holds its value strongly, as in Lua 5.1, whose collector clears the entry when the key dies.
/// .NET clears only the handle on the key, so without this a value would stay until its own table is next rehashed: for
/// ever, in a table that is filled once.</para>
/// <para>A pass over the tables starts at the first write to any weak table after a full collection, and each write
/// advances it by at most <see cref="SlotsPerWrite"/> slots. So no sequence of writes and collections makes a write do
/// more, whatever the number and size of the tables. A pass isn't restarted by another collection, which would let
/// frequent ones keep it from ever reaching the end; the next pass sees to what died meanwhile.</para>
/// </remarks>
internal sealed class WeakSweeper
{
    /// <summary>What a registered table adds to the list, with its handle: charged when the table becomes weak.</summary>
    public const int StoreSize = 16 + WeakStore.HandleSize;

    /// <summary>The engine's budget, which the tables' growth is charged to; null for a table made without an engine.</summary>
    public MemoryBudget? Memory { get; init; }

    /// <summary>The most slots one write visits.</summary>
    public const int SlotsPerWrite = 32;

    // What a table counts as, however small or dead, so the number of tables is bounded too.
    private const int SlotsPerTable = 4;

    // Null until there is a weak table.
    private StoreList? _stores;

    private bool _sweeping;
    private int _collections;   // full collections when the last pass started
    private int _store;         // where the pass is: a table and a slot in it
    private int _slot;

    /// <summary>Slots visited by sweeps and by rehashes of weak tables, so tests can bound the work without a clock.</summary>
    public long Work { get; set; }

    /// <summary>The tables a pass visits (tests).</summary>
    public int Tables => _stores?.Handles.Count ?? 0;

    /// <summary>Adds a table that holds a collectable value for a weak key, once per table.</summary>
    public void Register(WeakStore store) => _stores!.Handles.Add(new WeakGCHandle<WeakStore>(store));

    /// <summary>A table is about to be made.</summary>
    public void Prepare() => _stores ??= new StoreList();

    /// <summary>
    /// Called by the finalizer of <paramref name="store"/>: has the engine's thread empty it at the next measurement.
    /// Returns false if the engine is garbage too.
    /// </summary>
    public bool TryReleaseLater(WeakStore store) => _stores!.TryPush(store);

    /// <summary>A weak table is about to be written: starts a pass if a full collection has run, or continues one.</summary>
    public void BeforeWrite()
    {
        if (!_sweeping)
        {
            if (Tables == 0 || GC.CollectionCount(2) == _collections)
            {
                return;
            }

            Begin();
        }

        Advance(SlotsPerWrite);
    }

    /// <summary>Runs a whole pass: work in proportion to the tables, for a caller that has just collected.</summary>
    public void SweepAll()
    {
        Begin();
        while (_sweeping)
        {
            Advance(int.MaxValue);
        }
    }

    private void Begin()
    {
        _collections = GC.CollectionCount(2);
        _sweeping = true;
        _store = 0;
        _slot = 0;
    }

    /// <summary>Whether stores wait to be emptied.</summary>
    public bool HasReleased => _stores is { HasReleased: true };

    /// <summary>Takes the stores that were found dead twice, for <see cref="EndRelease"/>.</summary>
    public WeakStore? TakeReleased() => _stores?.TakeReleased();

    /// <summary>
    /// Empties the stores from <paramref name="released"/> on that nothing leads to. Call it after a trace that has marked
    /// all there is, userdata that wait included. Not in steps: it takes no longer than filling them did.
    /// </summary>
    public void EndRelease(WeakStore? released)
    {
        while (released is not null)
        {
            var next = released.NextReleased;
            released.NextReleased = null;
            released.EndRelease();
            released = next;
        }
    }

    private void Advance(int slots)
    {
        while (slots > 0)
        {
            if (_store >= Tables)
            {
                _sweeping = false;
                break;
            }

            var handles = _stores!.Handles;
            if (!handles[_store].TryGetTarget(out var store))
            {
                handles[_store].Dispose();
                handles[_store] = handles[^1];
                handles.RemoveAt(handles.Count - 1);
                slots -= SlotsPerTable;
                continue;
            }

            var visited = store.Sweep(_slot, slots);
            Work += visited;
            _slot += visited;
            slots -= Math.Max(visited, SlotsPerTable);
            if (_slot >= store.Capacity)
            {
                _store++;
                _slot = 0;
            }
        }

        GC.KeepAlive(_stores);   // the finalizer frees the handles read above
    }

    // Handles on the tables: weak, so a dropped one isn't kept. A dead one is removed by the pass that finds it. Apart
    // from the sweeper, because what a finalizable object refers to outlives a collection, and that leads to the engine.
    private sealed class StoreList
    {
        public readonly List<WeakGCHandle<WeakStore>> Handles = [];

        // Stores found dead twice, the last one first. Finalizers push them, and the engine's thread takes them.
        private volatile WeakStore? _released;
        private volatile bool _closed;

        public bool HasReleased => _released is not null;

#pragma warning disable CS0420 // Interlocked is as strong as volatile
        /// <summary>Only .NET's finalizer thread calls it, which also closes the list.</summary>
        public bool TryPush(WeakStore store)
        {
            if (_closed)
            {
                return false;
            }

            WeakStore? last;
            do
            {
                last = _released;
                store.NextReleased = last;
            }
            while (Interlocked.CompareExchange(ref _released, store, last) != last);
            return true;
        }

        public WeakStore? TakeReleased() => _released is null ? null : Interlocked.Exchange(ref _released, null);
#pragma warning restore CS0420

        ~StoreList()
        {
            _closed = true;
            foreach (var store in Handles)
            {
                store.Dispose();
            }

            for (var store = _released; store is not null; store = store.NextReleased)
            {
                store.FreeHandles();
            }
        }
    }
}
