using System.Runtime.CompilerServices;

namespace Looah.Runtime.Tests;

/// <summary>Shared record layouts and their limits (add-tables design D2, D-038).</summary>
[Collection(nameof(ProcessMemory))]
public class ShapeTests
{
    [Fact]
    public void Tables_adding_the_same_keys_share_a_shape()
    {
        var tree = new ShapeTree();
        var a = new LuaTable(tree);
        var b = new LuaTable(tree);
        foreach (var t in new[] { a, b })
        {
            t[S("x")] = 1;
            t[S("y")] = 2;
        }

        Assert.True(a.IsShaped);
        Assert.Same(a.Shape, b.Shape);
        Assert.Equal(["x", "y"], a.Shape!.Keys.Select(k => k.ToString()));
        Assert.Same(tree.Root, a.Shape.Parent!.Parent);
    }

    // Compiled code compares numbers where it once saw a shape, which can be gone since.
    [Fact]
    public void No_two_shapes_of_a_tree_have_the_same_id()
    {
        var tree = new ShapeTree(maxShapes: 8);
        var ids = new HashSet<int> { 0, tree.Root.Id };
        for (var round = 0; round < 3; round++)
        {
            for (var i = 0; i < 7; i++)
            {
                Assert.True(ids.Add(IdWith($"r{round}k{i}")));
            }

            GC.Collect();   // frees the shapes, so that the next round has room
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        int IdWith(string key)
        {
            var t = new LuaTable(tree);
            t[S(key)] = 1;
            return t.Shape!.Id;
        }
    }

    [Fact]
    public void A_different_order_is_a_different_shape()
    {
        var tree = new ShapeTree();
        var a = new LuaTable(tree);
        var b = new LuaTable(tree);
        a[S("x")] = 1;
        a[S("y")] = 2;
        b[S("y")] = 1;
        b[S("x")] = 2;
        Assert.NotSame(a.Shape, b.Shape);
    }

    [Fact]
    public void Assigning_nil_keeps_the_shape_and_hides_the_key()
    {
        var t = new LuaTable(new ShapeTree());
        t[S("x")] = 1;
        t[S("y")] = 2;
        var shape = t.Shape;
        t[S("x")] = LuaValue.Nil;
        Assert.Same(shape, t.Shape);
        Assert.True(t[S("x")].IsNil);
        Assert.Equal(["y"], t.Select(e => e.Key.ToString()));
        t[S("x")] = 3;
        Assert.Same(shape, t.Shape);
        Assert.Equal(3, t[S("x")].AsNumber());
    }

    [Fact]
    public void A_seventeenth_key_moves_the_table_to_nodes()
    {
        var t = new LuaTable(new ShapeTree());
        for (var i = 0; i < ShapeTree.MaxKeys; i++)
        {
            t[S("k" + i)] = i;
        }

        Assert.True(t.IsShaped);
        t[S("k16")] = 16;
        Assert.False(t.IsShaped);
        for (var i = 0; i <= 16; i++)
        {
            Assert.Equal(i, t[S("k" + i)].AsNumber());
        }
    }

    [Fact]
    public void Past_the_transition_limit_a_table_uses_nodes()
    {
        var tree = new ShapeTree();
        var keep = new List<LuaTable>();
        for (var i = 0; i < ShapeTree.MaxTransitions; i++)
        {
            var t = new LuaTable(tree);
            t[S("base")] = 0;
            t[S("k" + i)] = i;
            Assert.True(t.IsShaped);
            keep.Add(t);
        }

        var last = new LuaTable(tree);
        last[S("base")] = 0;
        last[S("other")] = 1;
        Assert.False(last.IsShaped);
        Assert.Equal(1, last[S("other")].AsNumber());
        GC.KeepAlive(keep);
    }

    [Fact]
    public void The_root_takes_any_number_of_first_keys_up_to_the_shape_limit()
    {
        var tree = new ShapeTree();
        var keep = new List<LuaTable>();
        for (var i = 0; i < ShapeTree.MaxTransitions * 4; i++)
        {
            var t = new LuaTable(tree);
            t[S("first" + i)] = i;
            Assert.True(t.IsShaped);
            keep.Add(t);
        }

        GC.KeepAlive(keep);
    }

    [Fact]
    public void At_the_shape_limit_with_every_shape_in_use_tables_use_nodes()
    {
        var tree = new ShapeTree(maxShapes: 8);
        var keep = new List<LuaTable>();
        for (var i = 0; i < 20; i++)
        {
            var t = new LuaTable(tree);
            t[S("f" + i)] = i;
            keep.Add(t);
            Assert.Equal(i < 7, t.IsShaped);
            Assert.Equal(i, t[S("f" + i)].AsNumber());
        }

        Assert.Equal(8, tree.Count);
        GC.KeepAlive(keep);
    }

    [Fact]
    public void Past_the_shape_limit_a_table_uses_nodes()
    {
        var tree = new ShapeTree(maxShapes: 4);
        var a = new LuaTable(tree);
        a[S("a")] = 1;
        a[S("b")] = 2;
        a[S("c")] = 3;
        Assert.True(a.IsShaped);
        Assert.Equal(4, tree.Count);
        a[S("d")] = 4;
        Assert.False(a.IsShaped);
        Assert.Equal(["a", "b", "c", "d"], a.Select(e => e.Key.ToString()).Order());
    }

    [Fact]
    public void Non_string_keys_move_the_table_to_nodes()
    {
        var t = new LuaTable(new ShapeTree());
        t[S("x")] = 1;
        t[true] = 2;
        Assert.False(t.IsShaped);
        Assert.Equal(1, t[S("x")].AsNumber());
        Assert.Equal(2, t[true].AsNumber());
    }

    [Fact]
    public void Array_items_and_a_shape_live_together()
    {
        // { n = 3, 1, 2, 3 }
        var t = new LuaTable(new ShapeTree(), 3, 1);
        t[S("n")] = 3;
        t[1] = 1;
        t[2] = 2;
        t[3] = 3;
        Assert.True(t.IsShaped);
        Assert.Equal(3, t.Length);
        t[4] = 4;   // an append grows the array part, as Lua's rule would
        Assert.True(t.IsShaped);
        Assert.Equal(4, t.Length);
        t[100] = 100;   // a sparse key doesn't
        Assert.False(t.IsShaped);
        Assert.Equal(100, t[100].AsNumber());
        Assert.Equal(3, t[S("n")].AsNumber());
    }

    [Fact]
    public void Dropped_layouts_are_collected()
    {
        var tree = new ShapeTree();
        var before = Collect();
        for (var i = 0; i < 1_000_000; i++)
        {
            var t = new LuaTable(tree);
            var a = LuaString.FromString("a" + i);
            var b = LuaString.FromString("b" + i);
            t[a] = i;
            t[b] = -i;
            if (t[a].AsNumber() != i || t[b].AsNumber() != -i || t.Count() != 2)
            {
                Assert.Fail($"record {i} misbehaved");
            }
        }

        var after = Collect();
        Assert.True(tree.Count <= tree.MaxShapes);
        Assert.True(after - before < 4_000_000, $"memory grew by {after - before:N0} bytes");

        // The budget isn't used up for good: a new layout still gets a shape.
        var fresh = new LuaTable(tree);
        fresh[S("fresh")] = 1;
        Assert.True(fresh.IsShaped);
    }

    private static long Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        return GC.GetTotalMemory(forceFullCollection: true);
    }

    [Fact]
    public void A_dropped_layout_is_rebuilt_when_needed_again()
    {
        var tree = new ShapeTree();
        var weak = BuildAndDrop(tree);
        Collect();
        Assert.False(weak.IsAlive);
        var t = new LuaTable(tree);
        t[S("gone")] = 1;
        Assert.True(t.IsShaped);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference BuildAndDrop(ShapeTree tree)
    {
        var t = new LuaTable(tree);
        t[S("gone")] = 1;
        return new WeakReference(t.Shape);
    }
}
