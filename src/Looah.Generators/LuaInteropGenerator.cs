using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Looah.Generators;

/// <summary>
/// Generates bindings of .NET classes for Lua. Only wiring: <see cref="BindingReader"/> makes a model of each marked class,
/// <see cref="BindingResolver"/> decides, and <see cref="BindingWriter"/> prints (pure-core R5, R6).
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class LuaInteropGenerator : IIncrementalGenerator
{
    /// <summary>The name of the step whose outputs are what is printed, for tests of caching.</summary>
    internal const string ModelStep = "Looah.Model";

    /// <inheritdoc/>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var objects = Read(context, RuntimeNames.ObjectAttribute, isObject: true);
        var bindings = Read(context, RuntimeNames.BindingAttribute, isObject: false);
        var bound = bindings
            .Where(static r => r.Offered is not null)
            .Select(static (r, _) => r.Offered!)
            .Collect()
            .Select(static (all, _) => all.OrderBy(b => b.Type, StringComparer.Ordinal).ThenBy(b => b.Binding, StringComparer.Ordinal).ToEquatable());

        // Almost always empty. Roslyn ignores the case of file names, and ends a generator that gives one twice.
        var ambiguous = objects.Collect().Combine(bindings.Collect()).Select(static (all, _) => all.Left.Concat(all.Right)
            .Where(r => r.Model is not null)
            .Select(r => r.Model!.Type)
            .GroupBy(t => t, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .SelectMany(g => g)
            .OrderBy(t => t, StringComparer.Ordinal)
            .ToEquatable());
        Register(context, objects, bound, ambiguous);
        Register(context, bindings, bound, ambiguous);

        var stray = context.SyntaxProvider.ForAttributeWithMetadataName(
            RuntimeNames.MemberAttribute, static (_, _) => true, static (c, _) => BindingReader.StrayMark(c));
        context.RegisterSourceOutput(stray, Report);
    }

    private static IncrementalValuesProvider<ReadResult> Read(IncrementalGeneratorInitializationContext context, string attribute, bool isObject) =>
        context.SyntaxProvider.ForAttributeWithMetadataName(
            attribute,
            static (node, _) => node is TypeDeclarationSyntax,
            (c, cancel) => BindingReader.Read(c, isObject, cancel));

    private static void Register(
        IncrementalGeneratorInitializationContext context, IncrementalValuesProvider<ReadResult> read,
        IncrementalValueProvider<EquatableArray<BoundType>> bound, IncrementalValueProvider<EquatableArray<string>> ambiguous)
    {
        var resolved = read.Combine(bound).Select(static (pair, _) => BindingResolver.Resolve(pair.Left, pair.Right));
        context.RegisterSourceOutput(resolved.SelectMany(static (r, _) => r.Problems), Report);

        // Without the places members are declared at, so that an edit above them prints nothing again.
        var models = resolved
            .Where(static r => r.Model is not null)
            .Select(static (r, _) => BindingWriter.WithoutPlaces(r.Model!))
            .WithTrackingName(ModelStep);
        context.RegisterSourceOutput(
            models.Combine(ambiguous),
            static (c, pair) => c.AddSource(BindingWriter.FileName(pair.Left, pair.Right), BindingWriter.Write(pair.Left)));
    }

    private static void Report(SourceProductionContext context, Problem? problem)
    {
        if (problem is not null)
        {
            context.ReportDiagnostic(problem.ToDiagnostic());
        }
    }
}
