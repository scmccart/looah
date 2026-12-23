using System.Runtime.CompilerServices;

namespace Looah.Runtime.Tests;

/// <summary>The weak-tables spec (add-tables design D5, D-024).</summary>
public class WeakTableTests
{
    private static LuaTable Weak(string mode) => new() { Metatable = Mode(mode) };

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    [Fact]
    public void A_weakly_held_value_is_collected()
    {
        var t = Weak("v");
        var kept = new LuaTable();
        StoreTemporary(t, S("gone"));
        t[S("kept")] = kept;
        Collect();
        Assert.True(t[S("gone")].IsNil);
        Assert.Same(kept, t[S("kept")].AsTable());
        Assert.Equal(["kept"], t.Select(e => e.Key.ToString()));
    }

    [Fact]
    public void Setting_the_mode_on_a_table_with_entries_makes_them_weak()
    {
        var t = new LuaTable();
        var kept = new LuaTable();
        t[kept] = 1;
        AddTemporaryKey(t);
        t[S("name")] = 2;
        Assert.Equal(3, t.Count());
        t.Metatable = Mode("k");
        Assert.True(t.IsWeak);
        Collect();
        Assert.Equal(2, t.Count());
        Assert.Equal(1, t[kept].AsNumber());
        Assert.Equal(2, t[S("name")].AsNumber());
    }

    [Fact]
    public void Strings_numbers_and_booleans_are_never_collected()
    {
        var t = Weak("kv");
        t[S("only here")] = S("value");
        t[1] = 2.5;
        t[true] = false;
        Collect();
        Assert.Equal("value", t[S("only here")].ToString());
        Assert.Equal(2.5, t[1].AsNumber());
        Assert.False(t[true].AsBoolean());
    }

    [Fact]
    public void A_value_referring_to_its_weak_key_keeps_the_entry_as_in_5_1()
    {
        var t = Weak("k");
        var weak = MapKeyToValueThatRefersToIt(t);
        Collect();
        Assert.True(weak.IsAlive);
        DropOnlyValue(t);
        Collect();
        Assert.False(weak.IsAlive);
        Assert.Empty(t);
    }

    [Fact]
    public void A_value_reaching_its_weak_key_through_a_dotnet_object_keeps_the_entry()
    {
        var t = Weak("k");
        var weak = MapKeyThroughDotnet(t);
        Collect();
        Assert.True(weak.IsAlive);
        DropOnlyValue(t);
        Collect();
        Assert.False(weak.IsAlive);
    }

    [Fact]
    public void Dropping_the_table_frees_entries_that_keep_themselves_alive()
    {
        var weak = InTableOfItsOwn();
        Collect();
        Assert.False(weak.IsAlive);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference InTableOfItsOwn() => MapKeyToValueThatRefersToIt(Weak("k"));
    }

    [Fact]
    public void A_traversal_continues_across_a_collection()
    {
        var t = Weak("v");
        var kept = Enumerable.Range(0, 50).Select(_ => new LuaTable()).ToArray();
        for (var i = 0; i < 50; i++)
        {
            t[S("kept" + i)] = kept[i];
        }

        AddTemporaries(t, 50);
        var seen = new HashSet<LuaValue>();
        var key = LuaValue.Nil;
        var steps = 0;
        while (t.Next(ref key, out _))
        {
            Assert.True(seen.Add(key));
            if (++steps == 10)
            {
                Collect();
            }
        }

        foreach (var i in Enumerable.Range(0, 50))
        {
            Assert.Contains(S("kept" + i), seen);
        }

        GC.KeepAlive(kept);
    }

    [Fact]
    public void Writes_and_removals_work_on_a_weak_table()
    {
        var t = Weak("k");
        var a = new LuaTable();
        t[a] = 1;
        t[a] = 2;
        Assert.Equal(2, t[a].AsNumber());
        t[a] = LuaValue.Nil;
        Assert.True(t[a].IsNil);
        Assert.Equal("table index is nil", Assert.Throws<LuaException>(() => t[LuaValue.Nil] = 1).Message);
        for (var i = 1; i <= 100; i++)
        {
            t[i] = i;
        }

        Assert.Equal(100, t.Length);
        GC.KeepAlive(a);
    }

    [Fact]
    public void Removing_the_metatable_makes_the_table_strong_again()
    {
        var t = Weak("v");
        t[1] = 10;
        StoreThenMakeStrong(t, S("held"));
        Assert.False(t.IsWeak);
        Collect();
        Assert.True(t[S("held")].TryGetTable(out _));
        Assert.Equal(10, t[1].AsNumber());
    }

    [Fact]
    public void A_metatable_with_another_mode_changes_what_is_weak()
    {
        var t = Weak("k");
        StoreTemporary(t, S("value"));
        t.Metatable = Mode("v");
        Collect();
        Assert.True(t[S("value")].IsNil);
        AddTemporaryKey(t);
        Collect();
        Assert.Single(t);   // the temporary key is held strongly now
        t.Metatable = new LuaTable();
        Assert.False(t.IsWeak);
    }

    [Fact]
    public void Next_from_a_key_never_in_a_weak_table_raises()
    {
        var t = Weak("k");
        t[S("a")] = 1;
        var key = S("missing");
        Assert.Equal("invalid key to 'next'", Assert.Throws<LuaException>(() => t.Next(ref key, out _)).Message);
    }

    [Fact]
    public void A_finished_enumeration_stays_finished()
    {
        var t = Weak("k");
        t[S("a")] = 1;
        using var e = t.GetEnumerator();
        Assert.True(e.MoveNext());
        Assert.False(e.MoveNext());
        Assert.False(e.MoveNext());
    }

#if DEBUG
    // Debug builds count handles (add-tables task 4.2). Run: dotnet test --project tests/Looah.Runtime.Tests -c Debug
    [Fact]
    public void Handles_are_freed_after_sweeping_and_after_dropping_weak_tables()
    {
        Collect();
        var start = WeakStore.LiveHandles;
        var t = Weak("k");
        for (var i = 0; i < 1000; i++)
        {
            AddTemporaryKey(t);
        }

        Collect();
        for (var i = 0; i < 1000; i++)
        {
            t[i + 1] = i;   // growth rehashes and sweeps the dead entries
        }

        Assert.True(WeakStore.LiveHandles - start < 100);
        GC.KeepAlive(t);

        DropWeakTables(100_000);
        Collect();
        Assert.True(WeakStore.LiveHandles - start < 100, $"{WeakStore.LiveHandles - start} handles left");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void DropWeakTables(int count)
    {
        for (var i = 0; i < count; i++)
        {
            var t = Weak("kv");
            t[new LuaTable()] = new LuaTable();
        }
    }
#endif

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void StoreTemporary(LuaTable t, LuaValue key) => t[key] = new LuaTable();

    // Overwrites the value of the table's one entry with a number. Apart, so the caller's frame never holds the entry.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void DropOnlyValue(LuaTable t)
    {
        Assert.Single(t);
        var key = LuaValue.Nil;
        Assert.True(t.Next(ref key, out _));
        t[key] = 1;
    }

    // Keeps the value alive until the table no longer holds it weakly.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void StoreThenMakeStrong(LuaTable t, LuaValue key)
    {
        var value = new LuaTable();
        t[key] = value;
        t.Metatable = null;
        GC.KeepAlive(value);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AddTemporaryKey(LuaTable t) => t[new LuaTable()] = 1;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AddTemporaries(LuaTable t, int count)
    {
        for (var i = 0; i < count; i++)
        {
            t[S("temp" + i)] = new LuaTable();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference MapKeyToValueThatRefersToIt(LuaTable t)
    {
        var key = new LuaTable();
        var value = new LuaTable();
        value[S("owner")] = key;
        t[key] = value;
        return new WeakReference(key);
    }

    private sealed class Holder(LuaTable target)
    {
        public LuaTable Target { get; } = target;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference MapKeyThroughDotnet(LuaTable t)
    {
        var key = new LuaTable();
        var value = new LuaTable();
        value[S("host")] = new LuaUserdata(new Holder(key));
        t[key] = value;
        return new WeakReference(key);
    }
}
