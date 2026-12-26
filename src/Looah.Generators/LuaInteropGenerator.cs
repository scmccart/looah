using System;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Looah.Generators;

/// <summary>
/// Generates bindings and conversions of .NET types for Lua, and views and contracts of Lua tables. Only wiring:
/// <see cref="BindingReader"/>, <see cref="ShapeReader"/>, <see cref="TableViewReader"/>, <see cref="EnumReader"/> and
/// <see cref="ContractReader"/> make a model of each marked type, <see cref="BindingResolver"/> decides, and
/// <see cref="CodeWriter"/> prints (pure-core R5, R6).
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class LuaInteropGenerator : IIncrementalGenerator
{
    /// <summary>The name of the step whose outputs are what is printed, for tests of caching.</summary>
    internal const string ModelStep = "Looah.Model";

    /// <inheritdoc/>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var objects = Read(context, RuntimeNames.ObjectAttribute, static (c, cancel) => BindingReader.Read(c, BindingForm.Object, cancel));
        var bindings = Read(context, RuntimeNames.BindingAttribute, static (c, cancel) => BindingReader.Read(c, BindingForm.Binding, cancel));
        var modules = Read(context, RuntimeNames.ModuleAttribute, static (c, cancel) => BindingReader.Read(c, BindingForm.Module, cancel));
        var shapes = Read(context, RuntimeNames.TableAttribute, ShapeReader.Read);
        var views = Read(context, RuntimeNames.TableViewAttribute, TableViewReader.Read);
        var enums = context.SyntaxProvider.ForAttributeWithMetadataName(
            RuntimeNames.EnumAttribute, static (node, _) => node is EnumDeclarationSyntax, EnumReader.Read);
        var contracts = Read(context, RuntimeNames.ContractAttribute, ContractReader.Read);
        var bound = bindings
            .Where(static r => r.Offered is not null)
            .Select(static (r, _) => r.Offered!)
            .Collect()
            .Select(static (all, _) => all.OrderBy(b => b.Type, StringComparer.Ordinal).ThenBy(b => b.Binding, StringComparer.Ordinal).ToEquatable());

        // Almost always empty. Roslyn ignores the case of file names, and ends a generator that gives one twice.
        var all = new[] { objects, bindings, modules, shapes, views, enums, contracts };
        var ambiguous = all
            .Select(static kind => kind.Where(static r => r.Model is not null).Select(static (r, _) => r.Model!.Type).Collect())
            .Aggregate(static (some, others) => some.Combine(others).Select(static (pair, _) => pair.Left.AddRange(pair.Right)))
            .Select(static (types, _) => types
                .GroupBy(t => t, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .SelectMany(g => g)
                .OrderBy(t => t, StringComparer.Ordinal)
                .ToEquatable());
        foreach (var kind in all)
        {
            Register(context, kind, bound, ambiguous);
        }

        var stray = context.SyntaxProvider.ForAttributeWithMetadataName(
            RuntimeNames.MemberAttribute, static (_, _) => true, static (c, _) => BindingReader.StrayMark(c));
        context.RegisterSourceOutput(stray, Report);
    }

    private static IncrementalValuesProvider<ReadResult> Read(
        IncrementalGeneratorInitializationContext context, string attribute, Func<GeneratorAttributeSyntaxContext, CancellationToken, ReadResult> read) =>
        context.SyntaxProvider.ForAttributeWithMetadataName(attribute, static (node, _) => node is TypeDeclarationSyntax, read);

    private static void Register(
        IncrementalGeneratorInitializationContext context, IncrementalValuesProvider<ReadResult> read,
        IncrementalValueProvider<EquatableArray<BoundType>> bound, IncrementalValueProvider<EquatableArray<string>> ambiguous)
    {
        var resolved = read.Combine(bound).Select(static (pair, _) => BindingResolver.Resolve(pair.Left, pair.Right));
        var problems = resolved.SelectMany(static (r, _) => r.Problems);
        context.RegisterSourceOutput(problems.Where(static p => !p.IsWarning), Report);

        // The one step that sees the compilation, and so runs after every edit: once for all the warnings there are.
        context.RegisterSourceOutput(
            problems.Where(static p => p.IsWarning).Collect().Combine(context.CompilationProvider),
            static (c, pair) =>
            {
                if (pair.Left.Length > 0)
                {
                    var trees = pair.Right.SyntaxTrees.ToLookup(static t => t.FilePath);
                    foreach (var problem in pair.Left)
                    {
                        c.ReportDiagnostic(problem.ToDiagnostic(trees));
                    }
                }
            });

        // Without the places members are declared at, so that an edit above them prints nothing again.
        var models = resolved
            .Where(static r => r.Model is not null)
            .Select(static (r, _) => CodeWriter.WithoutPlaces(r.Model!))
            .WithTrackingName(ModelStep);
        context.RegisterSourceOutput(
            models.Combine(ambiguous),
            static (c, pair) => c.AddSource(CodeWriter.FileName(pair.Left, pair.Right), CodeWriter.Write(pair.Left)));
    }

    private static void Report(SourceProductionContext context, Problem? problem)
    {
        if (problem is not null)
        {
            context.ReportDiagnostic(problem.ToDiagnostic());
        }
    }
}
