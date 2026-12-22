namespace Looah.StdLib.Tests;

/// <summary>
/// Warm <c>insert</c> and <c>remove</c> within presized storage, <c>getn</c>, <c>#</c>, <c>maxn</c>, and <c>sort</c>
/// without a comparator over numbers and over strings allocate nothing (add-table-and-math-libraries "Common table
/// calls allocate nothing", D8, engine R5, testing R5). Each chunk returns the loop to measure.
/// </summary>
public sealed class TableAllocationTests
{
    [Theory]
    [InlineData("insert and remove", "local t = {} return function() for i = 1, 10000 do table.insert(t, i) table.remove(t) end end")]
    [InlineData("insert at and remove from the front", "local t = {1, 2, 3, 4, 5, 6, 7, 8} return function() for i = 1, 10000 do table.insert(t, 1, i) table.remove(t, 1) end end")]
    [InlineData("getn and length", "local t = {1, 2, 3, 4, 5} local n = 0 return function() for i = 1, 10000 do n = n + table.getn(t) + #t end end")]
    [InlineData("maxn", "local t = {1, 2, 3, x = 1, [10] = 2} local n = 0 return function() for i = 1, 10000 do n = n + table.maxn(t) end end")]
    [InlineData("sort numbers", "local src, t = {}, {} for i = 1, 200 do src[i] = (i * 7919) % 211 t[i] = 0 end return function() for r = 1, 50 do for i = 1, 200 do t[i] = src[i] end table.sort(t) end end")]
    [InlineData("sort strings", "local src, t = {}, {} for i = 1, 200 do src[i] = 'key' .. ((i * 7919) % 211) t[i] = '' end return function() for r = 1, 50 do for i = 1, 200 do t[i] = src[i] end table.sort(t) end end")]
    [InlineData("sort with a Lua comparator", "local src, t = {}, {} local lt = function(a, b) return a > b end for i = 1, 200 do src[i] = (i * 7919) % 211 t[i] = 0 end return function() for r = 1, 50 do for i = 1, 200 do t[i] = src[i] end table.sort(t, lt) end end")]
    [InlineData("foreachi and foreach", "local t = {1, 2, 3, 4, 5} local n = 0 local f = function(i, v) n = n + v end return function() for r = 1, 1000 do table.foreachi(t, f) table.foreach(t, f) end end")]
    [InlineData("concat of numbers, a short result", "local t = {1.5, 3, 4.5, 6, 7.5} local s return function() for r = 1, 1000 do s = table.concat(t, ',') end end")]
    public void Allocates_nothing_when_warm(string name, string source)
    {
        _ = name;
        var lua = new Lua();
        var loop = lua.Engine.Call(lua.Compile(source));
        lua.Engine.Call(loop);
        lua.Engine.Call(loop);
        var before = GC.GetAllocatedBytesForCurrentThread();
        lua.Engine.Call(loop);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
