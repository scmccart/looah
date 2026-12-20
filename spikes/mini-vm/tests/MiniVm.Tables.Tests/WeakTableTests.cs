using System.Runtime.CompilerServices;

namespace MiniVm.Tables.Tests;

/// <summary>Design D4: weak tables on <see cref="System.Runtime.DependentHandle"/>, and cycles through .NET objects.</summary>
public class WeakTableTests
{
    private sealed class HostObject
    {
        public LuaTable? Back;
    }

    private static LuaTable Weak(TableLayout layout, string mode)
    {
        var t = LuaTable.Create(layout);
        var mt = LuaTable.Create(layout);
        mt["__mode"] = mode;
        t.Metatable = mt;
        return t;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference AddCollectableKey(LuaTable t, TableLayout layout, Value value)
    {
        var key = LuaTable.Create(layout);
        Ops.RawSet(t, key, value);
        Assert.Equal(value, Ops.RawGet(t, key));
        return new WeakReference(key);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference AddCollectableValue(LuaTable t, TableLayout layout, Value key)
    {
        var value = LuaTable.Create(layout);
        Ops.RawSet(t, key, value);
        return new WeakReference(value);
    }

    [Theory]
    [MemberData(nameof(Support.AllLayouts), MemberType = typeof(Support))]
    public void Weak_keys_are_cleared_once_unreachable(TableLayout layout)
    {
        var t = Weak(layout, "k");
        var alive = LuaTable.Create(layout);
        Ops.RawSet(t, alive, 1);
        Ops.RawSet(t, "str", 2);
        var dead = AddCollectableKey(t, layout, 3);
        Assert.Equal(3, t.Weak!.Count);
        Support.FullCollect();
        Assert.False(dead.IsAlive);
        Assert.Equal(2, t.Weak.Count);
        Assert.Equal(1.0, Ops.RawGet(t, alive).Number);
        Assert.Equal(2.0, Ops.RawGet(t, "str").Number);
        GC.KeepAlive(alive);
    }

    [Theory]
    [MemberData(nameof(Support.AllLayouts), MemberType = typeof(Support))]
    public void Weak_values_are_cleared_once_unreachable(TableLayout layout)
    {
        var t = Weak(layout, "v");
        var dead = AddCollectableValue(t, layout, "gone");
        Ops.RawSet(t, "num", 5);
        Ops.RawSet(t, "s", "strings are values");
        Support.FullCollect();
        Assert.False(dead.IsAlive);
        Assert.True(Ops.RawGet(t, "gone").IsNil);
        Assert.Equal(2, t.Weak!.Count);
    }

    [Theory]
    [MemberData(nameof(Support.AllLayouts), MemberType = typeof(Support))]
    public void Weak_key_and_value_entries_die_with_either(TableLayout layout)
    {
        var t = Weak(layout, "kv");
        var keyAlive = LuaTable.Create(layout);
        var deadValue = AddCollectableValue(t, layout, keyAlive);
        var deadKey = AddCollectableKey(t, layout, "v");
        Support.FullCollect();
        Assert.False(deadValue.IsAlive);
        Assert.False(deadKey.IsAlive);
        Assert.Equal(0, t.Weak!.Count);
        GC.KeepAlive(keyAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference AddEphemeron(LuaTable t, TableLayout layout)
    {
        var key = LuaTable.Create(layout);
        var value = LuaTable.Create(layout);
        value["owner"] = key; // the value refers back to its key
        Ops.RawSet(t, key, value);
        return new WeakReference(key);
    }

    [Theory]
    [MemberData(nameof(Support.AllLayouts), MemberType = typeof(Support))]
    public void A_value_referring_to_its_weak_key_does_not_keep_it_alive(TableLayout layout)
    {
        var t = Weak(layout, "k");
        var key = AddEphemeron(t, layout);
        Support.FullCollect();
        Assert.False(key.IsAlive);
        Assert.Equal(0, t.Weak!.Count);
    }

    [Theory]
    [MemberData(nameof(Support.AllLayouts), MemberType = typeof(Support))]
    public void Weak_table_works_from_Lua(TableLayout layout)
    {
        // Finding (RESULTS-tables.md): the interpreter leaves stale values in thread-stack slots above the live
        // frames, and the .NET GC sees the whole array, so without ClearStaleStack the {} key survives (306, not 204).
        var e = new LuaEngine(Variant.SwitchPacked, layout: layout);
        e.Run("""
            cache = setmetatable({}, {__mode = "k"})
            keep = {}
            function fill()
              cache[keep] = 1
              cache[{}] = 2
              cache.name = 3
            end
            function count()
              local n, sum = 0, 0
              for k, v in pairs(cache) do n = n + 1 sum = sum + v end
              return n * 100 + sum
            end
            """);
        e.Call((LuaFunction)e.Globals["fill"].Ref!);
        ClearStaleStack(e);
        Support.FullCollect();
        Assert.Equal(204.0, e.Call((LuaFunction)e.Globals["count"].Ref!).Number);
    }

    /// <summary>Clears thread stack slots above the live frames, as Lua's collector does (the interpreter leaves stale values there).</summary>
    private static void ClearStaleStack(LuaEngine e) => Array.Clear(e.Thread.Stack);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Table, WeakReference Host) MakeCycle(TableLayout layout)
    {
        var table = LuaTable.Create(layout);
        var host = new HostObject { Back = table };
        table.Set(1, Value.FromObject(host));
        table.Set("self", table);
        return (new WeakReference(table), new WeakReference(host));
    }

    [Theory]
    [MemberData(nameof(Support.AllLayouts), MemberType = typeof(Support))]
    public void A_cycle_between_a_Lua_table_and_a_dotnet_object_is_collected(TableLayout layout)
    {
        var (table, host) = MakeCycle(layout);
        Support.FullCollect();
        Assert.False(table.IsAlive);
        Assert.False(host.IsAlive);
    }

    [Fact]
    public void Removing_during_traversal_of_a_weak_table_continues()
    {
        var t = Weak(TableLayout.Node, "k");
        for (var i = 0; i < 20; i++) Ops.RawSet(t, "k" + i, i);
        var seen = 0;
        Value k = default;
        while (Ops.RawNext(t, ref k, out _))
        {
            seen++;
            Ops.RawSet(t, k, Value.Nil);
        }

        Assert.Equal(20, seen);
        Assert.Equal(0, t.Weak!.Count);
    }
}
