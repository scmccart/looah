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

        // If the table can leave a member out, generated code calls all of them, not only the script.
        var forwards = all.Any(m => IsOpen(m) && IsUsable(m, type, compilation) && HasBody(m, all) && Mark(m, all, RuntimeNames.IgnoreAttribute) is null);
        var members = new List<ContractMember>();
        foreach (var member in all.Where(m => IsOpen(m) && IsUsable(m, type, compilation)))
        {
            cancel.ThrowIfCancellationRequested();
            var memberPlace = SourcePlace.Of(member, place);
            var isOptional = HasBody(member, all);
            if (Mark(member, all, RuntimeNames.IgnoreAttribute) is not null)
            {
                if (isOptional)
                {
                    continue; // its body always runs
                }

                problems.Add(new(Diagnostics.Member, memberPlace, $"'{Display(member)}' can't be left out of the contract: it has no body in the interface to run instead."));
            }

            var found = new List<Problem>();
            var mark = Mark(member, all, RuntimeNames.MemberAttribute);
            var isHosts = mark?.ApplicationSyntaxReference is { } written && compilation.ContainsSyntaxTree(written.SyntaxTree); // else another assembly's
            if (isHosts && Named(mark!, RuntimeNames.ReadOnly) is true)
            {
                found.Add(new(Diagnostics.Member, memberPlace, $"'{Display(member)}': ReadOnly is for what scripts use, and a contract is for the host. Leave it out."));
            }

            var why = WhyNot(member, type, compilation) ?? (forwards && Preferred(member) is { } preferred
                ? $"a call of it is one of '{Display(preferred)}' to C#, which has a higher [OverloadResolutionPriority]."
                : null);
            if (why is not null)
            {
                found.Add(new(Diagnostics.Member, memberPlace, $"'{Display(member)}' can't be in a contract: {why}{(isOptional ? " Leave it to its body with [LuaIgnore]." : "")}"));
            }

            // The host can't mark another assembly's.
            var isLeftOutIfOdd = isOptional && !SymbolEqualityComparer.Default.Equals(member.ContainingAssembly, compilation.Assembly);
            var model = why is null ? ReadMember(member, LuaName(mark, 0, member.Name, naming), new ConversionReader(compilation, found), memberPlace) : null;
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

        // Another assembly's internal member or accessor, a protected member, or one that is an error to use.
        var all = MembersOf(type).ToList();
        if (all.FirstOrDefault(m => IsOpen(m) && !HasBody(m, all) && !(IsUsable(m, type, compilation) && HasReachableAccessors(m, type, compilation))) is { } hidden)
        {
            return $"'{type.Name}' can't be a contract: generated code can't use '{Display(hidden)}', which has no body.";
        }

        // As in 'P<int>', if 'P<T>' has 'M(T)' and 'M(int)'.
        return all.Where(IsOpen).GroupBy(m => m, SameInCode.Instance).FirstOrDefault(g => g.Skip(1).Any()) is { } same
            ? $"'{type.Name}' can't be a contract: '{FullDisplay(same.Key)}' is more than one member, which generated code can't tell apart."
            : null;
    }

    // Whether a class can implement all of a property's accessors. It can a protected one, but not another assembly's internal one.
    private static bool HasReachableAccessors(ISymbol member, INamedTypeSymbol contract, Compilation compilation) =>
        member is not IPropertySymbol property || AccessorsOf(property).All(a => compilation.IsSymbolAccessibleWithin(a, contract));

    private static string FullDisplay(ISymbol member) => member.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);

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

    // The interface's own members first, with those that implement a base's. A base is listed twice if only the nullable marks of
    // its type arguments differ.
    private static IEnumerable<ISymbol> MembersOf(INamedTypeSymbol type) => type.AllInterfaces.Prepend(type)
        .Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default).SelectMany(t => t.GetMembers())
        .Where(m => m is IPropertySymbol or IEventSymbol
            or IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation or MethodKind.UserDefinedOperator });

    private static bool HasMissing(INamedTypeSymbol type) => MembersOf(type).Any(m => TypesOf(m).Any(IsMissing));

    // Whether a class can implement it.
    private static bool IsOpen(ISymbol member) => !member.IsStatic && (member.IsAbstract || member.IsVirtual) && !Implemented(member).Any();

    // Whether the class beside the contract can use a member. It isn't an heir, so a protected one is out of its reach. An
    // operator has no call that names it.
    private static bool IsUsable(ISymbol member, INamedTypeSymbol contract, Compilation compilation) =>
        (member.DeclaredAccessibility == Accessibility.Public
            || (member.DeclaredAccessibility is Accessibility.Internal or Accessibility.ProtectedOrInternal
                && (SymbolEqualityComparer.Default.Equals(member.ContainingAssembly, compilation.Assembly) || member.ContainingAssembly.GivesAccessTo(compilation.Assembly))))
        && compilation.IsSymbolAccessibleWithin(member, contract) && !IsObsoleteError(member)
        && member is not (IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator } or IMethodSymbol { IsVararg: true });

    // The overload that C# calls instead of a method, if the arguments suit both.
    private static ISymbol? Preferred(ISymbol member) => member is not IMethodSymbol ? null
        : member.ContainingType.GetMembers(member.Name).FirstOrDefault(m => PriorityOf(m) > PriorityOf(member));

    private static int PriorityOf(ISymbol member) => member.GetAttributes()
        .FirstOrDefault(a => a.AttributeClass is { Name: "OverloadResolutionPriorityAttribute" }) is { } attribute && Argument(attribute, 0) is int priority ? priority : 0;

    private static IEnumerable<ISymbol> Implemented(ISymbol member) => member switch
    {
        IMethodSymbol method => method.ExplicitInterfaceImplementations,
        IPropertySymbol property => property.ExplicitInterfaceImplementations,
        IEventSymbol @event => @event.ExplicitInterfaceImplementations,
        _ => Enumerable.Empty<ISymbol>(),
    };

    // Whether something runs if a class doesn't implement a member.
    private static bool HasBody(ISymbol member, List<ISymbol> all) => LastOf(member, all) is { IsAbstract: false };

    // A member, or what an interface between it and the contract has for it: a body, or none again. The one whose interface
    // extends all the others' counts. Null if there is no such one.
    private static ISymbol? LastOf(ISymbol member, List<ISymbol> all)
    {
        var bodies = all.Where(m => Implemented(m).Contains(member, SymbolEqualityComparer.Default)).Append(member).ToList();
        return bodies.FirstOrDefault(b => bodies.All(other =>
            ReferenceEquals(other, b) || b.ContainingType.AllInterfaces.Contains(other.ContainingType, SymbolEqualityComparer.Default)));
    }

    // An attribute of a member, or the one that such an interface gives it: the host can't mark another assembly's member.
    private static AttributeData? Mark(ISymbol member, List<ISymbol> all, string name) =>
        (LastOf(member, all) is { } last ? Attribute(last, name) : null) ?? Attribute(member, name);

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
    private static ContractMember? ReadMember(ISymbol member, string name, ConversionReader conversions, SourcePlace place)
    {
        if (member is IPropertySymbol property)
        {
            return conversions.Read(property.Type, property.GetAttributes(), place) is { } value
                ? Model(member, name, ContractForm.Property, default, value, place)
                : null;
        }

        var method = (IMethodSymbol)member;
        var parameters = method.Parameters.Select(p => conversions.Read(p.Type, p.GetAttributes(), place)).ToList();
        var returned = Returned(method);
        var result = returned is null ? null : conversions.Read(returned, method.GetReturnTypeAttributes(), place);
        return parameters.Contains(null) || (result is null && returned is not null)
            ? null
            : Model(member, name, ContractForm.Method, parameters.Select(p => p!).ToEquatable(), result, place) with
            {
                Task = IsTask(method.ReturnType) ? method.ReturnType.Name : null,
            };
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

        // 'in' is written, as without it C# prefers an overload that takes the value.
        var arguments = member is IMethodSymbol { Parameters: var passed }
            ? string.Join(", ", passed.Select((p, i) => (p.RefKind == RefKind.In ? "in a" : "a") + CodeWriter.Number(i)))
            : "";
        return new(
            name, Display(member), form, (TypesOf(member).Any(HasPointer) ? "unsafe " : "") + declaration, owner, own, accessors.ToEquatable(),
            parameters, arguments, result, IsOptional: false, IsLeftOutIfOdd: false, place);
    }

    private static bool HasPointer(ITypeSymbol type) => type switch
    {
        IPointerTypeSymbol or IFunctionPointerTypeSymbol => true,
        IArrayTypeSymbol array => HasPointer(array.ElementType),
        INamedTypeSymbol named => named.TypeArguments.Any(HasPointer),
        _ => false,
    };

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

    // Whether an explicit implementation of one member would be one of the other too.
    private sealed class SameInCode : IEqualityComparer<ISymbol>
    {
        public static readonly SameInCode Instance = new();

        public bool Equals(ISymbol x, ISymbol y) =>
            x.Name == y.Name && x.Kind == y.Kind && SymbolEqualityComparer.Default.Equals(x.ContainingType, y.ContainingType)
            && (x as IMethodSymbol)?.Arity == (y as IMethodSymbol)?.Arity
            && ParametersOf(x).Select(p => p.RefKind).SequenceEqual(ParametersOf(y).Select(p => p.RefKind))
            && ParametersOf(x).Select(p => p.Type).SequenceEqual<ITypeSymbol>(ParametersOf(y).Select(p => p.Type), SymbolEqualityComparer.Default);

        public int GetHashCode(ISymbol member) => System.StringComparer.Ordinal.GetHashCode(member.Name);

        private static IEnumerable<IParameterSymbol> ParametersOf(ISymbol member) => member switch
        {
            IMethodSymbol method => method.Parameters,
            IPropertySymbol property => property.Parameters,
            _ => Enumerable.Empty<IParameterSymbol>(),
        };
    }
}
