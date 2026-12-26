extern alias generators;
using System.Collections.Immutable;
using generators::Looah.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Looah.Generators.Tests;

/// <summary>Runs the generator on sources, as a host's compiler does.</summary>
internal sealed class Generation
{
    private static readonly CSharpParseOptions Parse = CSharpParseOptions.Default;

    private GeneratorDriver _driver = CSharpGeneratorDriver.Create(
        [new LuaInteropGenerator().AsSourceGenerator()],
        parseOptions: Parse,
        driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

    private CSharpCompilation _compilation;

    /// <param name="sources">The host's files, each with its own usings.</param>
    /// <param name="nullable">The host's nullable setting.</param>
    /// <param name="library">Another assembly that the host uses.</param>
    public Generation(string[] sources, NullableContextOptions nullable = NullableContextOptions.Enable, string? library = null)
    {
        var options = new CSharpCompilationOptions(
            OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: nullable, generalDiagnosticOption: ReportDiagnostic.Error, warningLevel: 9999,
            allowUnsafe: true);
        var references = References();
        if (library is not null)
        {
            var compiled = CSharpCompilation.Create("Library", [Tree(library, -1)], references, options);
            Assert.Empty(compiled.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning));
            references = references.Append(compiled.ToMetadataReference());
        }

        _compilation = CSharpCompilation.Create("Host", sources.Select((s, i) => Tree(s, i)), references, options);
        Run();
    }

    public GeneratorRunResult Result { get; private set; }

    /// <summary>Everything the compiler says about the host's files and the generated ones together.</summary>
    public ImmutableArray<Diagnostic> CompilerDiagnostics { get; private set; }

    /// <summary>What the generator refused: "LUA001 at the text it points to: message".</summary>
    public string[] Refused => [.. Result.Diagnostics.Select(d => $"{d.Id} at {At(d)}: {d.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}")];

    public string Text => string.Concat(Result.GeneratedSources.Select(s => s.SourceText.ToString()));

    /// <summary>Why the models that are printed were or weren't made again in the last run.</summary>
    public IncrementalStepRunReason[] ModelReasons =>
        [.. Result.TrackedSteps.GetValueOrDefault(LuaInteropGenerator.ModelStep, []).SelectMany(s => s.Outputs).Select(o => o.Reason)];

    public void Edit(int file, string source)
    {
        _compilation = _compilation.ReplaceSyntaxTree(_compilation.SyntaxTrees[file], Tree(source, file));
        Run();
    }

    private void Run()
    {
        _driver = _driver.RunGeneratorsAndUpdateCompilation(_compilation, out var output, out _);
        Result = _driver.GetRunResult().Results[0];
        Assert.Null(Result.Exception);
        CompilerDiagnostics = [.. output.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning)];
    }

    private string At(Diagnostic diagnostic)
    {
        var tree = _compilation.SyntaxTrees.Single(t => t.FilePath == diagnostic.Location.GetLineSpan().Path);
        return tree.GetText().ToString(diagnostic.Location.SourceSpan);
    }

    private static SyntaxTree Tree(string source, int index) => CSharpSyntaxTree.ParseText(source, Parse, $"File{index}.cs");

    // What this process runs on, but not the generator, which has the front end's types too.
    private static IEnumerable<MetadataReference> References() =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileNameWithoutExtension(p) is var name && (name.StartsWith("System.", StringComparison.Ordinal) || name is "Looah.Runtime" or "Looah.Frontend" or "netstandard"))
            .Select(p => MetadataReference.CreateFromFile(p));
}
