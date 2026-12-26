using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Looah.Generators.Symbols;

namespace Looah.Generators;

/// <summary>Reads a <c>[LuaContract]</c> interface into a <see cref="ContractModel"/>.</summary>
internal static class ContractReader
{
    public static ReadResult Read(GeneratorAttributeSyntaxContext context, CancellationToken cancel)
    {
        var type = (INamedTypeSymbol)context.TargetSymbol;
        if (type.TypeKind != TypeKind.Interface || IsSecondMark(type, RuntimeNames.ContractAttribute, context.Attributes[0]) || HasMissing(type))
        {
            return ReadResult.Nothing; // the compiler's error
        }

        var compilation = context.SemanticModel.Compilation;
        var place = SourcePlace.Of(type, SourcePlace.Of(context.TargetNode.GetLocation()));
        if (WhyNot(type, compilation, cancel) is { } reason)
        {
            return ReadResult.Refused(Diagnostics.Contract, place, reason);
        }

        var problems = new List<Problem>();
        var naming = NamingOf(compilation.Assembly);
        var all = MembersOf(type).ToList();
        var members = new List<ContractMember>();
        foreach (var member in all.Where(m => IsOpen(m) && IsUsable(m, type, compilation)))
        {
            cancel.ThrowIfCancellationRequested();
            var memberPlace = SourcePlace.Of(member, place);
            var isOptional = HasBody(member, all);
            if (Attribute(member, RuntimeNames.IgnoreAttribute) is not null)
            {
                if (isOptional)
                {
                    continue; // its body always runs
                }

                problems.Add(new(Diagnostics.Member, memberPlace, $"'{Display(member)}' can't be left out of the contract: it has no body in the interface to run instead."));
            }

            var found = new List<Problem>();
            var why = WhyNot(member, type, compilation);
            if (why is not null)
            {
                found.Add(new(Diagnostics.Member, memberPlace, $"'{Display(member)}' can't be in a contract: {why}{(isOptional ? " Leave it to its body with [LuaIgnore]." : "")}"));
            }

            // The host can't mark another assembly's.
            var isLeftOutIfOdd = isOptional && !SymbolEqualityComparer.Default.Equals(member.ContainingAssembly, compilation.Assembly);
            var model = why is null ? ReadMember(member, new ConversionReader(compilation, found), naming, memberPlace) : null;
            if (model is null && isLeftOutIfOdd)
            {
                continue;
            }

            problems.AddRange(found);
            members.Add((model ?? Model(member, "", ContractForm.Other, default, null, memberPlace)) with { IsOptional = isOptional, IsLeftOutIfOdd = isLeftOutIfOdd });
        }

        var name = Escape(BesideName(type));
        return new(
            new ContractModel(
                NamespaceOf(type), ContainersOf(type), $"{SyntaxFacts.GetText(type.DeclaredAccessibility)} sealed class {name}", FullName(type), name,
                type.Name, Named(context.Attributes[0], RuntimeNames.PassSelf) is not false, members.ToEquatable(), IsRefused: false),
            null, default, problems.ToEquatable());
    }

    /// <summary>Whether a marked interface gets no class. Its own error says so.</summary>
    public static bool IsRefused(INamedTypeSymbol marked, Compilation compilation) =>
        SymbolEqualityComparer.Default.Equals(marked.ContainingAssembly, compilation.Assembly)
        && (HasMissing(marked) || WhyNot(marked, compilation, default) is not null);

    private static string? WhyNot(INamedTypeSymbol type, Compilation compilation, CancellationToken cancel)
    {
        if (type.IsGenericType)
        {
            return $"'{type.Name}' can't be a contract: it is generic.";
        }

        if (WhyNotBeside(type, "a contract", cancel) is { } reason)
        {
            return reason;
        }

        if (UnimplementedStatic(type) is { } missing)
        {
            return $"'{type.Name}' can't be a contract: '{Display(missing)}' is static and abstract, and a table has nothing for it.";
        }

        // Another assembly's internal member, a protected one, or one that is an error to use.
        var all = MembersOf(type).ToList();
        return all.FirstOrDefault(m => IsOpen(m) && !IsUsable(m, type, compilation) &&!HasBody(m, all)) is { } hidden
            ? $"'{type.Name}' can't be a contract: generated code can't use '{Display(hidden)}', which has no body."
            : null;
    }

    private static string? WhyNot(ISymbol member, INamedTypeSymbol contract, Compilation compilation) => member switch
    {
        IEventSymbol => "it is an event, and a table has no way to raise one.",
        IPropertySymbol { IsIndexer: true } => "it is an indexer.",
        IPropertySymbol { RefKind: not RefKind.None } or IMethodSymbol { RefKind: not RefKind.None } => "it returns a reference.",
        IPropertySymbol { SetMethod.IsInitOnly: true } => "'init' can't change the table later. Make it 'set', or leave it out.",
        IPropertySymbol property when AccessorsOf(property).Any(a => !IsUsable(a, contract, compilation)) => "one of its accessors isn't for all who can use it.",
        IMethodSymbol { IsGenericMethod: true } => "it is generic.",
        IMethodSymbol method when method.Parameters.FirstOrDefault(p => p.RefKind is not (RefKind.None or RefKind.In)) is { } odd =>
            $"a function can't assign to its parameter '{odd.Name}'.",
        _ => TypesOf(member).Any(ConversionReader.IsOnStack) ? "it has a span or a pointer, which a function can't take or return." : null,
    };

    // The interface's own members first, with those that implement a base's.
    private static IEnumerable<ISymbol> MembersOf(INamedTypeSymbol type) => type.AllInterfaces.Prepend(type).SelectMany(t => t.GetMembers())
        .Where(m => m is IPropertySymbol or IEventSymbol or IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation });

    private static bool HasMissing(INamedTypeSymbol type) => MembersOf(type).Any(m => TypesOf(m).Any(IsMissing));

    // Whether a class can implement it.
    private static bool IsOpen(ISymbol member) => !member.IsStatic && (member.IsAbstract || member.IsVirtual) && !Implemented(member).Any();

    // Whether the class beside the contract can use a member. It isn't an heir, so a protected one is out of its reach.
    private static bool IsUsable(ISymbol member, INamedTypeSymbol contract, Compilation compilation) =>
        member.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal
        && compilation.IsSymbolAccessibleWithin(member, contract) && !IsObsoleteError(member);

    private static IEnumerable<ISymbol> Implemented(ISymbol member) => member switch
    {
        IMethodSymbol method => method.ExplicitInterfaceImplementations,
        IPropertySymbol property => property.ExplicitInterfaceImplementations,
        IEventSymbol @event => @event.ExplicitInterfaceImplementations,
        _ => Enumerable.Empty<ISymbol>(),
    };

    // Whether something runs if a class doesn't implement a member: its own body, or that of an interface between it and the
    // contract, which can also take the body away. The one whose interface extends all the others' counts.
    private static bool HasBody(ISymbol member, List<ISymbol> all)
    {
        var bodies = all.Where(m => Implemented(m).Contains(member, SymbolEqualityComparer.Default)).Append(member).ToList();
        return bodies.FirstOrDefault(b => bodies.All(other =>
            ReferenceEquals(other, b) || b.ContainingType.AllInterfaces.Contains(other.ContainingType, SymbolEqualityComparer.Default))) is { IsAbstract: false };
    }

    // Those that a class can implement: a private one has its body.
    private static IEnumerable<IMethodSymbol> AccessorsOf(IPropertySymbol property) =>
        new[] { property.GetMethod, property.SetMethod }.OfType<IMethodSymbol>().Where(a => a.DeclaredAccessibility != Accessibility.Private);

    private static IEnumerable<ITypeSymbol> TypesOf(ISymbol member) => member switch
    {
        IMethodSymbol method => method.Parameters.Select(p => p.Type).Append(method.ReturnType),
        IPropertySymbol property => property.Parameters.Select(p => p.Type).Append(property.Type),
        _ => new[] { ((IEventSymbol)member).Type },
    };

    // Null if a type of it can't be converted. All of them are tried, so that each is reported.
    private static ContractMember? ReadMember(ISymbol member, ConversionReader conversions, NamingPolicy naming, SourcePlace place)
    {
        var name = LuaName(Attribute(member, RuntimeNames.MemberAttribute), 0, member.Name, naming);
        if (member is IPropertySymbol property)
        {
            return conversions.Read(property.Type, property.GetAttributes(), place) is { } value
                ? Model(member, name, ContractForm.Property, default, value, place)
                : null;
        }

        var method = (IMethodSymbol)member;
        var parameters = method.Parameters.Select(p => conversions.Read(p.Type, p.GetAttributes(), place)).ToList();
        var result = method.ReturnsVoid ? null : conversions.Read(method.ReturnType, method.GetReturnTypeAttributes(), place);
        return parameters.Contains(null) || (result is null && !method.ReturnsVoid)
            ? null
            : Model(member, name, ContractForm.Method, parameters.Select(p => p!).ToEquatable(), result, place);
    }

    private static ContractMember Model(
        ISymbol member, string name, ContractForm form, EquatableArray<Conversion> parameters, Conversion? result, SourcePlace place)
    {
        var owner = FullName(member.ContainingType);
        var own = Escape(member.Name);
        var (declaration, accessors) = member switch
        {
            IMethodSymbol method => (
                $"{Reference(method.RefKind)}{AsWritten(method.ReturnType)} {owner}.{own}{TypeParameters(method)}({Parameters(method.Parameters)}){Constraints(method)}",
                Enumerable.Empty<string>()),
            IPropertySymbol property => (
                $"{Reference(property.RefKind)}{AsWritten(property.Type)} {owner}.{(property.IsIndexer ? $"this[{Parameters(property.Parameters)}]" : own)}",
                AccessorsOf(property).Select(a => a.MethodKind == MethodKind.PropertyGet ? "get" : a.IsInitOnly ? "init" : "set")),
            _ => ($"event {AsWritten(((IEventSymbol)member).Type)} {owner}.{own}", new[] { "add", "remove" }),
        };
        return new(name, Display(member), form, declaration, owner, own, accessors.ToEquatable(), parameters, result, IsOptional: false, IsLeftOutIfOdd: false, place);
    }

    private static string TypeParameters(IMethodSymbol method) =>
        method.IsGenericMethod ? $"<{string.Join(", ", method.TypeParameters.Select(p => Escape(p.Name)))}>" : "";

    // Inherited, but 'T?' can't be written without these.
    private static string Constraints(IMethodSymbol method) => string.Concat(method.TypeParameters.Select(p =>
        $" where {Escape(p.Name)} : {(p.IsReferenceType ? "class" : p.IsValueType ? "struct" : "default")}"));

    private static string Parameters(IEnumerable<IParameterSymbol> parameters) => string.Join(", ", parameters.Select((p, i) =>
        $"{(p.ScopedKind == ScopedKind.None ? "" : "scoped ")}{(p.RefKind == RefKind.In ? "in " : Reference(p.RefKind))}{AsWritten(p.Type)} a{CodeWriter.Number(i)}"));

    // For a parameter 'in' is another kind, which is this one's value for a result.
    private static string Reference(RefKind kind) => kind switch
    {
        RefKind.None => "",
        RefKind.Ref => "ref ",
        RefKind.Out => "out ",
        _ => "ref readonly ",
    };
}
