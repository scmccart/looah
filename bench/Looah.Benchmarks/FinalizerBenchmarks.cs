using BenchmarkDotNet.Attributes;

namespace Looah.Benchmarks;

/// <summary>
/// What finalizers cost (D-097): userdata without one, which grew by a field; a proxy with one, which .NET's collector finds
/// and whose handler runs while the script goes on; and weak keys, whose handles and store changed. An op is 1,000 of them.
/// </summary>
[MemoryDiagnoser]
public class FinalizerBenchmarks
{
    private LuaEngine _engine = null!;
    private LuaFunction _plain = null!;
    private LuaFunction _proxies = null!;
    private LuaFunction _handlers = null!;
    private LuaFunction _weakKeys = null!;

    [GlobalSetup]
    public void Setup()
    {
        _engine = new LuaEngine();
        _engine.Open(LuaLibraries.Safe);
        _plain = Compile("return function() for i = 1, 1000 do newproxy() end end");
        _proxies = Compile("local p = newproxy(true) return function() for i = 1, 1000 do newproxy(p) end end");
        _handlers = Compile("""
            local n = 0
            local p = newproxy(true)
            getmetatable(p).__gc = function() n = n + 1 end
            return function() for i = 1, 1000 do newproxy(p) end end
            """);
        _weakKeys = Compile("""
            local cache = setmetatable({}, { __mode = 'k' })
            return function() for i = 1, 1000 do local t = {} cache[t] = i end end
            """);
    }

    [Benchmark]
    public LuaValue WithoutMetatable() => _engine.Call(_plain);

    [Benchmark]
    public LuaValue WithoutHandler() => _engine.Call(_proxies);

    [Benchmark]
    public LuaValue WithHandler() => _engine.Call(_handlers);

    [Benchmark]
    public LuaValue WeakKeys() => _engine.Call(_weakKeys);

    private LuaFunction Compile(string source) =>
        _engine.Call(((LuaLoadResult.Loaded)_engine.Load(source, "=bench")).Function).AsFunction();
}
