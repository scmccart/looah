using BenchmarkDotNet.Attributes;

namespace Looah.Benchmarks;

/// <summary>Static members and constructors that do next to nothing, and generic methods.</summary>
[LuaObject]
public sealed partial class BenchClass
{
    [LuaMember]
    public BenchClass()
    {
    }

    [LuaMember]
    public BenchClass(double value) => Value = value;

    [LuaMember]
    public double Value { get; }

    [LuaMember]
    public static double Limit => 5;

    [LuaMember]
    public static double One(double value) => value;

    [LuaMember]
    public double Own(double value) => value;

    [LuaMember]
    [LuaGeneric(typeof(BenchClass))]
    [LuaGeneric(typeof(double))]
    [LuaGeneric(typeof(string))]
    public double Pick<T>(double value) => value;

    [LuaMember]
    [LuaGeneric(typeof(BenchClass))]
    public double Only<T>(double value) => value;
}

/// <summary>
/// What a script does with a class object, and calls of generic methods (D-092). An op is one of 1,000 uses. "math" and "own"
/// are what they are compared with: a library's function in a table, and an object's method.
/// </summary>
[MemoryDiagnoser]
public class ClassObjectBenchmarks
{
    private const int Uses = 1000;

    private LuaEngine _engine = null!;
    private LuaFunction _function = null!;
    private LuaValue _object;
    private LuaValue _class;

    [Params("C.one(i)", "T.one(i)", "o:own(i)", "C.limit", "o.value", "C.new()", "C.new(i)", "o:only(C, i)", "o:pick(C, i)", "o:pick('string', i)")]
    public string Use { get; set; } = "";

    [GlobalSetup]
    public void Setup()
    {
        _engine = new LuaEngine();
        var chunk = (LuaLoadResult.Loaded)_engine.Load(
            $"return function(C, o) local T = {{ one = C.one }} for i = 1, {Uses} do local x = {Use} end end", "=bench");
        _function = _engine.Call(chunk.Function).TryGetFunction(out var f) ? f : throw new InvalidOperationException();
        var binding = _engine.Binding<BenchClass.LuaBinding>();
        _class = binding.ClassObject;
        _object = binding.ToLua(new BenchClass());
        Run();
    }

    [Benchmark(OperationsPerInvoke = Uses)]
    public void Run() => _engine.Call(_function, _class, _object);
}
