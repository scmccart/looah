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
            RuntimeNames.ScriptsAttribute, static (node, _) => node is ClassDeclarationSyntax, ScriptReader.ReadSet);
        var sets = read.Where(static r => r.Model is not null).Select(static (r, _) => r.Model!);
        var projectFolder = context.AnalyzerConfigOptionsProvider.Select(static (options, _) =>
            options.GlobalOptions.TryGetValue("build_property.ProjectDir", out var folder) && folder.Length > 0 ? folder : null);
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

        context.RegisterSourceOutput(read.Select(static (r, _) => r.Problem), Report);
        context.RegisterSourceOutput(scripts.SelectMany(static (s, _) => s.Problems), Report);
        context.RegisterSourceOutput(resolved.SelectMany(static (s, _) => s.Problems), Report);

        // Names only: the set's own part doesn't change when a script's text does. Places aren't printed.
        context.RegisterSourceOutput(
            resolved.Select(static (s, _) => new ScriptSet(WithoutPlace(s.Model), s.Scripts.Select(WithoutContent).ToEquatable(), default)),
            static (c, set) => c.AddSource(FileName(set.Model), ScriptWriter.Write(set)));
        context.RegisterSourceOutput(
            resolved.SelectMany(static (s, _) => s.Scripts.Select(e => e with { Set = WithoutPlace(e.Set) })).WithTrackingName(EntryStep),
            static (c, entry) => c.AddSource(FileName(entry.Set, entry.Class + "."), ScriptWriter.Write(entry)));
    }

    private static ScriptSetModel WithoutPlace(ScriptSetModel set) => set with { Place = new SourcePlace("", default, default) };

    private static ScriptEntry WithoutContent(ScriptEntry entry) => entry with
    {
        Set = WithoutPlace(entry.Set),
        Script = new ScriptModel("", "", 0, default, true, default),
    };

    private static string FileName(ScriptSetModel set, string part = "") =>
        set.Type.Replace("global::", "").Replace("@", "") + "." + part + "Lua.g.cs";

    private static void Report(SourceProductionContext context, Problem? problem)
    {
        if (problem is not null)
        {
            context.ReportDiagnostic(problem.ToDiagnostic());
        }
    }
}
