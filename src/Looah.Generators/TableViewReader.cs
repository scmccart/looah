using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Looah.Generators.Symbols;

namespace Looah.Generators;

/// <summary>Reads a <c>[LuaTableView]</c> type into a <see cref="TableViewModel"/>.</summary>
internal static class TableViewReader
{
    private static readonly SymbolDisplayFormat TypeAsWritten =
        SymbolDisplayFormat.FullyQualifiedFormat.AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    public static ReadResult Read(GeneratorAttributeSyntaxContext context, CancellationToken cancel)
    {
        var type = (INamedTypeSymbol)context.TargetSymbol;
        if (type.TypeKind is not (TypeKind.Class or TypeKind.Struct) || IsSecondMark(type, RuntimeNames.TableViewAttribute, context.Attributes[0]))
        {
            return ReadResult.Nothing; // the compiler's error
        }

        var place = SourcePlace.Of(((TypeDeclarationSyntax)context.TargetNode).Identifier.GetLocation());
        if (WhyNot(type, cancel) is { } reason)
        {
            return ReadResult.Refused(Diagnostics.TableView, place, reason);
        }

        var compilation = context.SemanticModel.Compilation;
        var problems = new List<Problem>();
        var conversions = new ConversionReader(compilation, problems);
        var naming = NamingOf(compilation.Assembly);
        var properties = new List<ViewProperty>();
        foreach (var member in type.GetMembers())
        {
            cancel.ThrowIfCancellationRequested();
            var mark = Attribute(member, RuntimeNames.MemberAttribute);
            var memberPlace = SourcePlace.Of(member, place);
            if (member is not IPropertySymbol { IsPartialDefinition: true, PartialImplementationPart: null } property)
            {
                if (mark is not null)
                {
                    problems.Add(new(Diagnostics.Member, memberPlace, $"'{Display(member)}' can't be an entry of the table: only a partial property without a body can."));
                }

                continue;
            }

            if (WhyNot(property, mark) is { } why)
            {
                problems.Add(new(Diagnostics.Member, memberPlace, $"'{Display(member)}' can't be an entry of the table: {why}"));
                if (property.IsIndexer || property.RefKind != RefKind.None)
                {
                    continue;
                }

                properties.Add(Model(property, LuaName(mark, 0, property.Name, naming), null, memberPlace, cancel));
                continue;
            }

            var conversion = conversions.Read(property.Type, property.GetAttributes(), memberPlace);
            properties.Add(Model(property, LuaName(mark, 0, property.Name, naming), conversion, memberPlace, cancel));
        }

        return new(
            new TableViewModel(NamespaceOf(type), ContainersOf(type), Declaration(type), FullName(type), Escape(type.Name), properties.ToEquatable()),
            null, default, problems.ToEquatable());
    }

    /// <summary>Whether a marked type isn't implemented. Its own error says so.</summary>
    public static bool IsRefused(INamedTypeSymbol marked, Compilation compilation) =>
        SymbolEqualityComparer.Default.Equals(marked.ContainingAssembly, compilation.Assembly) && WhyNot(marked.OriginalDefinition, default) is not null;

    private static string? WhyNot(INamedTypeSymbol type, CancellationToken cancel)
    {
        if (WhyNotExtend(type, "view", "a view", cancel) is { } reason)
        {
            return reason;
        }

        if (type.IsRefLikeType || type.IsAbstract)
        {
            return $"'{type.Name}' can't be a view: it is {(type.IsAbstract ? "abstract" : "a ref struct")}.";
        }

        if (new[] { RuntimeNames.TableAttribute, RuntimeNames.ObjectAttribute, RuntimeNames.BindingAttribute }.Any(a => Attribute(type, a) is not null))
        {
            return $"'{type.Name}' can't be both a [LuaTableView] and a [LuaTable], [LuaObject] or [LuaBinding].";
        }

        if (Bases(type).Any())
        {
            return $"'{type.Name}' can't be a view: it has a base class.";
        }

        if (type.DeclaringSyntaxReferences.Any(r => r.GetSyntax(cancel) is TypeDeclarationSyntax { ParameterList: not null }))
        {
            return $"'{type.Name}' can't be a view: it has a primary constructor, and the generated one takes the engine and the table.";
        }

        // Fields in two parts of a struct have no order, of which the compiler warns in the host's code.
        if (type.IsValueType && type.GetMembers().Any(m => m is IFieldSymbol { IsStatic: false }))
        {
            return $"'{type.Name}' can't be a view: it is a struct with a field or automatic property of its own. Make it a class.";
        }

        if (type.GetMembers().FirstOrDefault(m => m is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true }) is { } required)
        {
            return $"'{type.Name}' can't be a view: '{required.Name}' is 'required', but a table is all it is made of.";
        }

        return new[] { RuntimeNames.NestedView,RuntimeNames.ViewField }.FirstOrDefault(n => type.Name == n || !type.GetMembers(n).IsEmpty) is { } taken
            ? $"'{type.Name}' can't use the name '{taken}', which a generated member has."
            : null;
    }

    private static string? WhyNot(IPropertySymbol property, AttributeData? mark) =>
        property.IsIndexer ? "it is an indexer."
        : property.RefKind != RefKind.None ? "it returns a reference."
        : property.IsStatic ? "it is static."
        : property.SetMethod is { IsInitOnly: true } ? "'init' can't change the table later. Make it 'set', or leave it out."
        : mark is not null && property.SetMethod is not null && Named(mark, RuntimeNames.ReadOnly) is true ? "it is read-only, but has a setter. Leave that out."
        : null;

    private static ViewProperty Model(IPropertySymbol property, string name, Conversion? conversion, SourcePlace place, CancellationToken cancel)
    {
        var syntax = (PropertyDeclarationSyntax)property.DeclaringSyntaxReferences[0].GetSyntax(cancel);
        var accessors = syntax.AccessorList?.Accessors ?? default;
        return new(
            name, Display(property), $"{Text(syntax.Modifiers)}{property.Type.ToDisplayString(TypeAsWritten)} {Escape(property.Name)}",
            Accessor(SyntaxKind.GetAccessorDeclaration), Accessor(SyntaxKind.SetAccessorDeclaration) ?? Accessor(SyntaxKind.InitAccessorDeclaration),
            conversion, place);

        string? Accessor(SyntaxKind kind) => accessors.FirstOrDefault(a => a.IsKind(kind)) is { } found ? Text(found.Modifiers) + found.Keyword.Text : null;
    }

    private static string Text(SyntaxTokenList modifiers) => string.Concat(modifiers.Select(m => m.Text + " "));
}
