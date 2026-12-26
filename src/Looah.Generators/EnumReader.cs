using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Looah.Generators.Symbols;

namespace Looah.Generators;

/// <summary>Reads a <c>[LuaEnum]</c> into an <see cref="EnumModel"/>.</summary>
internal static class EnumReader
{
    public static ReadResult Read(GeneratorAttributeSyntaxContext context, CancellationToken cancel)
    {
        var type = (INamedTypeSymbol)context.TargetSymbol;
        var place = SourcePlace.Of(type, SourcePlace.Of(context.TargetNode.GetLocation()));
        if (WhyNot(type, cancel) is { } reason)
        {
            return ReadResult.Refused(Diagnostics.Enum, place, reason);
        }

        var naming = NamingOf(type.ContainingAssembly);
        var problems = new List<Problem>();
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var values = new List<EnumValue>();
        foreach (var field in type.GetMembers().OfType<IFieldSymbol>())
        {
            cancel.ThrowIfCancellationRequested();
            if (Attribute(field, RuntimeNames.IgnoreAttribute) is not null || field.ConstantValue is not { } value || Constant(value) is not { } number)
            {
                continue; // left out, or the compiler's error
            }

            var name = LuaName(Attribute(field, RuntimeNames.MemberAttribute), 0, field.Name, naming);
            if (names.TryGetValue(name, out var first))
            {
                problems.Add(new(Diagnostics.NameClash, SourcePlace.Of(field, place), $"'{first}' and '{Display(field)}' are both '{name}' to scripts. Give one another name."));
                continue;
            }

            names.Add(name, Display(field));
            values.Add(new(name, number));
        }

        var declaration = $"{SyntaxFacts.GetText(type.DeclaredAccessibility)} static class {ClassName(type)}";
        return new(
            new EnumModel(NamespaceOf(type), ContainersOf(type), declaration, FullName(type), values.ToEquatable()),
            null, default, problems.ToEquatable());
    }

    private static string ClassName(INamedTypeSymbol type) => type.Name + RuntimeNames.EnumSuffix;

    private static string? WhyNot(INamedTypeSymbol type, CancellationToken cancel)
    {
        if (type.IsFileLocal)
        {
            return $"'{type.Name}' is local to its file, where generated code can't reach it.";
        }

        if (WhyNotNest(type.ContainingType, type.Name, "class for scripts", "given to scripts", cancel) is { } reason)
        {
            return reason;
        }

        var name = ClassName(type);
        var beside = type.ContainingType is { } outer ? outer.GetMembers(name) : type.ContainingNamespace.GetTypeMembers(name, 0).CastArray<ISymbol>();
        return beside.IsEmpty && type.ContainingType?.Name != name
            ? null
            : $"'{type.Name}' can't be given to scripts: there is a '{name}' already, which is the name of the class generated for it.";
    }
}
