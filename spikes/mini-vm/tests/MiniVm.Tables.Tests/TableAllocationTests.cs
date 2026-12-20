namespace MiniVm.Tables.Tests;

/// <summary>Design D5: get/set on existing keys must not allocate (growth may, amortised).</summary>
public class TableAllocationTests
{
    [Theory]
    [MemberData(nameof(Support.AllLayouts), MemberType = typeof(Support))]
    public void Get_and_set_on_existing_keys_do_not_allocate(TableLayout layout)
    {
        var t = LuaTable.Create(layout);
        Value[] keys = [1, 2, 3, "x", "y", "vx", 10.5, true];
        foreach (var k in keys) t.Set(k, 0);
        var sum = 0.0;
        for (var warm = 0; warm < 2; warm++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 10_000; i++)
            {
                foreach (var k in keys)
                {
                    t.Set(k, i);
                    sum += t.Get(k).Number;
                }
            }

            if (warm == 1) Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        Assert.True(sum > 0);
    }

    [Theory]
    [MemberData(nameof(Support.AllLayouts), MemberType = typeof(Support))]
    public void Field_updates_and_method_calls_from_Lua_do_not_allocate(TableLayout layout)
    {
        var e = new LuaEngine(Variant.SwitchPacked, layout: layout);
        e.Run("""
            local P = {}
            P.__index = P
            function P:move(d) self.x = self.x + d self.y = self.y - d end
            local p = setmetatable({x = 0, y = 0}, P)
            local arr = {1, 2, 3, 4}
            function work()
              for i = 1, 1000 do
                p:move(1)
                arr[(i % 4) + 1] = i
                G = i
              end
              return p.x + arr[1] + G
            end
            """);
        var work = (LuaFunction)e.Globals["work"].Ref!;
        e.Call(work);
        e.Call(work);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 20; i++) e.Call(work);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
