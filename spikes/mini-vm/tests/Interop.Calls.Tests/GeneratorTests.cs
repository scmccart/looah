// Generator runs are synchronous and fast; threading test cancellation through Roslyn adds nothing.
#pragma warning disable xUnit1051

using MiniVm.Interop.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace MiniVm.Interop.Tests;

/// <summary>Tasks 2.3 and 3.3: the generated source, its diagnostics, and incremental caching.</summary>
public class GeneratorTests
{
    private static readonly MetadataReference[] References =
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p)),
        MetadataReference.CreateFromFile(typeof(LuaEngine).Assembly.Location),
        MetadataReference.CreateFromFile(typeof(LuaContractAttribute).Assembly.Location),
    ];

    private static readonly CSharpParseOptions Parse = new(LanguageVersion.Preview);

    private static CSharpCompilation Compile(params string[] sources) =>
        CSharpCompilation.Create("Probe", sources.Select(s => CSharpSyntaxTree.ParseText(s, Parse, path: "Probe.cs")), References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    private static GeneratorDriver Driver() => CSharpGeneratorDriver.Create(
        [new CallsGenerator().AsSourceGenerator()],
        parseOptions: Parse,
        driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

    private const string Source = """
        using System.Threading.Tasks;
        using MiniVm.Interop;
        namespace Probe;
        [LuaContract]
        public interface IShop
        {
            double Price(string item, int count);
            [LuaName("restock")] void Restock(string item);
        }
        [LuaContract] public delegate bool Filter(double x);
        public static partial class Api
        {
            [LuaExport] public static double Twice(double x) => x * 2;
            [LuaExport] public static Task<string> FetchAsync(string url) => Task.FromResult(url);
            [LuaExport] public static void Log(string m) { }
        }
        """;

    [Fact]
    public void Generated_source_matches_the_snapshots_and_compiles()
    {
        var driver = Driver().RunGeneratorsAndUpdateCompilation(Compile(Source), out var output, out var diags);
        Assert.Empty(diags);
        Assert.Empty(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var trees = driver.GetRunResult().GeneratedTrees;
        Assert.Equal(3, trees.Length);
        foreach (var tree in trees)
        {
            var name = Path.GetFileName(tree.FilePath) + ".txt";
            var generated = tree.ToString().ReplaceLineEndings("\n");
            var path = Path.Combine(SnapshotDir(), name);
            if (!File.Exists(path))
            {
                File.WriteAllText(path, generated);
                Assert.Fail($"snapshot written to {path}; review and rerun");
            }

            Assert.Equal(File.ReadAllText(path).ReplaceLineEndings("\n"), generated);
        }
    }

    [Fact]
    public void Unsupported_contract_members_are_LUAC001()
    {
        var source = """
            using MiniVm.Interop;
            namespace Probe;
            [LuaContract]
            public interface IBad
            {
                int Count { get; }
                T Get<T>(string key);
                void Fill(out double x);
            }
            """;
        Driver().RunGeneratorsAndUpdateCompilation(Compile(source), out _, out var diags);
        Assert.Equal(3, diags.Length);
        Assert.All(diags, d => Assert.Equal("LUAC001", d.Id));
        Assert.Contains(diags, d => d.GetMessage().Contains("'Count'"));
        Assert.Contains(diags, d => d.GetMessage().Contains("generic"));
        Assert.Contains(diags, d => d.GetMessage().Contains("ref/out"));
    }

    [Fact]
    public void Exports_outside_a_static_partial_class_are_LUAC002()
    {
        var source = """
            using MiniVm.Interop;
            namespace Probe;
            public static class NotPartial { [LuaExport] public static void A() { } }
            public partial class NotStatic { [LuaExport] public void B() { } }
            """;
        Driver().RunGeneratorsAndUpdateCompilation(Compile(source), out _, out var diags);
        Assert.All(diags, d => Assert.Equal("LUAC002", d.Id));
        Assert.Contains(diags, d => d.GetMessage().Contains("'NotPartial' must be a static partial class"));
        Assert.Contains(diags, d => d.GetMessage().Contains("'B' must be static"));
    }

    private static readonly IncrementalStepRunReason[] Reuse = [IncrementalStepRunReason.Cached, IncrementalStepRunReason.Unchanged];

    [Fact]
    public void An_unrelated_edit_reuses_the_cached_models()
    {
        var driver = Driver().RunGenerators(Compile(Source));
        var edited = Compile(Source, "namespace Probe; public class Unrelated { }");
        var run = driver.RunGenerators(edited).GetRunResult().Results.Single();
        Assert.All(run.TrackedSteps["Contracts"].SelectMany(s => s.Outputs), o => Assert.Contains(o.Reason, Reuse));
        Assert.All(run.TrackedSteps["ExportOwners"].SelectMany(s => s.Outputs), o => Assert.Contains(o.Reason, Reuse));
    }

    private static string SnapshotDir([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.Combine(Path.GetDirectoryName(here)!, "Snapshots");
}
