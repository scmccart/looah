using System.Runtime.CompilerServices;

namespace Looah.StdLib.Tests;

/// <summary>
/// An engine a host drops goes in one collection. .NET keeps what a finalizable object refers to until its finalizer has
/// run, and frees it at the next collection of its generation, so none may lead to an engine without weak tables,
/// or userdata with a <c>__gc</c>.
/// </summary>
[Collection(nameof(ProcessCollections))]
public sealed class DroppedEngineTests
{
    [Theory]
    [InlineData("return 1")]
    [InlineData("local t = {} for i = 1, 100 do t[i] = tostring({}) end return newproxy()")]
    [InlineData("local co = coroutine.wrap(function(a) coroutine.yield(a) end) co(1) return ('x'):rep(100):gsub('x', 'y')")]
    public void A_dropped_engine_goes_in_one_collection(string source)
    {
        var engine = RunAndDrop(source);
        GC.Collect();
        Assert.False(engine.IsAlive);
    }

    [Theory]
    [InlineData("local p = newproxy(true) getmetatable(p).__gc = function() hold = p end return p")]
    [InlineData("for i = 1, 100 do local p = newproxy(true) getmetatable(p).__gc = print getmetatable(p).w = setmetatable({ p }, { __mode = 'k' }) end")]
    public void A_dropped_engine_with_finalizers_goes_too(string source)
    {
        var engine = RunAndDrop(source);
        for (var i = 0; i < 4; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(engine.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RunAndDrop(string source)
    {
        var engine = new LuaEngine();
        engine.Open(LuaLibraries.Safe);
        engine.Open(LuaLibraries.Debug);
        var chunk = Assert.IsType<LuaLoadResult.Loaded>(engine.Load(source, "=drop"));
        engine.Call(chunk.Function);
        engine.MeasureMemory();
        return new WeakReference(engine, trackResurrection: true);   // a short one is cleared even if a finalizer keeps the engine
    }
}
