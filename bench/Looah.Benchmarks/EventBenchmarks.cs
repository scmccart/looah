using BenchmarkDotNet.Attributes;

namespace Looah.Benchmarks;

/// <summary>A class with events, and a method that takes a delegate.</summary>
[LuaObject]
public sealed partial class BenchEmitter
{
    [LuaMember]
    public event Action<int>? Hit;

    [LuaMember]
    public event Func<double, double>? Scaled;

    [LuaMember]
    public event EventHandler? Closed;

    [LuaMember]
    public double Apply(Func<double, double> f) => f(1);

    public void RaiseHit(int amount) => Hit?.Invoke(amount);

    public double RaiseScaled(double value) => Scaled?.Invoke(value) ?? 0;

    public void RaiseClosed() => Closed?.Invoke(this, EventArgs.Empty);
}

/// <summary>.NET raising events into Lua functions (D-093). An op is one raise, so one call of each handler.</summary>
[MemoryDiagnoser]
public class EventRaiseBenchmarks
{
    private const int Raises = 1000;

    private LuaEngine _engine = null!;
    private BenchEmitter _emitter = null!;
    private LuaFunction _direct = null!;

    [Params(1, 8)]
    public int Handlers { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _engine = new LuaEngine();
        _emitter = new BenchEmitter();
        var chunk = (LuaLoadResult.Loaded)_engine.Load(
            """
            local e, n = ...
            for i = 1, n do
              e:add_hit(function(amount) end)
              e:add_scaled(function(x) return x end)
              e:add_closed(function(sender) end)
            end
            return function(amount) end
            """,
            "=bench");
        var result = _engine.Call(chunk.Function, _engine.Binding<BenchEmitter.LuaBinding>().ToLua(_emitter), Handlers);
        _direct = result.TryGetFunction(out var f) ? f : throw new InvalidOperationException();
    }

    /// <summary>What it is compared with: the host calling as many functions itself.</summary>
    [Benchmark(Baseline = true, OperationsPerInvoke = Raises)]
    public void Invoke()
    {
        for (var i = 0; i < Raises; i++)
        {
            for (var h = 0; h < Handlers; h++)
            {
                _engine.Invoke(_direct, i);
            }
        }
    }

    [Benchmark(OperationsPerInvoke = Raises)]
    public void Action()
    {
        for (var i = 0; i < Raises; i++)
        {
            _emitter.RaiseHit(i);
        }
    }

    [Benchmark(OperationsPerInvoke = Raises)]
    public double Func()
    {
        var sum = 0.0;
        for (var i = 0; i < Raises; i++)
        {
            sum += _emitter.RaiseScaled(i);
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = Raises)]
    public void Sender()
    {
        for (var i = 0; i < Raises; i++)
        {
            _emitter.RaiseClosed();
        }
    }
}

/// <summary>What scripts do with events and callbacks (D-093). An op is one of 1,000 uses.</summary>
[MemoryDiagnoser]
public class EventUseBenchmarks
{
    private const int Uses = 1000;

    private LuaEngine _engine = null!;
    private LuaFunction _function = null!;
    private LuaValue _emitter;

    [Params("e:add_hit(f) e:remove_hit(f)", "e:apply(f)", "e:apply(function(x) return x end)")]
    public string Use { get; set; } = "";

    [GlobalSetup]
    public void Setup()
    {
        _engine = new LuaEngine();
        var chunk = (LuaLoadResult.Loaded)_engine.Load(
            $"return function(e) local function f(x) return x end for i = 1, {Uses} do {Use} end end", "=bench");
        _function = _engine.Call(chunk.Function).TryGetFunction(out var f) ? f : throw new InvalidOperationException();
        _emitter = _engine.Binding<BenchEmitter.LuaBinding>().ToLua(new BenchEmitter());
        Run();
    }

    [Benchmark(OperationsPerInvoke = Uses)]
    public void Run() => _engine.Call(_function, _emitter);
}
