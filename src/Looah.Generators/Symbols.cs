using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Looah.Generators;

/// <summary>Where a type can be named, from the least.</summary>
internal enum Reach
{
    File,
    ContainingType,
    Assembly,
    Everywhere,
}

/// <summary>What the readers ask of symbols and attributes.</summary>
internal static class Symbols
{
    private static readonly SymbolDisplayFormat TypeAsWritten =
        SymbolDisplayFormat.FullyQualifiedFormat.AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    public static Reach ReachOf(ITypeSymbol type)
    {
        if (type is IArrayTypeSymbol array)
        {
            return ReachOf(array.ElementType);
        }

        var reach = type switch
        {
            INamedTypeSymbol { IsFileLocal: true } => Reach.File,
            { DeclaredAccessibility: Accessibility.Public } => Reach.Everywhere,
            { DeclaredAccessibility: Accessibility.Internal or Accessibility.ProtectedOrInternal } => Reach.Assembly,
            _ => Reach.ContainingType,
        };
        var parts = type is INamedTypeSymbol named ? named.TypeArguments.AsEnumerable() : Enumerable.Empty<ITypeSymbol>();
        return (type.ContainingType is { } outer ? parts.Append(outer) : parts).Select(ReachOf).Append(reach).Min();
    }

    /// <summary>Why nothing can be added to a type of this assembly, or null if it can.</summary>
    /// <param name="type">The type.</param>
    /// <param name="added">What is added, such as "binding".</param>
    /// <param name="done">What the type would be, such as "bound".</param>
    /// <param name="cancel">Cancels.</param>
    public static string? WhyNotExtend(INamedTypeSymbol type, string added, string done, CancellationToken cancel)
    {
        if (type.IsStatic)
        {
            return $"'{type.Name}' is static, so there are no objects of it to give to scripts.";
        }

        return WhyNotNest(type, type.Name, added, done, cancel);
    }

    /// <summary>Why nothing can be added in a type of this assembly for the one named, or null if it can.</summary>
    public static string? WhyNotNest(INamedTypeSymbol? within, string name, string added, string done, CancellationToken cancel)
    {
        for (var outer = within; outer is not null; outer = outer.ContainingType)
        {
            if (outer.IsFileLocal)
            {
                return $"'{outer.Name}' is local to its file, where generated code can't reach it.";
            }

            if (outer.IsGenericType)
            {
                return $"'{name}' can't be {done}: '{outer.Name}' is generic.";
            }

            if (!outer.DeclaringSyntaxReferences.Any(r => r.GetSyntax(cancel) is TypeDeclarationSyntax t && t.Modifiers.Any(SyntaxKind.PartialKeyword)))
            {
                return $"'{outer.Name}' must be partial, so that the {added} of '{name}' can be added to it.";
            }
        }

        return null;
    }

    /// <summary>The name of the class generated beside a type.</summary>
    public static string BesideName(INamedTypeSymbol type) => type.Name + RuntimeNames.BesideSuffix;

    /// <summary>Why no class can be generated beside a type of this assembly, or null if it can.</summary>
    /// <param name="type">The type.</param>
    /// <param name="done">What the type would be, such as "given to scripts".</param>
    /// <param name="cancel">Cancels.</param>
    public static string? WhyNotBeside(INamedTypeSymbol type, string done, CancellationToken cancel)
    {
        if (type.IsFileLocal)
        {
            return $"'{type.Name}' is local to its file, where generated code can't reach it.";
        }

        if (IsObsoleteError(type))
        {
            return $"'{type.Name}' can't be {done}: using it is an error, as it is obsolete.";
        }

        if (WhyNotNest(type.ContainingType, type.Name, "class for scripts", done, cancel) is { } reason)
        {
            return reason;
        }

        var name = BesideName(type);
        var isTaken = type.ContainingType is { } outer
            ? outer.Name == name || !outer.GetMembers(name).IsEmpty
            : type.ContainingNamespace.GetMembers(name).Any(m => m is INamespaceSymbol or INamedTypeSymbol { Arity: 0 });
        return !isTaken
            ? null
            : $"'{type.Name}' can't be {done}: there is a '{name}' already, which is the name of the class generated for it.";
    }

    /// <summary>Why nothing with these names can be added to a type, or null if it can.</summary>
    public static string? WhyNotNamed(INamedTypeSymbol type, params string[] added) =>
        added.FirstOrDefault(n => type.Name == n || !type.GetMembers(n).IsEmpty) is { } taken
            ? $"'{type.Name}' can't use the name '{taken}', which a generated member has."
            : null;

    /// <summary>Why functions, whose names are numbered, can't be added to a type, or null if they can.</summary>
    public static string? WhyNotNumbered(INamedTypeSymbol type) =>
        type.GetMembers().Select(m => m.Name).Prepend(type.Name).FirstOrDefault(IsNumbered) is { } taken
            ? $"'{type.Name}' can't use the name '{taken}', which a generated member can have."
            : null;

    private static bool IsNumbered(string name) =>
        name.StartsWith("Lua", StringComparison.Ordinal) && name[name.Length - 1] is >= '0' and <= '9'
        && name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9') is "LuaFunction" or "LuaMethod" or "LuaStaticMethod" or "LuaMetamethod" or "LuaHandler";

    public static bool IsConstructor(ISymbol member) => member is IMethodSymbol { MethodKind: MethodKind.Constructor };

    public static bool IsRequiredMember(ISymbol symbol) => symbol is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true };

    /// <summary>The members, its own first and then inherited ones, that C# wants set in every new object of a type.</summary>
    public static IEnumerable<ISymbol> RequiredMembers(INamedTypeSymbol type) =>
        Bases(type).Prepend(type).SelectMany(t => t.GetMembers()).Where(IsRequiredMember);

    /// <summary>
    /// A static abstract member of an interface that neither it nor its bases implement, or null. C# allows no such interface
    /// as a type argument.
    /// </summary>
    public static ISymbol? UnimplementedStatic(ITypeSymbol type) => type.TypeKind != TypeKind.Interface
        ? null
        : type.AllInterfaces.Prepend(type).SelectMany(t => t.GetMembers()).OfType<IMethodSymbol>() // an accessor, for a property
            .Where(m => m is { IsStatic: true, IsAbstract: true, ExplicitInterfaceImplementations.IsEmpty: true })
            .Where(m => type.FindImplementationForInterfaceMember(m) is not { IsAbstract: false })
            .Select(m => m.AssociatedSymbol ?? m)
            .FirstOrDefault();

    /// <summary>Whether a constructor says that it sets the required members, so that who calls it needn't.</summary>
    public static bool SetsRequiredMembers(IMethodSymbol constructor) =>
        constructor.GetAttributes().Any(a => a.AttributeClass?.Name == "SetsRequiredMembersAttribute");

    /// <summary>Whether a type marked twice, on two parts of it, is being read for the second mark: the compiler's error.</summary>
    public static bool IsSecondMark(INamedTypeSymbol type, string name, AttributeData attribute) =>
        Attribute(type, name)?.ApplicationSyntaxReference is { } first
        && (first.SyntaxTree != attribute.ApplicationSyntaxReference?.SyntaxTree || first.Span != attribute.ApplicationSyntaxReference.Span);

    public static string NamespaceOf(INamedTypeSymbol type) => type.ContainingNamespace.IsGlobalNamespace
        ? ""
        : type.ContainingNamespace.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat.WithGlobalNamespaceStyle(SymbolDisplayGlobalNamespaceStyle.Omitted));

    /// <summary>The declarations a type is nested in, from the outside in.</summary>
    public static EquatableArray<string> ContainersOf(INamedTypeSymbol type)
    {
        var containers = new List<string>();
        for (var outer = type.ContainingType; outer is not null; outer = outer.ContainingType)
        {
            containers.Insert(0, Declaration(outer));
        }

        return containers.ToEquatable();
    }

    /// <summary>A type's declaration, such as <c>partial class Player</c>.</summary>
    public static string Declaration(INamedTypeSymbol type)
    {
        var keyword = type.TypeKind switch
        {
            TypeKind.Interface => "interface",
            TypeKind.Struct => type.IsRecord ? "record struct" : "struct",
            _ => type.IsRecord ? "record" : "class",
        };
        return $"partial {keyword} {Escape(type.Name)}";
    }

    /// <summary>
    /// A property's accessor, which an override that declares only the other one inherits. Null for one narrower than its
    /// property: it isn't for users of the class, and so not for scripts.
    /// </summary>
    public static IMethodSymbol? Accessor(IPropertySymbol property, Func<IPropertySymbol, IMethodSymbol?> accessor)
    {
        for (var current = property; current is not null; current = current.OverriddenProperty)
        {
            if (accessor(current) is { } found)
            {
                return found.DeclaredAccessibility == current.DeclaredAccessibility ? found : null;
            }
        }

        return null;
    }

    /// <summary>A type's base classes, the nearest first, without <see cref="object"/> and <see cref="ValueType"/>.</summary>
    public static IEnumerable<INamedTypeSymbol> Bases(ITypeSymbol type)
    {
        for (var current = type.BaseType; current is { SpecialType: not (SpecialType.System_Object or SpecialType.System_ValueType) }; current = current.BaseType)
        {
            yield return current;
        }
    }

    /// <summary>Whether to use it is an error, which no pragma can suppress.</summary>
    public static bool IsObsoleteError(ISymbol symbol) => symbol.GetAttributes().Any(a =>
        a.AttributeClass is { } type && IsSystemType(type, "ObsoleteAttribute") && Argument(a, 1) is true);

    public static bool IsRuntimeType(ITypeSymbol type, string name) => IsTypeIn(RuntimeNames.Namespace, type, name);

    /// <summary>Whether a method's parameters are an engine and a table, as those of some generated members are.</summary>
    public static bool TakesEngineAndTable(IMethodSymbol method) =>
        method.Parameters.Length == 2 && IsRuntimeType(method.Parameters[0].Type, RuntimeNames.EngineType)
        && IsRuntimeType(method.Parameters[1].Type, RuntimeNames.TableType);

    public static bool IsSystemType(ITypeSymbol type, string name) => IsTypeIn("System", type, name);

    /// <summary>Whether a type is a <c>Task</c> or <c>ValueTask</c>, with a result or without.</summary>
    public static bool IsTask(ITypeSymbol type) =>
        type is INamedTypeSymbol { Name: "Task" or "ValueTask", Arity: 0 or 1, ContainingType: null, ContainingNamespace: { Name: "Tasks", ContainingNamespace: { Name: "Threading", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } } } };

    /// <summary>What a method gives in the end: its result, or for a task what that gives. Null if it is nothing.</summary>
    public static ITypeSymbol? Returned(IMethodSymbol method) => method.ReturnsVoid ? null
        : IsTask(method.ReturnType) ? ((INamedTypeSymbol)method.ReturnType).TypeArguments.FirstOrDefault()
        : method.ReturnType;

    private static bool IsTypeIn(string @namespace, ITypeSymbol type, string name) =>
        type.Name == name && type.ContainingType is null
        && type.ContainingNamespace is { ContainingNamespace.IsGlobalNamespace: true } within && within.Name == @namespace;

    public static AttributeData? Attribute(ISymbol symbol, string name) => symbol.GetAttributes().FirstOrDefault(a => Is(a, name));

    // The name is a full one, whose namespace is the runtime's.
    public static bool Is(AttributeData attribute, string name) =>
        attribute.AttributeClass is { } type && name.EndsWith(type.Name, StringComparison.Ordinal)
        && name.Length == RuntimeNames.Namespace.Length + 1 + type.Name.Length && IsRuntimeType(type, type.Name);

    /// <summary>An argument's value. Null too for one the compiler refuses.</summary>
    public static object? Argument(AttributeData attribute, int index) =>
        index < attribute.ConstructorArguments.Length && attribute.ConstructorArguments[index] is { Kind: not TypedConstantKind.Array } argument
            ? argument.Value
            : null;

    public static object? Named(AttributeData attribute, string name) => attribute.NamedArguments.FirstOrDefault(a => a.Key == name).Value.Value;

    /// <summary>The types a named argument lists, or null if it isn't given.</summary>
    public static ITypeSymbol?[]? NamedTypes(AttributeData attribute, string name) =>
        Types(attribute.NamedArguments.FirstOrDefault(a => a.Key == name).Value);

    /// <summary>The types an argument lists, or null if it is missing or no list.</summary>
    public static ITypeSymbol?[]? Types(TypedConstant list) =>
        list is { Kind: TypedConstantKind.Array, IsNull: false } ? list.Values.Select(v => v.Value as ITypeSymbol).ToArray() : null;

    public static NamingPolicy NamingOf(IAssemblySymbol assembly) =>
        Attribute(assembly, RuntimeNames.NamingAttribute) is { } attribute && Argument(attribute, 0) is int naming ? (NamingPolicy)naming : NamingPolicy.SnakeCase;

    /// <summary>The name an attribute gives, or the member's by the policy.</summary>
    public static string LuaName(AttributeData? attribute, int index, string member, NamingPolicy naming) =>
        attribute is not null && Argument(attribute, index) is string { Length: > 0 } name ? name : Naming.Apply(naming, member);

    public static string FullName(ITypeSymbol type) =>
        type.WithNullableAnnotation(NullableAnnotation.None).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    /// <summary>A type in a declaration that has to repeat the host's: with its nullable marks and the names of tuples.</summary>
    public static string AsWritten(ITypeSymbol type) => type.ToDisplayString(TypeAsWritten);

    /// <summary>Whether a type is one the compiler doesn't find, or is made of one.</summary>
    public static bool IsMissing(ITypeSymbol type) => type switch
    {
        IErrorTypeSymbol => true,
        IArrayTypeSymbol array => IsMissing(array.ElementType),
        INamedTypeSymbol named => named.TypeArguments.Any(IsMissing),
        _ => false,
    };

    public static string Display(ISymbol symbol) => symbol.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat);

    /// <summary>A constant as C#, but for its type: an enum is a number. Null for what no constant is.</summary>
    public static string? Constant(object value) => value switch
    {
        string s => SymbolDisplay.FormatLiteral(s, quote: true),
        char c => SymbolDisplay.FormatLiteral(c, quote: true),
        bool b => b ? "true" : "false",
        double.NaN => "double.NaN",
        float.NaN => "float.NaN",
        double.PositiveInfinity => "double.PositiveInfinity",
        double.NegativeInfinity => "double.NegativeInfinity",
        float.PositiveInfinity => "float.PositiveInfinity",
        float.NegativeInfinity => "float.NegativeInfinity",
        double d => d.ToString("R", CultureInfo.InvariantCulture) + "D",
        float f => f.ToString("R", CultureInfo.InvariantCulture) + "F",
        decimal m => m.ToString(CultureInfo.InvariantCulture) + "M",
        DateTime t => $"new global::System.DateTime({t.Ticks.ToString(CultureInfo.InvariantCulture)}L)", // by an attribute
        IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
        _ => null,
    };

    public static string Escape(string name) =>
        SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None || SyntaxFacts.GetContextualKeywordKind(name) != SyntaxKind.None ? "@" + name : name;
}
