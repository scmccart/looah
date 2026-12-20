// Generator runs here are synchronous and fast; threading test cancellation through Roslyn adds nothing.
#pragma warning disable xUnit1051

using System.Runtime.CompilerServices;
using Looah.Spikes.Generators;
using Looah.Spikes.Interop;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Looah.Spikes.Tests;

/// <summary>Task 4.3: generated-source snapshot, diagnostics, and incremental caching.</summary>
public class GeneratorTests
{
    private static readonly MetadataReference[] References =
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p)),
        MetadataReference.CreateFromFile(typeof(LuaValue).Assembly.Location),
    ];

    private static readonly CSharpParseOptions Parse = new(LanguageVersion.Preview);

    private static CSharpCompilation Compile(params string[] sources) =>
        CSharpCompilation.Create("Probe", sources.Select(s => CSharpSyntaxTree.ParseText(s, Parse)), References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    private static GeneratorDriver Driver() => CSharpGeneratorDriver.Create(
        [new LuaInteropGenerator().AsSourceGenerator()],
        parseOptions: Parse,
        driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

    private const string StatsSource = """
        using Looah.Spikes.Interop;
        namespace Probe;
        [LuaTable(Naming = LuaNaming.CamelCase)]
        public partial struct Stats
        {
            public int Strength { get; set; }
            public double? Luck { get; set; }
            [LuaName("agi")] public int Agility { get; set; }
        }
        """;

    [Fact]
    public void Generated_shape_matches_the_snapshot()
    {
        var driver = Driver().RunGeneratorsAndUpdateCompilation(Compile(StatsSource), out var output, out var diags);
        Assert.Empty(diags);
        Assert.Empty(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var generated = driver.GetRunResult().GeneratedTrees.Single().ToString().ReplaceLineEndings("\n");
        var path = Path.Combine(SnapshotDir(), "Stats.Lua.g.cs.txt");
        if (!File.Exists(path))
        {
            File.WriteAllText(path, generated);
            Assert.Fail($"snapshot written to {path}; review and rerun");
        }

        Assert.Equal(File.ReadAllText(path).ReplaceLineEndings("\n"), generated);
    }

    [Fact]
    public void Unsupported_member_type_is_LUA001()
    {
        var source = """
            using Looah.Spikes.Interop;
            namespace Probe;
            public sealed class Engine;
            [LuaTable] public partial class Car { public Engine Engine { get; set; } = new(); }
            """;
        Driver().RunGeneratorsAndUpdateCompilation(Compile(source), out _, out var diags);
        var d = Assert.Single(diags);
        Assert.Equal("LUA001", d.Id);
        Assert.Contains("Engine", d.GetMessage());
    }

    [Fact]
    public void Non_partial_type_is_LUA002_and_ambiguous_overloads_LUA003()
    {
        var source = """
            using Looah.Spikes.Interop;
            namespace Probe;
            [LuaTable] public class NotPartial { public int X { get; set; } }
            [LuaObject] public partial class Ambiguous
            {
                [LuaMember("f")] public void F(int a) { }
                [LuaMember("f")] public void F(double a) { }
            }
            """;
        Driver().RunGeneratorsAndUpdateCompilation(Compile(source), out _, out var diags);
        Assert.Contains(diags, d => d.Id == "LUA002");
        Assert.Contains(diags, d => d.Id == "LUA003");
    }

    [Fact]
    public void Unrelated_edit_leaves_outputs_cached()
    {
        var compilation = Compile(StatsSource, "namespace Probe; public class Other { public int A; }");
        var driver = Driver().RunGenerators(compilation);

        var edited = compilation.ReplaceSyntaxTree(
            compilation.SyntaxTrees.Last(),
            CSharpSyntaxTree.ParseText("namespace Probe; public class Other { public int A; public int B; }", Parse));
        var result = driver.RunGenerators(edited).GetRunResult().Results.Single();

        var shapeSteps = result.TrackedSteps[LuaInteropGenerator.Steps.Shapes];
        Assert.All(shapeSteps.SelectMany(s => s.Outputs), o => Assert.True(
            o.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged, $"shape step was {o.Reason}"));
        Assert.All(result.TrackedOutputSteps.SelectMany(kv => kv.Value).SelectMany(s => s.Outputs), o => Assert.True(
            o.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged, $"output step was {o.Reason}"));
    }

    private static string SnapshotDir([CallerFilePath] string file = "") => Path.Combine(Path.GetDirectoryName(file)!, "Snapshots");
}
