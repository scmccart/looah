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
            var property = member as IPropertySymbol is { IsPartialDefinition: true, PartialImplementationPart: null } partial ? partial : null;
            if ((property is null && mark is null) || (property is not null && IsMissing(property.Type)))
            {
                continue; // not an entry, or one whose type is the compiler's error, which a body would repeat
            }

            var memberPlace = SourcePlace.Of(member, place);
            var why = property is null ? "only a partial property without a body can." : WhyNot(property, mark);
            if (why is not null)
            {
                problems.Add(new(Diagnostics.Member, memberPlace, $"'{Display(member)}' can't be an entry of the table: {why}"));
            }

            if (property is { IsIndexer: false, RefKind: RefKind.None })
            {
                var conversion = why is null ? conversions.Read(property.Type, property.GetAttributes(), memberPlace) : null;
                properties.Add(Model(property, LuaName(mark, 0, property.Name, naming), conversion, memberPlace, cancel));
            }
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

        if (new[] { RuntimeNames.TableAttribute, RuntimeNames.ObjectAttribute, RuntimeNames.BindingAttribute }.Any(a => Attribute(type, a) is not null))
        {
            return $"'{type.Name}' can't be both a [LuaTableView] and a [LuaTable], [LuaObject] or [LuaBinding].";
        }

        var members = type.GetMembers();
        var why =
            type.IsAbstract ? "it is abstract."
            : type.IsRefLikeType ? "it is a ref struct."
            : type.IsRecord ? "it is a record, whose ToString reads every property. A script's table could make that fail, or never end."
            : Bases(type).Any() ? "it has a base class."
            : type.DeclaringSyntaxReferences.Any(r => r.GetSyntax(cancel) is TypeDeclarationSyntax { ParameterList: not null })
                ? "it has a primary constructor, and the generated one takes the engine and the table."
            : type.InstanceConstructors.Any(IsGenerated)
                ? "it has a constructor that takes an engine and a table, which is the generated one. Give yours another parameter and call that with 'this(engine, table)'."

            // Fields in two parts of a struct have no order, of which the compiler warns in the host's code.
            : type.IsValueType && members.Any(m => m is IFieldSymbol { IsStatic: false } or IEventSymbol { IsStatic: false, AddMethod.IsImplicitlyDeclared: true })
                ? "it is a struct with a field, event or automatic property of its own. Make it a class."
            : members.FirstOrDefault(IsRequiredMember) is { } required ? $"'{required.Name}' is 'required', but a table is all it is made of."
            : null;
        return why is not null ? $"'{type.Name}' can't be a view: {why}" : WhyNotNamed(type, RuntimeNames.NestedView, RuntimeNames.ViewField);
    }

    private static bool IsGenerated(IMethodSymbol constructor) =>
        constructor.Parameters.Length == 2 && IsRuntimeType(constructor.Parameters[0].Type, RuntimeNames.EngineType)
        && IsRuntimeType(constructor.Parameters[1].Type, RuntimeNames.TableType);

    private static string? WhyNot(IPropertySymbol property, AttributeData? mark) =>
        property.IsIndexer ? "it is an indexer."
        : property.RefKind != RefKind.None ? "it returns a reference."
        : property.IsStatic ? "it is static."
        : property.SetMethod is { IsInitOnly: true } ? "'init' can't change the table later. Make it 'set', or leave it out."
        : mark is not null && property.SetMethod is not null && Named(mark, RuntimeNames.ReadOnly) is true ? "it is read-only, but has a setter. Leave that out."
        : Attribute(property, RuntimeNames.IgnoreAttribute) is not null || Attribute(property, RuntimeNames.ExtraAttribute) is not null
            ? "[LuaIgnore] and [LuaExtra] are for the members of a [LuaTable] type."
        : null;

    private static bool IsMissing(ITypeSymbol type) => type switch
    {
        IErrorTypeSymbol => true,
        IArrayTypeSymbol array => IsMissing(array.ElementType),
        INamedTypeSymbol named => named.TypeArguments.Any(IsMissing),
        _ => false,
    };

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
