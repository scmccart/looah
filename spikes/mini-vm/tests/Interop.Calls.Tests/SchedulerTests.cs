namespace MiniVm.Interop.Tests;

/// <summary>Tasks 3.3 and 4.1: the generated async continuation and the scheduler (design D4).</summary>
[Collection("GameApi")] // GameApi keeps static counters
public class SchedulerTests
{
    private static (LuaEngine, LuaScheduler) New(StringWriter? output = null)
    {
        var e = Lua.New(output);
        var s = new LuaScheduler(e);
        GameApi.RegisterLua(e.Globals);
        return (e, s);
    }

    private static void PumpUntil(LuaScheduler s, Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!done())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("scheduler did not finish");
            s.RunPending();
            Thread.Sleep(1);
        }
    }

    [Fact]
    public async Task A_coroutine_calling_an_async_method_suspends_until_the_task_completes()
    {
        var (e, s) = New();
        e.Run("""
            function job()
              local a = LoadAsync("abc")
              local b = Ready(21)
              return a + b
            end
            """);
        var result = s.RunAsync(e.Fn("job"));
        Assert.False(result.IsCompleted); // parked on Task.Delay
        Assert.Equal(1, s.Count);
        PumpUntil(s, () => result.IsCompleted);
        Assert.Equal(72.0, (await result)[0].Number);
        Assert.Equal(0, s.Count);
    }

    [Fact]
    public void Lua_resumes_only_on_the_host_thread()
    {
        var (e, s) = New();
        GameApi.HostThread = Environment.CurrentManagedThreadId;
        GameApi.HostThreadCalls = GameApi.OtherThreadCalls = 0;
        e.Run("""
            function job()
              for i = 1, 5 do
                record_thread()
                LoadAsync("x")
                record_thread()
              end
            end
            """);
        for (var i = 0; i < 4; i++) s.Start(e.Fn("job"));
        PumpUntil(s, () => s.Count == 0);
        Assert.Equal(40, GameApi.HostThreadCalls);
        Assert.Equal(0, GameApi.OtherThreadCalls);
    }

    [Fact]
    public async Task A_faulted_task_raises_a_Lua_error_that_pcall_catches()
    {
        var (e, s) = New();
        e.Run("""
            function guarded() local ok, err = pcall(FailAsync) return ok, tostring(err) end
            function unguarded() FailAsync() end
            """);
        var guarded = s.RunAsync(e.Fn("guarded"));
        var unguarded = s.RunAsync(e.Fn("unguarded"));
        PumpUntil(s, () => guarded.IsCompleted && unguarded.IsCompleted);
        var r = await guarded;
        Assert.False(r[0].IsTruthy);
        Assert.Equal("load failed", r[1].Ref);
        var ex = await Assert.ThrowsAsync<LuaException>(() => unguarded);
        Assert.IsType<InvalidOperationException>(ex.InnerException);
    }

    [Fact]
    public void Async_functions_need_a_scheduler_coroutine()
    {
        var (e, _) = New();
        Assert.Contains("scheduler coroutine", Assert.Throws<LuaException>(() => e.Run("LoadAsync('x')")).Message);
        // A completed task returns immediately, without yielding, so it works anywhere.
        Assert.Equal(4.0, e.Run("return Ready(2)").Number);
    }

    [Fact]
    public void Wait_parks_on_the_scheduler_clock()
    {
        var sw = new StringWriter();
        var (e, s) = New(sw);
        e.Run("""
            function a() for i = 1, 3 do print("a", i) wait(1) end end
            function b() for i = 1, 2 do print("b", i) wait(1.5) end end
            function c() print("c") coroutine.yield() print("c next tick") end
            """);
        s.Start(e.Fn("a"));
        s.Start(e.Fn("b"));
        s.Start(e.Fn("c"));
        for (var t = 0; t < 8; t++)
        {
            sw.Write($"tick {t}\n");
            s.Tick(0.5);
        }

        // a wakes at t=1, 2; b at t=1.5, 3; both finish at t=3. c yields once and runs again on the next tick.
        Assert.Equal("""
            a	1
            b	1
            c
            tick 0
            c next tick
            tick 1
            a	2
            tick 2
            b	2
            tick 3
            a	3
            tick 4
            tick 5
            tick 6
            tick 7

            """, sw.ToString().ReplaceLineEndings("\n"));
        Assert.Equal(0, s.Count);
    }

    [Fact]
    public void Tick_resumes_parked_coroutines_without_allocating()
    {
        var (e, s) = New();
        e.Run("function worker() while true do wait(1) end end");
        for (var i = 0; i < 1000; i++) s.Start(e.Fn("worker"));
        for (var i = 0; i < 10; i++) s.Tick(0.25);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++) s.Tick(0.25);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(1000, s.Count);
    }
}
