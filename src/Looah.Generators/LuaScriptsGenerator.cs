using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Looah.Generators;

/// <summary>
/// Compiles a project's Lua scripts to C# for the classes marked <c>[LuaScripts]</c> (add-build-time-lua). Only wiring:
/// <see cref="ScriptReader"/> makes the models, with <see cref="FunctionWriter"/> for the functions, and
/// <see cref="ScriptWriter"/> prints (pure-core R5, R6).
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class LuaScriptsGenerator : IIncrementalGenerator
{
    /// <summary>The name of the step that compiles a script, for tests of caching.</summary>
    internal const string ScriptStep = "Looah.Script";

    /// <summary>The name of the step whose outputs are what is printed for each script, for tests of caching.</summary>
    internal const string EntryStep = "Looah.ScriptEntry";

    /// <inheritdoc/>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var read = context.SyntaxProvider.ForAttributeWithMetadataName(
            RuntimeNames.ScriptsAttribute, static (node, _) => node is TypeDeclarationSyntax, ScriptReader.ReadSet);
        var sets = read.Where(static r => r.Model is not null).Select(static (r, _) => r.Model!);
        var ambiguous = sets.Select(static (s, _) => s.Type).Collect().Select(static (types, _) => CodeWriter.Ambiguous(types));

        // The compiler runs in the project's folder. The property is for hosts that don't say where they are: Roslyn reads
        // it up to a # or ; in it, which a folder such as C# has.
        var projectFolder = context.CompilationProvider
            .Select(static (c, _) => (c.Options.SourceReferenceResolver as SourceFileResolver)?.BaseDirectory)
            .Combine(context.AnalyzerConfigOptionsProvider.Select(static (options, _) =>
                options.GlobalOptions.TryGetValue("build_property.ProjectDir", out var folder) && folder.Length > 0 ? folder : null))
            .Select(static (pair, _) => pair.Left ?? pair.Right);
        var folders = sets.Select(static (s, _) => s.Folder).Collect().Combine(projectFolder).Select(static (pair, _) =>
            pair.Left.Select(f => ScriptReader.Normalize(pair.Right ?? "", f)).Distinct().ToEquatable());

        // In a Debug build only the sources: .NET wouldn't optimize the functions, and they would be slower than the
        // interpreter (D6).
        var optimize = context.CompilationProvider.Select(static (c, _) => c.Options.OptimizationLevel == OptimizationLevel.Release);
        var scripts = context.AdditionalTextsProvider
            .Combine(folders)
            .Where(static pair => ScriptReader.IsScript(pair.Left.Path, pair.Right))
            .Select(static (pair, _) => pair.Left)
            .Combine(optimize)
            .Select(static (pair, cancel) => ScriptReader.ReadScript(pair.Left, pair.Right, cancel))
            .WithTrackingName(ScriptStep);
        var resolved = sets.Combine(projectFolder).Combine(scripts.Collect())
            .Select(static (pair, _) => ScriptReader.Resolve(pair.Left.Left, pair.Left.Right, pair.Right));

        context.RegisterSourceOutput(read.Select(static (r, _) => r.Problem), Problem.Report);
        context.RegisterSourceOutput(scripts.SelectMany(static (s, _) => s.Problems), Problem.Report);
        context.RegisterSourceOutput(resolved.SelectMany(static (s, _) => s.Problems), Problem.Report);

        // Names only: the set's own part doesn't change when a script's text does.
        context.RegisterSourceOutput(
            resolved.Select(static (s, _) => new ScriptSet(s.Model, s.Scripts.Select(WithoutContent).ToEquatable(), default)).Combine(ambiguous),
            static (c, pair) => c.AddSource(CodeWriter.FileName(pair.Left.Model.Type, pair.Right), ScriptWriter.Write(pair.Left)));
        context.RegisterSourceOutput(
            resolved.SelectMany(static (s, _) => s.Scripts).WithTrackingName(EntryStep).Combine(ambiguous),
            static (c, pair) => c.AddSource(CodeWriter.FileName(pair.Left.Set.Type, pair.Right, pair.Left.Class), ScriptWriter.Write(pair.Left)));
    }

    private static ScriptEntry WithoutContent(ScriptEntry entry) => entry with { Script = new ScriptModel("", "", 0, default, true, default) };
}
