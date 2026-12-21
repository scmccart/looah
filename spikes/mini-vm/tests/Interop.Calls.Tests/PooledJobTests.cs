namespace MiniVm.Interop.Tests;

/// <summary>Flyweights spike F4: a finished scheduler job's thread goes back to the pool, carrying nothing over.</summary>
public class PooledJobTests
{
    [Theory]
    [InlineData(PoolKind.ObjectPool)]
    [InlineData(PoolKind.FreeList)]
    public void A_finished_job_s_thread_is_reused_by_the_next_job(PoolKind pool)
    {
        var e = new LuaEngine(Variant.Resumable) { Options = new() { CoroutinePool = pool } };
        var s = new LuaScheduler(e);
        e.Run("""
              Results = {}
              function job(n) local x = n * 2 coroutine.yield() Results[#Results + 1] = x end
              """);
        var job = (LuaFunction)e.Globals["job"].Ref!;
        s.Start(job, [1.0]);
        s.Tick(0);
        Assert.Equal(0, s.Count);
        var reused = e.CoroutinePool!.Rent();
        Assert.NotNull(reused);
        Assert.Null(reused.HostData);
        Assert.Equal(CoStatus.Suspended, reused.Status);
        e.CoroutinePool.Return(reused);

        s.Start(job, [5.0]);
        s.Tick(0);
        var results = (LuaTable)e.Globals["Results"].Ref!;
        Assert.Equal(2.0, results.Get(1).Number);
        Assert.Equal(10.0, results.Get(2).Number);
    }
}
