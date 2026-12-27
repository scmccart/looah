extern alias generators;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using generators::Looah.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Looah.Generators.Tests;

/// <summary>Runs the generator on sources, as a host's compiler does.</summary>
internal sealed class Generation
{
    private static readonly CSharpParseOptions Parse = CSharpParseOptions.Default;

    /// <summary>The folder the host's project is in, for scripts.</summary>
    public const string ProjectFolder = "/src/Game/";

    private GeneratorDriver _driver;
    private readonly AdditionalText[] _scripts;
    private CSharpCompilation _compilation;

    /// <param name="sources">The host's files, each with its own usings.</param>
    /// <param name="nullable">The host's nullable setting.</param>
    /// <param name="library">Another assembly that the host uses.</param>
    /// <param name="scripts">
    /// The host's Lua files, by their paths in <see cref="ProjectFolder"/>. If there are any, the generator for scripts runs,
    /// and otherwise the one for interop.
    /// </param>
    /// <param name="optimize">Whether the host is built without debugging.</param>
    /// <param name="compilerFolder">The folder the compiler runs in, if it says so.</param>
    /// <param name="projectProperty">What MSBuild says the project's folder is.</param>
    public Generation(
        string[] sources, NullableContextOptions nullable = NullableContextOptions.Enable, string? library = null,
        IEnumerable<AdditionalText>? scripts = null, bool optimize = true, string? compilerFolder = null, string projectProperty = ProjectFolder)
    {
        _scripts = [.. scripts ?? []];
        IIncrementalGenerator generator = scripts is null ? new LuaInteropGenerator() : new LuaScriptsGenerator();
        _driver = CSharpGeneratorDriver.Create(
            [generator.AsSourceGenerator()],
            _scripts,
            Parse,
            new BuildOptions(projectProperty),
            new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
        var options = new CSharpCompilationOptions(
            OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: nullable, generalDiagnosticOption: ReportDiagnostic.Error, warningLevel: 9999,
            allowUnsafe: true, optimizationLevel: optimize ? OptimizationLevel.Release : OptimizationLevel.Debug,
            sourceReferenceResolver: compilerFolder is null ? null : new SourceFileResolver([], compilerFolder));
        IEnumerable<MetadataReference> references = _references;
        if (library is not null)
        {
            var compiled = CSharpCompilation.Create("Library", [Tree(library, -1)], references, options);
            Assert.Empty(compiled.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning));
            references = references.Append(compiled.ToMetadataReference());
        }

        _compilation = CSharpCompilation.Create("Host", sources.Select((s, i) => Tree(s, i)), references, options);
        Run();
    }

    private Compilation _output = null!;

    public GeneratorRunResult Result { get; private set; }

    /// <summary>Everything the compiler says about the host's files and the generated ones together.</summary>
    public ImmutableArray<Diagnostic> CompilerDiagnostics { get; private set; }

    /// <summary>What the generator refused: "LUA001 at the text it points to: message".</summary>
    public string[] Refused => [.. Result.Diagnostics.Select(d => $"{d.Id} at {At(d)}: {d.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}")];

    public string Text => string.Concat(Result.GeneratedSources.Select(s => s.SourceText.ToString()));

    /// <summary>Why the models that are printed were or weren't made again in the last run.</summary>
    public IncrementalStepRunReason[] ModelReasons => Reasons(LuaInteropGenerator.ModelStep);

    /// <summary>Why the outputs of a step were or weren't made again in the last run.</summary>
    public IncrementalStepRunReason[] Reasons(string step) =>
        [.. Result.TrackedSteps.GetValueOrDefault(step, []).SelectMany(s => s.Outputs).Select(o => o.Reason)];

    /// <summary>Replaces a script.</summary>
    public void EditScript(int file, AdditionalText script)
    {
        _driver = _driver.ReplaceAdditionalText(_scripts[file], script);
        _scripts[file] = script;
        Run();
    }

    /// <summary>The compiled host.</summary>
    public System.Reflection.Assembly Load()
    {
        using var image = new MemoryStream();
        var emitted = _output.Emit(image);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics.Take(10)));
        return System.Reflection.Assembly.Load(image.ToArray());
    }

    public void Edit(int file, string source)
    {
        _compilation = _compilation.ReplaceSyntaxTree(_compilation.SyntaxTrees[file], Tree(source, file));
        Run();
    }

    private void Run()
    {
        _driver = _driver.RunGeneratorsAndUpdateCompilation(_compilation, out _output, out _);
        Result = _driver.GetRunResult().Results[0];
        Assert.Null(Result.Exception);
        CompilerDiagnostics = [.. _output.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning)];
    }

    private string At(Diagnostic diagnostic)
    {
        var place = diagnostic.Location.GetLineSpan();
        return _scripts.FirstOrDefault(s => s.Path == place.Path) is { } script
            ? $"{place.Path[ProjectFolder.Length..]}:{place.StartLinePosition.Line + 1}"
            : _compilation.SyntaxTrees.Single(t => t.FilePath == place.Path).GetText().ToString(diagnostic.Location.SourceSpan);
    }

    private static SyntaxTree Tree(string source, int index) => CSharpSyntaxTree.ParseText(source, Parse, $"File{index}.cs");

    // What this process runs on, but not the generator, which has the front end's types too.
    // Read once: it takes longer than most tests.
    private static readonly MetadataReference[] _references = [.. LoadedReferences("Looah.Runtime", "Looah.Frontend", "netstandard")];

    /// <summary>.NET's assemblies that this process can load, and others by name.</summary>
    internal static IEnumerable<MetadataReference> LoadedReferences(params string[] others) =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileNameWithoutExtension(p) is var name && (name.StartsWith("System.", StringComparison.Ordinal) || others.Contains(name)))
            .Select(p => MetadataReference.CreateFromFile(p));

    /// <summary>Checks a text against the one recorded in <c>Snapshots</c>, and writes it beside that for copying.</summary>
    public static void AssertRecorded(string name, string actual)
    {
        var recorded = Path.Combine(AppContext.BaseDirectory, "Snapshots", name + ".txt");
        File.WriteAllText(recorded + ".actual", actual);
        Assert.True(
            File.Exists(recorded) && File.ReadAllText(recorded).ReplaceLineEndings("\n") == actual,
            $"The output changed. If that is intended, copy {recorded}.actual to tests/Looah.Generators.Tests/Snapshots/{name}.txt.");
    }

    // What MSBuild tells a generator.
    private sealed class BuildOptions(string projectFolder) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Global(projectFolder);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => GlobalOptions;

        private sealed class Global(string projectFolder) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
            {
                value = key == "build_property.ProjectDir" ? projectFolder : null;
                return value is not null;
            }
        }
    }
}

/// <summary>A Lua file of a host's project.</summary>
/// <param name="path">Its path in the project's folder, or its full path.</param>
/// <param name="text">Its text.</param>
/// <param name="encoding">How it was read.</param>
internal sealed class Script(string path, string text, Encoding? encoding = null) : AdditionalText
{
    private readonly SourceText _text = SourceText.From(text, encoding ?? Encoding.UTF8);

    public override string Path { get; } = System.IO.Path.IsPathRooted(path) ? path : Generation.ProjectFolder + path;

    public override SourceText GetText(CancellationToken cancellationToken = default) => _text;
}
