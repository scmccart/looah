using BenchmarkDotNet.Attributes;

namespace Looah.Benchmarks;

/// <summary>
/// The standard library's workloads, for the same engines and tiers as <see cref="ScriptBenchmarks"/>. An op is one call of
/// the script's <c>bench()</c>.
/// <list type="bullet">
/// <item><c>str_*</c> (add-string-library 5.3): <c>gsub</c> over 64 KB, a <c>gmatch</c> tokenizer, <c>format</c> of
/// numbers, and method calls against calls through the string table.</item>
/// <item><c>tbl_*</c> (add-table-and-math-libraries 4.2): <c>sort</c> of numbers, strings and records with a Lua
/// comparator; <c>insert</c>, <c>remove</c> and <c>concat</c>.</item>
/// <item><c>lib_*</c> (add-official-test-suite 5.2): the common <c>math</c> functions, and <c>require</c> of loaded
/// modules.</item>
/// </list>
/// </summary>
[MemoryDiagnoser]
public class LibraryBenchmarks
{
    public static string[] Names { get; } =
        ["str_gsub", "str_gmatch", "str_format", "str_method", "tbl_sort", "tbl_build", "lib_math", "lib_require"];

    private LuaEngine _looah = null!;
    private LuaValue _looahBench;
    private LuaEngine _compiled = null!;
    private LuaValue _compiledBench;
    private LuaEngine _buildTime = null!;
    private LuaValue _buildTimeBench;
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
        // lib_require needs package and require, which neither safe set has.
        static LuaLibrary Package() => LuaLibraries.Package(LuaModuleSources.FromFileSystem(new LuaMemoryFileSystem()));
        (_looah, _looahBench) = ScriptBenchmarks.LoadLooah(source, Package());
        (_compiled, _compiledBench) = ScriptBenchmarks.LoadCompiled(source, Package());
        (_buildTime, _buildTimeBench) = ScriptBenchmarks.LoadBuildTime(Script, Package());

        _moon = new global::MoonSharp.Interpreter.Script(
            global::MoonSharp.Interpreter.CoreModules.Preset_SoftSandbox | global::MoonSharp.Interpreter.CoreModules.LoadMethods);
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
    public double LooahCompiled() => _compiled.Call(_compiledBench).AsNumber();

    [Benchmark]
    public double LooahBuildTime() => _buildTime.Call(_buildTimeBench).AsNumber();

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
            var b = new LibraryBenchmarks { Script = name };
            b.Setup();
            Console.WriteLine($"{name,-10} looah={b.Looah():R} compiled={b.LooahCompiled():R} buildtime={b.LooahBuildTime():R} moon={b.MoonSharp():R} nlua={b.NLua():R} luacs={b.LuaCSharp():R}");
            b.Cleanup();
        }
    }
}
