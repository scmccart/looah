using System.Runtime.CompilerServices;

namespace Looah.Runtime.Tests;

/// <summary>The map from .NET objects to their userdata (D-085).</summary>
[Collection(nameof(ProcessMemory))]
public sealed class IdentityMapTests
{
    private readonly MemoryBudget _budget = new LuaEngine().Memory;

    [Fact]
    public void Finds_each_object_by_reference()
    {
        var map = new IdentityMap();
        var held = new List<LuaUserdata>();
        for (var i = 0; i < 1000; i++)
        {
            // Equal strings, so only a comparison by reference tells them apart.
            var userdata = new LuaUserdata(new string('x', 3));
            Assert.Null(map.Find(userdata.Value));
            Add(map, userdata);
            held.Add(userdata);
        }

        Assert.All(held, userdata => Assert.Same(userdata, map.Find(userdata.Value)));
        Assert.Null(map.Find(new object()));
    }

    [Fact]
    public void Dead_entries_make_room()
    {
        var map = new IdentityMap();
        var held = new LuaUserdata(new object());
        Add(map, held);
        for (var round = 0; round < 20; round++)
        {
            Fill(map, 100);
            GC.Collect();
        }

        Assert.InRange(map.Capacity, 1, 512);
        Assert.Same(held, map.Find(held.Value));
    }

    private void Add(IdentityMap map, LuaUserdata userdata)
    {
        map.Reserve(_budget);
        map.Add(userdata);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Fill(IdentityMap map, int count)
    {
        for (var i = 0; i < count; i++)
        {
            Add(map, new LuaUserdata(new object()));
        }
    }
}
