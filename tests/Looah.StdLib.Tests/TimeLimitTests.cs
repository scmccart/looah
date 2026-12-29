namespace Looah.StdLib.Tests;

/// <summary>
/// <see cref="LuaEngineOptions.TimeLimit"/> (host-engine-api "Time limit"; D-106). The clock moves a millisecond each time
/// it is looked at, so a limit of n ms is about n thousand instructions.
/// </summary>
public sealed class TimeLimitTests
{
    private const string Endless = "while true do end";
    private const string Stubborn = "while true do pcall(function() while true do end end) end";

    // 30 looks at the clock, so less than a limit of 50 and two of them more.
    private const string Long = "for i = 1, 30000 do end ";

    private static Lua New(LuaEngineOptions? options = null) =>
        new((options ?? new LuaEngineOptions()) with { TimeLimit = TimeSpan.FromMilliseconds(50), Clock = new SteppingClock() });

    [Theory]
    [InlineData(Endless)]
    [InlineData(Stubborn)]
    [InlineData("while true do coroutine.wrap(function() while true do pcall(coroutine.yield) end end)() end")]
    [InlineData("local t = setmetatable({}, { __index = function() while true do end end }) return pcall(function() return t.x end)")]
    [InlineData("string.gsub(('x'):rep(100), 'x', function() while true do end end)")]
    public void A_script_that_runs_too_long_is_stopped(string source)
    {
        var lua = New();
        var function = lua.Compile(source);
        var e = Assert.Throws<LuaTimeLimitException>(() => lua.Engine.Call(function));
        Assert.Equal(TimeSpan.FromMilliseconds(50), e.Limit);
        Assert.Equal("The script ran for longer than its time limit of 50 ms.", e.Message);
        Assert.Throws<LuaTimeLimitException>(() => lua.Engine.TryCall(function, [], []));
        Assert.Throws<LuaTimeLimitException>(() => lua.Engine.Invoke(function));
        Assert.Throws<LuaTimeLimitException>(() => lua.Engine.CreateThread(function).Resume([], []));
        Assert.Equal("1\n", lua.Run("print(1)"));
    }

    [Fact]
    public void Each_call_from_the_host_has_all_of_the_time()
    {
        var lua = New();
        var function = lua.Compile(Long);
        var thread = lua.Engine.CreateThread(lua.Compile($"while true do {Long} coroutine.yield() end"));
        for (var i = 0; i < 10; i++)
        {
            lua.Engine.Call(function);
            thread.Resume([], []);
        }
    }

    // "C stack overflow" fails the innermost tasks and doesn't unwind, so this would go on for 2^200 calls, without an instruction.
    [Fact]
    public void Jobs_that_start_jobs_are_stopped()
    {
        var lua = New();
        var scheduler = new LuaScheduler(lua.Engine);
        var cancel = TestContext.Current.CancellationToken;
        var calls = 0;
        LuaFunction? twice = null;
        twice = lua.Engine.CreateFunction("twice", (ref LuaCallContext c) =>
        {
            calls++;
            _ = scheduler.RunAsync(twice!, cancel: cancel);
            _ = scheduler.RunAsync(twice!, cancel: cancel);
            return 0;
        });
        Assert.Throws<LuaTimeLimitException>(() => lua.Engine.Call(twice));
        Assert.InRange(calls, 22_000, 28_000); // 50 looks at the clock, and half of what is started is refused
        Assert.Equal(0, scheduler.Count);
        scheduler.Tick(1); // not refused: nothing runs any more
    }

    // Each level that catches and throws again takes more of the stack than the call itself did.
    [Fact]
    public void An_exit_passes_nested_jobs_on_a_small_stack()
    {
        Exception? thrown = null;
        var depth = 0.0;
        var left = -1;
        var thread = new Thread(
            () =>
            {
                var lua = new Lua();
                var scheduler = new LuaScheduler(lua.Engine);
                lua.Set("start", lua.Engine.CreateFunction("start", (ref LuaCallContext c) =>
                {
                    _ = scheduler.RunAsync(c.CheckFunction(0));
                    return 0;
                }));
                lua.Set("exit", lua.Engine.CreateFunction("exit", (ref LuaCallContext c) =>
                {
                    depth = c.CheckNumber(0);
                    throw new LuaExitException(1);
                }));
                thrown = Record.Exception(() => lua.Run("local n = 0 local function go() n = n + 1 local mine = n start(go) if n == mine then exit(n) end end go()"));
                left = scheduler.Count;
            },
            maxStackSize: 1 << 20);
        thread.Start();
        thread.Join();
        Assert.IsType<LuaExitException>(thrown);
        Assert.InRange(depth, 60, 200);
        Assert.Equal(0, left);
    }

    [Fact]
    public void A_call_that_a_script_waits_for_is_part_of_its_time()
    {
        var lua = New();
        var inner = lua.Compile(Long);
        lua.Set("nested", lua.Engine.CreateFunction("nested", (ref LuaCallContext c) =>
        {
            c.Engine.Call(inner);
            c.Engine.Load("return 1", "=x");
            c.Engine.SetGlobal("x", 1);
            return 0;
        }));
        Assert.Equal("", lua.Run("nested()"));
        Assert.Throws<LuaTimeLimitException>(() => lua.Run("while true do nested() end"));
    }

    [Fact]
    public void A_coroutine_shares_the_time_of_who_resumes_it()
    {
        var lua = New();
        Assert.Throws<LuaTimeLimitException>(() => lua.Run($"for i = 1, 3 do coroutine.wrap(function() {Long} end)() end"));
    }

    [Fact]
    public void A_tick_is_one_call()
    {
        var lua = New();
        var scheduler = new LuaScheduler(lua.Engine);
        lua.Engine.Open(scheduler);
        var body = lua.Compile($"while true do wait(1) {Long} end");
        scheduler.Start(body);
        for (var i = 0; i < 5; i++)
        {
            scheduler.Tick(1);
        }

        scheduler.Start(body);
        scheduler.Start(body);
        Assert.Throws<LuaTimeLimitException>(() => scheduler.Tick(1));
        scheduler.Tick(0); // the scheduler can go on: the job whose turn hadn't come has all of the time
        Assert.Equal(2, scheduler.Count);
    }

    [Fact]
    public async Task The_task_of_a_job_fails_with_the_exception_that_stopped_it()
    {
        var lua = New();
        var scheduler = new LuaScheduler(lua.Engine);
        lua.Engine.Open(scheduler);
        var stopped = scheduler.RunAsync(lua.Compile("wait(1) " + Endless), cancel: TestContext.Current.CancellationToken);
        lua.Engine.SetGlobal("other", lua.Engine.CreateFunction("other", (ref c) => c.Await(stopped)));
        var awaiting = scheduler.RunAsync(lua.Compile("pcall(other) caught = true"), cancel: TestContext.Current.CancellationToken);
        var thrown = Assert.Throws<LuaTimeLimitException>(() => scheduler.Tick(1));
        Assert.Same(thrown, await Assert.ThrowsAsync<LuaTimeLimitException>(() => stopped));

        // A job that awaits it is stopped too, as if it had called the function: no pcall catches the exception.
        Assert.False(awaiting.IsCompleted);
        Assert.Same(thrown, Assert.Throws<LuaTimeLimitException>(scheduler.RunPending));
        Assert.Same(thrown, await Assert.ThrowsAsync<LuaTimeLimitException>(() => awaiting));
        Assert.True(lua.Engine.GetGlobal<LuaValue>("caught").IsNil);
        Assert.Equal(0, scheduler.Count);
    }

    [Fact]
    public void Finalizers_have_the_time_too()
    {
        // A stale start would stop the first one at its first look at the clock.
        var lua = New();
        var step = lua.Compile(Long);
        lua.Engine.Call(lua.Compile($"n = 0 proxy = newproxy(true) getmetatable(proxy).__gc = function() {Long} n = n + 1 end proxy = nil"));
        for (var i = 0; i < 5; i++)
        {
            lua.Engine.Call(step);
        }

        lua.Engine.Collect();
        Assert.Equal(1, lua.Engine.GetGlobal<int>("n"));
    }

    [Fact]
    public void Nothing_takes_the_hook()
    {
        var lua = New();
        lua.Engine.Open(LuaLibraries.Debug);
        Assert.Throws<InvalidOperationException>(() => lua.Engine.MainThread.SetHook(default, LuaHookMask.None));
        Assert.Equal(
            "false\ttest:1: the host's time limit uses the hook\n",
            lua.Run("print(pcall(function() debug.sethook() end))"));
        Assert.Throws<LuaTimeLimitException>(() => lua.Run("pcall(debug.sethook) coroutine.wrap(function() pcall(debug.sethook) while true do end end)()"));
    }

    [Fact]
    public void Without_a_limit_no_clock_is_read_and_no_hook_is_set()
    {
        var engine = new LuaEngine(new LuaEngineOptions { Clock = new BrokenClock() });
        engine.Run("for i = 1, 5000 do end");
        Assert.Equal(LuaHookMask.None, engine.MainThread.GetHook().Mask);
    }

    private sealed class BrokenClock : TimeProvider
    {
        public override long GetTimestamp() => throw new InvalidOperationException();
    }

    [Fact]
    public void Entering_under_a_limit_allocates_nothing()
    {
        var engine = New().Engine;
        LuaValue function = engine.LoadOrThrow("return 1", "=f");
        for (var i = 0; i < 100; i++)
        {
            engine.Call(function);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            engine.Call(function);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void A_limit_must_be_positive(int milliseconds) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new LuaEngine(new LuaEngineOptions { TimeLimit = TimeSpan.FromMilliseconds(milliseconds) }));

    [Fact]
    public void There_must_be_a_clock() =>
        Assert.Throws<ArgumentNullException>(() => new LuaEngine(new LuaEngineOptions { Clock = null! }));
}
