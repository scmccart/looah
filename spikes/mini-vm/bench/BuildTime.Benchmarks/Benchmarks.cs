extern alias gen;

using System.Diagnostics;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Running;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using MiniVm;
using MiniVm.IlTier;
using Generator = gen::MiniVm.BuildTime.LuaChunkGenerator;

if (args is ["gencost"])
{
    GeneratorCost.Run();
    return;
}

BenchmarkSwitcher.FromAssembly(typeof(Tiers).Assembly).Run(args, DefaultConfig.Instance.WithOptions(ConfigOptions.DisableOptimizationsValidator));

internal static class Scripts
{
    public static readonly string[] Names = ["fib", "loops", "closures", "strings", "nbody", "spectral"];

    public static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "corpus", "bench", name + ".lua"));
}

/// <summary>Task 4.2 (JIT): the resumable interpreter, the IL tier compiling everything, and build-time C#.</summary>
[ShortRunJob]
[MemoryDiagnoser]
public class Tiers
{
    private LuaEngine _interp = null!, _il = null!, _built = null!;
    private LuaFunction _fInterp = null!, _fIl = null!, _fBuilt = null!;

    [Params("fib", "loops", "closures", "strings", "nbody", "spectral")]
    public string Script { get; set; } = "";

    [GlobalSetup]
    public void Setup()
    {
        (_interp, _fInterp) = Make(compiled: false, il: false);
        (_il, _fIl) = Make(compiled: false, il: true);
        (_built, _fBuilt) = Make(compiled: true, il: false);
    }

    private (LuaEngine, LuaFunction) Make(bool compiled, bool il)
    {
        var e = new LuaEngine(Variant.Resumable)
        {
            UseCompiledModules = compiled,
            ModuleLoader = n => Scripts.Read(n["bench/".Length..]),
        };
        if (il) IlCompiler.Install(e, new TierOptions { CallThreshold = 1 });
        e.Call(e.LoadModule("bench/" + Script, out var origin));
        if (origin != (compiled ? ModuleOrigin.Compiled : ModuleOrigin.Interpreted)) throw new InvalidOperationException(origin.ToString());
        return (e, (LuaFunction)e.Globals["bench"].Ref!);
    }

    [Benchmark(Baseline = true)]
    public double Interpreter() => _interp.Call(_fInterp).Number;

    [Benchmark]
    public double IlTier() => _il.Call(_fIl).Number;

    [Benchmark]
    public double BuildTime() => _built.Call(_fBuilt).Number;
}

/// <summary>Task 4.3: front-end parse and compile speed, as built for net10.0 and as compiled into the netstandard2.0 generator.</summary>
[ShortRunJob]
[MemoryDiagnoser]
public class FrontEnd
{
    private string _source = "";

    /// <summary>The bench scripts, and "all" (the six concatenated four times, about 20 KB) for a script of realistic size.</summary>
    [Params("fib", "nbody", "strings", "all")]
    public string Script { get; set; } = "";

    [GlobalSetup]
    public void Setup()
    {
        Console.WriteLine($"// lexer: net10.0 {MiniVm.Frontend.Lexer.Kind}, netstandard2.0 {(gen::MiniVm.Frontend.Lexer.Kind)}");
        _source = Script == "all"
            ? string.Concat(Enumerable.Repeat(string.Join("\n", Scripts.Names.Select(Scripts.Read)), 4))
            : Scripts.Read(Script);
    }

    [Benchmark(Baseline = true)]
    public object Net10() => MiniVm.Frontend.Compiler.Compile(_source);

    [Benchmark]
    public object NetStandard20() => gen::MiniVm.Frontend.Compiler.Compile(_source);

    [Benchmark]
    public object LowerToCSharp() => Generator.Lower("x.lua", "x", null, _source);
}

/// <summary>Design D5: generator cost through the driver for 50 realistic files: clean run, one file edited, an unrelated C# edit.</summary>
internal static class GeneratorCost
{
    private sealed class Text(string path, string text) : AdditionalText
    {
        public override string Path => path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    public static void Run()
    {
        // 50 files: the six bench scripts in rotation, each padded with extra functions to a realistic 3-6 KB.
        var texts = new List<AdditionalText>();
        long bytes = 0;
        for (var i = 0; i < 50; i++)
        {
            var src = Scripts.Read(Scripts.Names[i % 6]) + Padding(i);
            bytes += src.Length;
            texts.Add(new Text($"scripts/m{i}.lua", src));
        }

        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => !p.EndsWith("BuildTime.Generator.dll", StringComparison.OrdinalIgnoreCase))
            .Select(p => MetadataReference.CreateFromFile(p)).ToArray();
        CSharpCompilation Comp(string cs) => CSharpCompilation.Create("Host", [CSharpSyntaxTree.ParseText(cs)], refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        Console.WriteLine($"50 files, {bytes / 1024.0:F0} KB of Lua; generator lexer: {(gen::MiniVm.Frontend.Lexer.Kind)}");
        Console.WriteLine("| Run | ms (median of 7) |");
        Console.WriteLine("| --- | ---: |");
        Report("clean (first run, includes generator JIT)", 1, () => Driver(texts).RunGenerators(Comp("class A {}")));
        Report("clean (warm)", 7, () => Driver(texts).RunGenerators(Comp("class A {}")));
        var warm = Driver(texts).RunGenerators(Comp("class A {}"));
        Report("unrelated C# edit", 7, () => warm.RunGenerators(Comp("class A { int X; }")));
        var n = 0;
        Report("one .lua file edited", 7, () => warm.ReplaceAdditionalText(texts[7], new Text("scripts/m7.lua", texts[7].GetText()!.ToString() + $"\nx{n++} = 1\n")).RunGenerators(Comp("class A {}")));

        var full = Driver(texts).RunGeneratorsAndUpdateCompilation(Comp("class A {}"), out var output, out _);
        var errors = output.GetDiagnostics().Count(d => d.Severity == DiagnosticSeverity.Error);
        var generated = full.GetRunResult().GeneratedTrees.Sum(t => t.Length);
        Console.WriteLine();
        Console.WriteLine($"Generated: {generated / 1024.0:F0} KB of C# ({errors} compile errors, against MiniVm.Runtime: {errors == 0})");
        var sw = Stopwatch.StartNew();
        _ = output.Emit(Stream.Null);
        Console.WriteLine($"Roslyn compiling the generated C# to IL: {sw.Elapsed.TotalMilliseconds:F0} ms");
    }

    private static GeneratorDriver Driver(IEnumerable<AdditionalText> texts) =>
        CSharpGeneratorDriver.Create([new Generator().AsSourceGenerator()], texts);

    private static string Padding(int i)
    {
        var sb = new System.Text.StringBuilder();
        for (var f = 0; f < 12; f++)
            sb.Append($"\nlocal function pad{i}_{f}(a, b)\n  local t = {{}}\n  for j = 1, a do t[j] = j * b + {f} end\n  if #t > 3 then return t[1] + t[#t] else return 0 end\nend\n");
        return sb.ToString();
    }

    private static void Report(string name, int runs, Action run)
    {
        var times = new double[runs];
        for (var i = 0; i < runs; i++)
        {
            var sw = Stopwatch.StartNew();
            run();
            times[i] = sw.Elapsed.TotalMilliseconds;
        }

        Array.Sort(times);
        Console.WriteLine($"| {name} | {times[runs / 2]:F1} |");
    }
}
