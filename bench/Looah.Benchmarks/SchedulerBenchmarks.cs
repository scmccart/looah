using BenchmarkDotNet.Attributes;

namespace Looah.Benchmarks;

/// <summary>
/// A scheduler's work per frame (D-096): a tick while 10,000 jobs wait for a time or for tasks and none is due, a resume of one
/// that is due or that yielded, and an await of a task that the host completes.
/// </summary>
[MemoryDiagnoser]
public class SchedulerBenchmarks
{
    private const int Jobs = 10_000;
    private const int Due = Jobs / 4;

    private LuaScheduler _idle = null!;
    private LuaScheduler _loading = null!;
    private LuaScheduler _due = null!;
    private LuaScheduler _yielded = null!;
    private LuaScheduler _awaiting = null!;
    private LuaScheduler _starting = null!;
    private LuaFunction _short = null!;
    private TaskCompletionSource<double> _source = null!;

    [GlobalSetup]
    public void Setup()
    {
        (_idle, var function) = New("wait(1e9)");
        Start(_idle, function);

        // Each waits for a task of its own, which isn't done.
        (_loading, function) = New("never()");
        Start(_loading, function);

        // A quarter is due at each tick of a second.
        (_due, function) = New("wait(...) while true do wait(4) end");
        Start(_due, function);

        (_yielded, function) = New("while true do wait() end");
        Start(_yielded, function);

        (_awaiting, function) = New("while true do fetch() end");
        _source = new();
        _awaiting.Start(function);

        (_starting, _short) = New("return 1");
    }

    [Benchmark]
    public void TickNoneDue() => _idle.Tick(0.016);

    [Benchmark]
    public void TickAllAwaiting() => _loading.Tick(0.016);

    [Benchmark(OperationsPerInvoke = Due)]
    public void ResumeDue() => _due.Tick(1);

    [Benchmark(OperationsPerInvoke = Jobs)]
    public void ResumeYielded() => _yielded.Tick(0.016);

    [Benchmark]
    public void Await()
    {
        var source = _source;
        _source = new();
        source.SetResult(1);
        _awaiting.RunPending();
    }

    [Benchmark]
    public LuaJob StartShort() => _starting.Start(_short);

    private (LuaScheduler Scheduler, LuaFunction Function) New(string source)
    {
        var engine = new LuaEngine();
        var scheduler = new LuaScheduler(engine);
        engine.Open(LuaLibraries.Safe);
        engine.Open(scheduler);
        engine.Globals[engine.CreateString("fetch")] = engine.CreateFunction("fetch", (ref LuaCallContext c) => c.Await(_source.Task));
        engine.Globals[engine.CreateString("never")] = engine.CreateFunction("never", static (ref LuaCallContext c) => c.Await(new TaskCompletionSource().Task));
        return (scheduler, ((LuaLoadResult.Loaded)engine.Load(source, "=bench")).Function);
    }

    private static void Start(LuaScheduler scheduler, LuaFunction function)
    {
        for (var i = 0; i < Jobs; i++)
        {
            scheduler.Start(function, 1 + i % 4);
        }
    }
}
