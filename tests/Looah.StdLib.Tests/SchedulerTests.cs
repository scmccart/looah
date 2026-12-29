namespace Looah.StdLib.Tests;

/// <summary>Short forms for tests that work with the engine itself.</summary>
file static class Short
{
    public static void Define(this LuaEngine engine, string name, LuaHostFunction body) =>
        engine.Globals[engine.CreateString(name)] = engine.CreateFunction(name, body);

    public static LuaFunction Compile(this LuaEngine engine, string source) => ((LuaLoadResult.Loaded)engine.Load(source, "=test")).Function;

    public static string Eval(this LuaEngine engine, string source) => Show(engine.Call(engine.Compile(source)));

    public static string Show(LuaValue value) => value.ToString() ?? "";
}

/// <summary>Jobs that wait for time and for .NET tasks (scheduler; D-096). The tests complete the tasks themselves.</summary>
public sealed class SchedulerTests
{
    private readonly LuaEngine _engine;
    private readonly LuaScheduler _scheduler;
    private readonly List<LuaException> _errors = [];
    private readonly List<string> _log = [];
    private TaskCompletionSource<double> _load = new();

    public SchedulerTests() => (_engine, _scheduler) = New(new LuaEngineOptions { HandlerError = _errors.Add });

    private (LuaEngine Engine, LuaScheduler Scheduler) New(LuaEngineOptions options)
    {
        var engine = new Lua(options).Engine;
        var scheduler = new LuaScheduler(engine);
        engine.Open(scheduler);
        engine.Define("log", (ref c) =>
        {
            _log.Add(Short.Show(c[0]));
            return 0;
        });
        engine.Define("load", (ref c) => c.Await(_load.Task));
        engine.Define("save", (ref c) => c.Await((Task)_load.Task));
        engine.Define("ready", (ref c) => c.Await(new ValueTask<double>(c.CheckNumber(0) * 2)));
        return (engine, scheduler);
    }

    private LuaFunction Function(string code) => _engine.Compile(code);

    private Task<T> RunAsync<T>(string code) => _scheduler.RunAsync<T>(Function(code), cancel: TestContext.Current.CancellationToken);

    private Task RunAsync(string code) => _scheduler.RunAsync(Function(code), cancel: TestContext.Current.CancellationToken);

    private string Logged()
    {
        var text = string.Join(" ", _log);
        _log.Clear();
        return text;
    }

    [Fact]
    public void Jobs_wait_for_the_time_the_host_gives()
    {
        _scheduler.Start(Function("for i = 1, 3 do log('a' .. i) wait(1) end"));
        _scheduler.Start(Function("for i = 1, 2 do log('b' .. i) wait(1.5) end"));
        Assert.Equal("a1 b1", Logged());
        Assert.Equal(2, _scheduler.Count);
        string[] expected = ["", "a2", "b2", "a3", "", "", ""];
        foreach (var tick in expected)
        {
            _scheduler.Tick(0.5);
            Assert.Equal(tick, Logged());
        }

        Assert.Equal((0, 3.5), (_scheduler.Count, _scheduler.Time));
    }

    [Theory]
    [InlineData("coroutine.yield()")]
    [InlineData("coroutine.yield(1, 2)")]
    [InlineData("wait(0)")]
    [InlineData("wait()")]
    [InlineData("wait(-1)")]
    [InlineData("wait(0/0)")]
    [InlineData("wait(1e-300)")]
    public void Other_waits_are_for_the_next_tick(string wait)
    {
        _scheduler.Tick(1);
        _scheduler.Start(Function($"for i = 1, 3 do log(i) {wait} end"));
        Assert.Equal("1", Logged());
        _scheduler.RunPending();
        Assert.Equal("", Logged());
        _scheduler.Tick(0);
        Assert.Equal("2", Logged());
        _scheduler.Tick(1);
        Assert.Equal("3", Logged());
    }

    [Fact]
    public void Jobs_due_together_run_in_the_order_they_began_to_wait()
    {
        for (var i = 0; i < 20; i++)
        {
            _scheduler.Start(Function("local i = ... wait(1) log(i)"), i);
        }

        _scheduler.Tick(1);
        Assert.Equal(string.Join(" ", Enumerable.Range(0, 20)), Logged());
    }

    [Fact]
    public async Task A_job_sleeps_until_its_task_is_done()
    {
        var result = RunAsync<double>("return load() + ready(21)");
        _scheduler.Tick(1);
        Assert.False(result.IsCompleted);
        _load.SetResult(3);
        Assert.False(result.IsCompleted);
        _scheduler.RunPending();
        Assert.Equal(45, await result);
        Assert.Equal(0, _scheduler.Count);
    }

    [Fact]
    public void A_task_done_before_a_tick_is_seen_by_it()
    {
        // Its callbacks would go to the thread pool. RunAsync's own task is such a one.
        _load = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _engine.Define("run", (ref c) => c.Await(_scheduler.RunAsync<double>(c.CheckFunction(0), cancel: TestContext.Current.CancellationToken)));
        for (var i = 0; i < 100; i++)
        {
            _load = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _scheduler.Start(Function("log(load())"));
            _scheduler.Start(Function("log(run(function() wait(1) return 5 end))"));
            _load.SetResult(3);
            _scheduler.Tick(1);
            Assert.Equal("3", Logged());
            _scheduler.RunPending();
            Assert.Equal("5", Logged());
        }
    }

    [Fact]
    public void Jobs_whose_tasks_are_done_run_in_the_order_they_began_to_wait_and_before_the_others()
    {
        var tasks = Enumerable.Range(0, 3).Select(_ => new TaskCompletionSource<double>()).ToArray();
        _engine.Define("task", (ref c) => c.Await(tasks[(int)c.CheckNumber(0)].Task));
        _scheduler.Start(Function("coroutine.yield() log('yield')"));
        _scheduler.Start(Function("wait(1) log('timer')"));
        for (var i = 0; i < 3; i++)
        {
            _scheduler.Start(Function("log(task(...))"), i);
        }

        tasks[2].SetResult(2);
        tasks[0].SetResult(0);
        _scheduler.Tick(1);
        Assert.Equal("0 2 timer yield", Logged());
        tasks[1].SetResult(1);
        _scheduler.RunPending();
        Assert.Equal("1", Logged());
    }

    [Fact]
    public void A_wait_that_its_function_failed_to_make_leaves_nothing()
    {
        var never = new TaskCompletionSource<double>();
        _engine.Define("bad", (ref c) =>
        {
            c.Await(never.Task);
            return c.Await(never.Task); // throws, as the first is pending
        });
        _scheduler.Start(Function("log(pcall(bad)) coroutine.yield() log('next tick')"));
        _scheduler.Start(Function("log(pcall(bad)) wait(2) log('timer')"));
        _scheduler.Start(Function("log(pcall(bad)) log(load())"));
        Assert.Equal("false false false", Logged());
        _scheduler.Tick(1);
        Assert.Equal("next tick", Logged());
        never.SetResult(1);
        _scheduler.RunPending();
        Assert.Equal("", Logged());
        _load.SetResult(3);
        _scheduler.Tick(1);
        Assert.Equal("3 timer", Logged());
    }

    [Theory]
    [InlineData("load()")]
    [InlineData("coroutine.yield()")]
    [InlineData("wait(1000)")]
    public void Stopped_jobs_are_forgotten(string wait)
    {
        // Though their task isn't done, the host doesn't tick, and their time hasn't come.
        var jobs = StartAndStop(Function(wait));
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.InRange(jobs.Count(j => j.TryGetTarget(out _)), 0, 65); // timers are cleared for many at once
        GC.KeepAlive(_scheduler);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        List<WeakReference<LuaJob>> StartAndStop(LuaFunction function)
        {
            var started = new List<WeakReference<LuaJob>>();
            for (var i = 0; i < 1000; i++)
            {
                var job = _scheduler.Start(function);
                job.Stop();
                started.Add(new(job));
            }

            return started;
        }
    }

    [Fact]
    public void Stopping_some_sleepers_leaves_the_others_their_times()
    {
        var jobs = Enumerable.Range(0, 500).Select(i => _scheduler.Start(Function("local i = ... wait(1 + i % 5) log(i)"), i)).ToList();
        foreach (var job in jobs.Where((_, i) => i % 50 != 7))
        {
            job.Stop();
        }

        Assert.Equal(10, _scheduler.Count);
        _scheduler.Tick(2);
        Assert.Equal("", Logged());
        _scheduler.Tick(1);
        Assert.Equal(string.Join(" ", Enumerable.Range(0, 10).Select(i => i * 50 + 7)), Logged());
    }

    [Fact]
    public async Task A_job_there_is_no_memory_for_fails_as_any_other()
    {
        var (engine, scheduler) = New(new LuaEngineOptions { MaxMemory = 4 << 20, HandlerError = _errors.Add });
        var many = new LuaValue[230];
        Task? task = null;
        engine.Define("start", (ref c) =>
        {
            scheduler.Start(c.CheckFunction(0), many);
            task = scheduler.RunAsync(c.CheckFunction(0), many, TestContext.Current.CancellationToken);
            return 0;
        });
        engine.Run("""
            local keep, size = {}, 16
            local function f() end
            local function fill() keep[#keep + 1] = ('x'):rep(2 ^ size) .. #keep end
            while size >= 0 do
              if not pcall(fill) then size = size - 1 end
            end
            start(f)
            """);
        Assert.Contains("not enough memory", Assert.Single(_errors).Message, StringComparison.Ordinal);
        Assert.Contains("not enough memory", (await Assert.ThrowsAsync<LuaException>(() => task!)).Message, StringComparison.Ordinal);
        Assert.Equal(0, scheduler.Count);
    }

    [Fact]
    public void Lua_runs_only_on_the_hosts_thread()
    {
        var threads = new HashSet<int>();
        _engine.Define("record", (ref _) =>
        {
            threads.Add(Environment.CurrentManagedThreadId);
            return 0;
        });
        for (var i = 0; i < 4; i++)
        {
            _scheduler.Start(Function("for i = 1, 5 do record() load() record() end"));
        }

        while (_scheduler.Count > 0)
        {
            // Before the jobs wait again, as they call 'load' in the pump.
            (var load, _load) = (_load, new TaskCompletionSource<double>());
            var other = new Thread(() => load.SetResult(1));
            other.Start();
            other.Join();
            _scheduler.RunPending();
        }

        Assert.Equal([Environment.CurrentManagedThreadId], threads);
        Assert.Empty(_errors);
    }

    [Fact]
    public async Task A_failed_task_is_an_error_that_pcall_catches()
    {
        var guarded = RunAsync<string>("local ok, e = pcall(load) return tostring(ok) .. tostring(e)");
        var bare = RunAsync("save()");
        _load.SetException(new InvalidOperationException("no such level"));
        _scheduler.RunPending();
        Assert.StartsWith("false", await guarded, StringComparison.Ordinal);
        Assert.IsType<InvalidOperationException>((await Assert.ThrowsAsync<LuaException>(() => bare)).InnerException);

        // And one that has failed already, which needs no job.
        Assert.Equal("false", _engine.Eval("return (pcall(load))"));
        Assert.Empty(_errors);
    }

    [Fact]
    public async Task A_cancelled_task_is_an_error()
    {
        var job = RunAsync("load()");
        _load.SetCanceled(TestContext.Current.CancellationToken);
        _scheduler.RunPending();
        Assert.IsAssignableFrom<OperationCanceledException>((await Assert.ThrowsAsync<LuaException>(() => job)).InnerException);
    }

    [Theory]
    [InlineData("wait(1)")]
    [InlineData("load()")]
    [InlineData("save()")]
    public void Only_a_job_can_wait(string wait)
    {
        Assert.Contains("can only wait in a scheduled coroutine", Assert.Throws<LuaException>(() => _engine.Run(wait)).Message, StringComparison.Ordinal);
        _scheduler.Start(Function($"local ok, e = coroutine.resume(coroutine.create(function() {wait} end)) log(e) log(ok)"));
        Assert.Contains("can only wait in a scheduled coroutine false", Logged(), StringComparison.Ordinal);
        Assert.Equal("4", _engine.Eval("return ready(2)"));

        // Nor one in a call from .NET, which leaves nothing asleep.
        _engine.Define("call", (ref c) =>
        {
            c.Engine.Call(c[0]);
            return 0;
        });
        _scheduler.Start(Function($"local ok, e = pcall(call, function() {wait} end) log(e) coroutine.yield() log('on')"));
        Assert.Contains("across a .NET call boundary", Logged(), StringComparison.Ordinal);
        _scheduler.Tick(0);
        Assert.Equal("on", Logged());
        Assert.Equal(0, _scheduler.Count);
    }

    [Fact]
    public void A_script_cant_resume_a_job()
    {
        _scheduler.Start(Function("job = coroutine.running() wait(1) log('woke')"));
        Assert.Equal("false cannot resume scheduled coroutine suspended", _engine.Eval("local ok, e = coroutine.resume(job) return tostring(ok) .. ' ' .. e .. ' ' .. coroutine.status(job)"));
        _scheduler.Tick(1);
        Assert.Equal("woke", Logged());
        Assert.Equal("dead", _engine.Eval("return coroutine.status(job)"));
    }

    [Fact]
    public void An_error_goes_to_the_host_and_the_others_run()
    {
        _scheduler.Start(Function("wait(1) error('oops', 0)"));
        _scheduler.Start(Function("wait(1) log('on')"));
        _scheduler.Tick(1);
        Assert.Equal("on", Logged());
        var error = Assert.Single(_errors);
        Assert.Equal("oops", error.Message);
        Assert.Contains("stack traceback", error.LuaTraceback, StringComparison.Ordinal);
    }

    [Fact]
    public void With_no_handler_the_error_is_the_callers()
    {
        var (engine, scheduler) = New(new LuaEngineOptions());
        Assert.Throws<LuaException>(() => scheduler.Start(engine.Compile("error('now')")));
        foreach (var code in new[] { "wait(1) error('oops', 0)", "wait(1) log('timer')", "coroutine.yield() log('yield')" })
        {
            scheduler.Start(engine.Compile(code));
        }

        Assert.Equal("oops", Assert.Throws<LuaException>(() => scheduler.Tick(1)).Message);
        Assert.Equal((2, ""), (scheduler.Count, Logged()));
        scheduler.Tick(0);
        Assert.Equal((0, "timer yield"), (scheduler.Count, Logged()));
    }

    [Fact]
    public async Task A_result_that_doesnt_convert_fails_the_task()
    {
        var error = await Assert.ThrowsAsync<LuaException>(() => RunAsync<double>("return 'x'"));
        Assert.Contains("number was expected", error.Message, StringComparison.Ordinal);
        Assert.Empty(_errors);
    }

    [Theory]
    [InlineData("wait(1)")]
    [InlineData("load()")]
    [InlineData("coroutine.yield()")]
    public void A_stopped_job_never_runs_again(string wait)
    {
        var job = _scheduler.Start(Function($"{wait} log('no')"));
        Assert.False(job.IsDone);
        job.Stop();
        job.Stop();
        Assert.True(job.IsDone);
        Assert.Equal(0, _scheduler.Count);

        // Has the stopped one's coroutine, and waits for something else.
        _scheduler.Start(Function("wait(5) log('yes')"));
        _load.SetResult(1);
        _scheduler.Tick(1);
        _scheduler.Tick(1);
        Assert.Equal("", Logged());
        _scheduler.Tick(3);
        Assert.Equal("yes", Logged());
    }

    [Fact]
    public void A_job_can_have_itself_stopped()
    {
        LuaJob? job = null;
        _engine.Define("despawn", (ref _) =>
        {
            job!.Stop();
            return 0;
        });
        job = _scheduler.Start(Function("wait(1) despawn() log('still here') wait(1) log('no')"));
        _scheduler.Tick(1);
        Assert.Equal("still here", Logged());
        Assert.True(job.IsDone);
        _scheduler.Tick(1);
        Assert.Equal("", Logged());
    }

    [Fact]
    public async Task A_token_stops_a_job_at_the_next_pump()
    {
        using var source = new CancellationTokenSource();
        var job = _scheduler.RunAsync(Function("wait(100) log('no')"), cancel: source.Token);
        await source.CancelAsync();
        Assert.False(job.IsCompleted);
        _scheduler.RunPending();
        Assert.Equal(source.Token, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => job)).CancellationToken);
        Assert.Equal(0, _scheduler.Count);
        Assert.True(_scheduler.RunAsync(Function("log('no')"), cancel: source.Token).IsCanceled);
        Assert.Equal("", Logged());
    }

    [Fact]
    public void Disposing_the_engine_stops_all_jobs()
    {
        var waiting = RunAsync("load() log('no')");
        var job = _scheduler.Start(Function("wait(1) log('no')"));
        _engine.Dispose();
        _load.SetResult(1);
        Assert.True(waiting.IsCanceled);
        Assert.True(job.IsDone);
        Assert.Throws<ObjectDisposedException>(() => _scheduler.Tick(1));
        Assert.Throws<ObjectDisposedException>(() => _scheduler.Start(Function("return")));
        Assert.Equal("", Logged());
    }

    [Fact]
    public void A_task_that_never_ends_doesnt_keep_a_disposed_engine()
    {
        var never = new TaskCompletionSource<double>();
        var (engine, job) = StopWaiting(never.Task);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(engine.TryGetTarget(out _));
        Assert.True(job.IsCanceled);
        GC.KeepAlive(never);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static (WeakReference<LuaEngine> Engine, Task Job) StopWaiting(Task<double> never)
        {
            var engine = new Lua().Engine;
            var scheduler = new LuaScheduler(engine);
            engine.Define("load", (ref c) => c.Await(never));
            var job = scheduler.RunAsync(engine.Compile("load()"), cancel: TestContext.Current.CancellationToken);
            scheduler.RunPending();
            engine.Dispose();
            return (new(engine), job);
        }
    }

    [Fact]
    public void A_job_can_dispose_its_engine()
    {
        _engine.Define("quit", (ref c) =>
        {
            c.Engine.Dispose();
            return 0;
        });
        var job = _scheduler.Start(Function("quit() log('last') wait(1) log('no')"));
        Assert.True(job.IsDone);
        Assert.Equal("last", Logged());
    }

    [Fact]
    public void Pumping_inside_a_script_is_refused()
    {
        _engine.Define("tick", (ref _) =>
        {
            _scheduler.Tick(1);
            return 0;
        });
        _scheduler.Start(Function("tick()"));
        Assert.IsType<InvalidOperationException>(Assert.Single(_errors).InnerException);
        Assert.Equal("false", _engine.Eval("return (pcall(tick))"));
        _scheduler.Tick(1);
        Assert.Throws<ArgumentOutOfRangeException>(() => _scheduler.Tick(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _scheduler.Tick(double.NaN));
    }

    [Fact]
    public void A_job_can_start_another()
    {
        _engine.Define("start", (ref c) =>
        {
            _scheduler.Start(c.CheckFunction(0), 7);
            return 0;
        });
        _scheduler.Start(Function("start(function(n) log(n) wait(1) log('inner') end) log('outer') wait(2) log('end')"));
        Assert.Equal("7 outer", Logged());
        _scheduler.Tick(1);
        _scheduler.Tick(1);
        Assert.Equal("inner end", Logged());
    }

    [Fact]
    public void Scripts_have_no_wait_unless_the_host_opens_it()
    {
        var engine = new Lua().Engine;
        var scheduler = new LuaScheduler(engine);
        Assert.Equal("nil", engine.Eval("return wait"));
        Assert.Throws<ArgumentException>(() => _engine.Open(scheduler));
    }

    [Fact]
    public void Jobs_share_the_hosts_instruction_budget()
    {
        var hooks = 0;
        _engine.MainThread.SetHook(_engine.CreateFunction("hook", (ref _) => ++hooks * 0), LuaHookMask.Count, 1000);
        for (var i = 0; i < 10; i++)
        {
            _scheduler.Start(Function("while true do for i = 1, 100 do end coroutine.yield() end"));
        }

        for (var i = 0; i < 9; i++)
        {
            _scheduler.Tick(0);
        }

        Assert.InRange(hooks, 10, 12); // 100 runs of a little over 100 instructions
    }

    [Fact]
    public void What_a_job_holds_counts()
    {
        var (engine, scheduler) = New(new LuaEngineOptions { MaxMemory = 4 << 20, HandlerError = _errors.Add });
        var job = scheduler.Start(engine.Compile("local all = {} while true do for i = 1, 1000 do all[#all + 1] = {} end coroutine.yield() end"));
        for (var i = 0; i < 1000 && !job.IsDone; i++)
        {
            scheduler.Tick(0);
        }

        Assert.Contains("not enough memory", Assert.Single(_errors).Message, StringComparison.Ordinal);
        Assert.InRange(engine.MeasureMemory(), 0, 1 << 20); // the job is gone, and what it held
    }

    [Fact]
    public void A_count_hook_can_refuse_to_start_a_job()
    {
        _engine.MainThread.SetHook(_engine.CreateFunction("hook", (ref _) => throw new LuaException("budget")), LuaHookMask.Count, 1);
        var refused = RunAsync("log('ran')");
        _engine.MainThread.SetHook(default, LuaHookMask.None);
        Assert.Equal("budget", Assert.IsType<LuaException>(refused.Exception!.InnerException).Message);
        _scheduler.Tick(1); // not refused: nothing runs any more
        Assert.Equal("", Logged());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_function_goes_on_after_the_count_hook_refused_its_job(bool waits)
    {
        var hooks = 0;
        var refused = 0;
        var nothing = Function("");
        _engine.Define("start", (ref c) =>
        {
            for (var i = 0; i < 60; i++)
            {
                refused += _scheduler.RunAsync(nothing, cancel: TestContext.Current.CancellationToken).IsFaulted ? 1 : 0;
            }

            return waits
                ? c.Await(_load.Task)
                : c.CallThen(c[0], [], static (ref c, _, _) => c.Return(42));
        });
        _engine.MainThread.SetHook(
            _engine.CreateFunction("hook", (ref _) => ++hooks == 1 ? throw new LuaException("budget") : 0), LuaHookMask.Count, 50);
        var job = RunAsync<double>("local a, b = 'a', 'b' local r = start(function() end) log(r) log(a .. b) return r");
        _load.SetResult(42);
        _scheduler.Tick(1);
        Assert.Equal(1, refused);
        Assert.True(job.IsCompletedSuccessfully);
        Assert.Equal("42 ab", Logged());
    }

    [Fact]
    public void A_count_hook_can_dispose_the_scheduler()
    {
        _engine.MainThread.SetHook(
            _engine.CreateFunction("hook", (ref _) =>
            {
                _scheduler.Dispose();
                return 0;
            }),
            LuaHookMask.Count,
            1);
        Assert.Throws<ObjectDisposedException>(() => { _ = RunAsync("coroutine.yield()"); });
        Assert.Equal(0, _scheduler.Count);
    }

    [Fact]
    public void Warm_ticks_allocate_nothing()
    {
        for (var i = 0; i < 1000; i++)
        {
            _scheduler.Start(Function(i % 2 == 0 ? "while true do wait(1) end" : "while true do coroutine.yield() ready(1) end"));
        }

        Ticks();
        var before = GC.GetAllocatedBytesForCurrentThread();
        Ticks();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Empty(_errors);

        void Ticks()
        {
            for (var i = 0; i < 100; i++)
            {
                _scheduler.Tick(0.25);
            }
        }
    }
}
