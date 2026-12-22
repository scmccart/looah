using BenchmarkDotNet.Attributes;

namespace Looah.Benchmarks;

/// <summary>
/// The string library's workloads (add-string-library 5.3): <c>gsub</c> over 64 KB, a <c>gmatch</c> tokenizer,
/// <c>format</c> of numbers, and method calls against calls through the string table. looah is the baseline, against
/// MoonSharp, NLua and Lua-CSharp; the spike has no string library. An op is one call of the script's <c>bench()</c>.
/// </summary>
/// <remarks>
/// Open question 1 of the design: patterns are compiled only if the pattern workloads are more than 1.5 times slower
/// than NLua.
/// </remarks>
[MemoryDiagnoser]
public class StringBenchmarks
{
    public static string[] Names { get; } = ["str_gsub", "str_gmatch", "str_format", "str_method"];

    private LuaEngine _looah = null!;
    private LuaValue _looahBench;
    private global::MoonSharp.Interpreter.Script _moon = null!;
    private global::MoonSharp.Interpreter.DynValue _moonBench = null!;
    private global::NLua.Lua _nlua = null!;
    private global::NLua.LuaFunction _nluaBench = null!;
    private Lua.LuaState _luaCs = null!;
    private Lua.LuaValue _luaCsBench;

    [ParamsSource(nameof(Names))]
    public string Script { get; set; } = "";

    [GlobalSetup]
    public void Setup()
    {
        var source = ScriptBenchmarks.Read(Script);
        (_looah, _looahBench) = ScriptBenchmarks.LoadLooah(source);

        _moon = new global::MoonSharp.Interpreter.Script(global::MoonSharp.Interpreter.CoreModules.Preset_SoftSandbox);
        _moon.DoString(source);
        _moonBench = _moon.Globals.Get("bench");

        _nlua = new global::NLua.Lua();
        _nlua.DoString(source);
        _nluaBench = _nlua.GetFunction("bench");

        _luaCs = Lua.LuaState.Create();
        Lua.Standard.OpenLibsExtensions.OpenStandardLibraries(_luaCs);
        Lua.LuaStateExtensions.DoStringAsync(_luaCs, source, "bench", default).AsTask().GetAwaiter().GetResult();
        _luaCsBench = _luaCs.Environment["bench"];
    }

    [GlobalCleanup]
    public void Cleanup() => _nlua.Dispose();

    [Benchmark(Baseline = true)]
    public double Looah() => _looah.Call(_looahBench).AsNumber();

    [Benchmark]
    public double MoonSharp() => _moon.Call(_moonBench).Number;

    [Benchmark]
    public double NLua() => Convert.ToDouble(_nluaBench.Call()[0], System.Globalization.CultureInfo.InvariantCulture);

    [Benchmark]
    public double LuaCSharp() =>
        Lua.LuaStateExtensions.CallAsync(_luaCs, _luaCsBench, [], default).AsTask().GetAwaiter().GetResult()[0].Read<double>();

    /// <summary>Prints every engine's result for every script, which must agree.</summary>
    public static void Check()
    {
        foreach (var name in Names)
        {
            var b = new StringBenchmarks { Script = name };
            b.Setup();
            Console.WriteLine($"{name,-10} looah={b.Looah():R} moon={b.MoonSharp():R} nlua={b.NLua():R} luacs={b.LuaCSharp():R}");
            b.Cleanup();
        }
    }
}
