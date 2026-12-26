using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Looah.Generators.Symbols;

namespace Looah.Generators;

/// <summary>Reads a <c>[LuaTable]</c> type into a <see cref="ShapeModel"/>.</summary>
internal sealed class ShapeReader
{
    private readonly Compilation _compilation;
    private readonly INamedTypeSymbol _type;
    private readonly SourcePlace _place;
    private readonly NamingPolicy _naming;
    private readonly ConversionReader _conversions;
    private readonly List<Problem> _problems = new();
    private readonly List<ShapeMember> _members = new();
    private bool _refusedElsewhere;   // a member's type is refused, which has an error of its own

    private ShapeReader(Compilation compilation, INamedTypeSymbol type, SourcePlace place)
    {
        _compilation = compilation;
        _type = type;
        _place = place;
        _naming = NamingOf(compilation.Assembly);
        _conversions = new(compilation, _problems);
    }

    public static ReadResult Read(GeneratorAttributeSyntaxContext context, CancellationToken cancel)
    {
        var type = (INamedTypeSymbol)context.TargetSymbol;
        var place = SourcePlace.Of(((TypeDeclarationSyntax)context.TargetNode).Identifier.GetLocation());
        var attribute = context.Attributes[0];
        if (IsSecondMark(type, RuntimeNames.TableAttribute, attribute))
        {
            return new(null, null, default, default);
        }

        return WhyNot(type, cancel) is { } reason
            ? new(null, null, default, new[] { new Problem(Diagnostics.Table, place, reason) }.ToEquatable())
            : new ShapeReader(context.SemanticModel.Compilation, type, place).Read(attribute, cancel);
    }

    /// <summary>Whether a marked type gets no conversion. Its own error says so.</summary>
    public static bool IsRefused(INamedTypeSymbol marked, Compilation compilation) =>
        SymbolEqualityComparer.Default.Equals(marked.ContainingAssembly, compilation.Assembly) && WhyNot(marked.OriginalDefinition, default) is not null;

    private static string? WhyNot(INamedTypeSymbol type, CancellationToken cancel) =>
        WhyNotExtend(type, "conversion", "converted", cancel)
        ?? (type.IsAbstract ? $"'{type.Name}' is abstract, so no object of it can be made from a table."
            : type.IsRefLikeType ? $"'{type.Name}' is a ref struct, which can't be converted."
            : Attribute(type, RuntimeNames.ObjectAttribute) is not null || Attribute(type, RuntimeNames.BindingAttribute) is not null
                ? $"'{type.Name}' can't be both a [LuaTable], which is copied, and an object."
            : type.Name == RuntimeNames.NestedShape || !type.GetMembers(RuntimeNames.NestedShape).IsEmpty
                ? $"'{type.Name}' can't use the name '{RuntimeNames.NestedShape}', which the conversion has."
            : null);

    private ReadResult Read(AttributeData attribute, CancellationToken cancel)
    {
        var candidates = Candidates(cancel);
        var constructor = Constructor(candidates);
        var parameters = constructor?.Parameters ?? ImmutableArray<IParameterSymbol>.Empty;
        var matched = parameters.Select(p => Match(p, candidates)).ToList();
        var extra = Extra(candidates, matched);
        var indexes = new Dictionary<ISymbol, int>(SymbolEqualityComparer.Default);
        foreach (var candidate in candidates)
        {
            cancel.ThrowIfCancellationRequested();
            var parameter = matched.IndexOf(candidate);
            if (!ReferenceEquals(candidate, extra) && ReadMember(candidate, parameter < 0 ? null : parameters[parameter]) is { } member)
            {
                indexes.Add(candidate.Symbol, _members.Count);
                _members.Add(member);
            }
        }

        var arguments = new List<string>();
        for (var i = 0; i < parameters.Length; i++)
        {
            arguments.Add(matched[i] is { } candidate && indexes.TryGetValue(candidate.Symbol, out var index)
                ? Value(_members[index], index, parameters[i])
                : parameters[i].HasExplicitDefaultValue ? Literal(parameters[i]) : "default");
            if (matched[i] is null && !parameters[i].HasExplicitDefaultValue)
            {
                Report(Diagnostics.Table, SourcePlace.Of(parameters[i], _place),
                    $"'{_type.Name}' can't be made from a table: '{parameters[i].Name}' of its constructor has neither a public property or field of that name and type, nor a default.");
            }
        }

        var refuses = Named(attribute, RuntimeNames.UnknownKeys) is 1;
        if (refuses && extra is not null)
        {
            Report(Diagnostics.Member, extra.Place, $"'{Display(extra.Symbol)}' can't get the other keys: '{_type.Name}' refuses them.");
        }

        var hidesBase = Bases().Any(b => Attribute(b, RuntimeNames.TableAttribute) is not null && !IsRefused(b, _compilation));
        return new(
            new ShapeModel(
                NamespaceOf(_type), ContainersOf(_type), Declaration(_type), FullName(_type), _type.Name, hidesBase,
                _members.ToEquatable(), arguments.ToEquatable(), refuses, extra is null ? null : Escape(extra.Symbol.Name), _refusedElsewhere || _problems.Count > 0),
            null, default, _problems.ToEquatable());
    }

    /// <summary>A property or field that could be in the table.</summary>
    private sealed class Candidate
    {
        public Candidate(ISymbol symbol, ITypeSymbol type, SourcePlace place)
        {
            Symbol = symbol;
            Type = type;
            Place = place;
        }

        public ISymbol Symbol { get; }

        public ITypeSymbol Type { get; }

        public SourcePlace Place { get; }

        /// <summary>Whether <c>[LuaMember]</c> asks for it. If not, one that can't be both read and set is left out.</summary>
        public AttributeData? Mark => Of(RuntimeNames.MemberAttribute);

        public bool IsIgnored => Of(RuntimeNames.IgnoreAttribute) is not null;

        public bool IsExtra => Of(RuntimeNames.ExtraAttribute) is not null;

        public bool CanRead => Symbol is not IPropertySymbol property || Accessor(property, p => p.GetMethod) is not null;

        public bool IsRequired => Symbol is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true };

        /// <summary>Whether it can be set, if only in an object initializer.</summary>
        public bool CanInitialize => Symbol is IPropertySymbol property ? Accessor(property, p => p.SetMethod) is not null : !((IFieldSymbol)Symbol).IsReadOnly;

        public bool IsInitOnly => Symbol is IPropertySymbol property && Accessor(property, p => p.SetMethod) is { IsInitOnly: true };

        // An override has the marks of what it overrides, unless it has its own.
        private AttributeData? Of(string name)
        {
            for (var symbol = Symbol; symbol is not null; symbol = (symbol as IPropertySymbol)?.OverriddenProperty)
            {
                if (Attribute(symbol, name) is { } attribute)
                {
                    return attribute;
                }
            }

            return null;
        }
    }

    private IEnumerable<INamedTypeSymbol> Bases()
    {
        for (var type = _type.BaseType; type is { SpecialType: not (SpecialType.System_Object or SpecialType.System_ValueType) }; type = type.BaseType)
        {
            yield return type;
        }
    }

    // Base classes' first. A member that overrides or hides another takes its place.
    private List<Candidate> Candidates(CancellationToken cancel)
    {
        var found = new List<Candidate>();
        foreach (var type in Bases().Reverse().Append(_type))
        {
            cancel.ThrowIfCancellationRequested();
            foreach (var member in type.GetMembers())
            {
                var valueType = member switch
                {
                    { IsStatic: true } => null,
                    IPropertySymbol { IsIndexer: false, RefKind: RefKind.None, ExplicitInterfaceImplementations.IsEmpty: true } property => property.Type,
                    IFieldSymbol { AssociatedSymbol: null, RefKind: RefKind.None } field => field.Type,
                    _ => null,
                };
                var marked = Attribute(member, RuntimeNames.MemberAttribute) is not null || Attribute(member, RuntimeNames.ExtraAttribute) is not null;
                var place = SourcePlace.Of(member, _place);
                if (valueType is null)
                {
                    if (marked)
                    {
                        Report(Diagnostics.Member, place, $"'{Display(member)}' can't be in a table: only an object's own properties and fields can.");
                    }

                    continue;
                }

                if (member.DeclaredAccessibility != Accessibility.Public && !marked)
                {
                    continue;
                }

                if (!_compilation.IsSymbolAccessibleWithin(member, _type))
                {
                    // In a class that isn't marked itself, the mark is an error already (BindingReader.StrayMark).
                    if (Attribute(type, RuntimeNames.TableAttribute) is not null)
                    {
                        Report(Diagnostics.Member, place, $"'{Display(member)}' can't be in the table of '{_type.Name}', which has no access to it. Make it protected.");
                    }

                    continue;
                }

                var candidate = new Candidate(member, valueType, place);
                var hidden = found.FindIndex(c => c.Symbol.Name == member.Name);
                if (hidden < 0)
                {
                    found.Add(candidate);
                }
                else
                {
                    found[hidden] = candidate;
                }
            }
        }

        return found;
    }

    // The one without parameters, or else the only one. A struct always has one without, but one it declares says more.
    private IMethodSymbol? Constructor(List<Candidate> candidates)
    {
        var all = _type.InstanceConstructors
            .Where(c => !(_type.IsRecord && c.Parameters.Length == 1 && SymbolEqualityComparer.Default.Equals(c.Parameters[0].Type, _type)))
            .ToList();
        var empty = all.FirstOrDefault(c => c.Parameters.IsEmpty);
        var others = all.Where(c => !c.Parameters.IsEmpty).ToList();
        if (empty is not null && !(empty.IsImplicitlyDeclared && _type.IsValueType && others.Count == 1
            && others[0].Parameters.All(p => p.HasExplicitDefaultValue || Match(p, candidates) is not null)))
        {
            return CheckRequired(empty, candidates);
        }

        if (others.Count == 1 && others[0].Parameters.All(p => p.RefKind is RefKind.None or RefKind.In))
        {
            return CheckRequired(others[0], candidates);
        }

        Report(Diagnostics.Table, _place, $"'{_type.Name}' can't be made from a table: it needs a constructor without parameters, or only one constructor, which takes none by reference.");
        return null;
    }

    private IMethodSymbol CheckRequired(IMethodSymbol constructor, List<Candidate> candidates)
    {
        if (!constructor.GetAttributes().Any(a => a.AttributeClass?.Name == "SetsRequiredMembersAttribute"))
        {
            foreach (var candidate in candidates.Where(c => c.IsRequired && (c.IsIgnored || c.IsExtra || !c.CanRead || IsReadOnly(c))))
            {
                Report(Diagnostics.Table, candidate.Place, $"'{_type.Name}' can't be made from a table: '{Display(candidate.Symbol)}' is required, but isn't read from it.");
            }
        }

        return constructor;
    }

    private static bool IsReadOnly(Candidate candidate) => candidate.Mark is { } mark && Named(mark, RuntimeNames.ReadOnly) is true;

    private static Candidate? Match(IParameterSymbol parameter, List<Candidate> candidates) => candidates.FirstOrDefault(c =>
        string.Equals(c.Symbol.Name.TrimStart('_'), parameter.Name, StringComparison.OrdinalIgnoreCase)
        && SymbolEqualityComparer.Default.Equals(c.Type, parameter.Type) && c is { IsIgnored: false, IsExtra: false, CanRead: true } && !IsReadOnly(c));

    private Candidate? Extra(List<Candidate> candidates, List<Candidate?> matched)
    {
        Candidate? extra = null;
        foreach (var candidate in candidates.Where(c => c.IsExtra))
        {
            if (!IsRuntimeType(candidate.Type, RuntimeNames.TableType) || !candidate.CanRead || !candidate.CanInitialize || candidate.IsInitOnly)
            {
                Report(Diagnostics.Member, candidate.Place, $"'{Display(candidate.Symbol)}' must be a LuaTable that can be read and set, to get the other keys.");
            }
            else if (extra is not null)
            {
                Report(Diagnostics.Member, candidate.Place, $"'{Display(extra.Symbol)}' gets the other keys already.");
            }

            extra ??= candidate;
        }

        return extra;
    }

    private ShapeMember? ReadMember(Candidate candidate, IParameterSymbol? parameter)
    {
        var symbol = candidate.Symbol;
        if (candidate.IsIgnored || candidate.IsExtra)
        {
            return null;
        }

        var role = parameter is not null ? ShapeRole.Argument
            : IsReadOnly(candidate) || !candidate.CanInitialize ? ShapeRole.None
            : candidate.IsRequired || candidate.IsInitOnly ? ShapeRole.Initializer
            : ShapeRole.Assigned;
        if (candidate.Mark is null && (role == ShapeRole.None || !candidate.CanRead))
        {
            return null;
        }

        if (!candidate.CanRead)
        {
            Report(Diagnostics.Member, candidate.Place, $"'{Display(symbol)}' can't be in a table: it can't be read.");
            return null;
        }

        if (role == ShapeRole.Initializer && !candidate.IsRequired
            && symbol.DeclaringSyntaxReferences.Any(r => r.GetSyntax() is PropertyDeclarationSyntax { Initializer: not null }))
        {
            Report(Diagnostics.Member, candidate.Place,
                $"'{Display(symbol)}' would lose its initial value when a table lacks it, as 'init' can't be skipped. Make it 'set' or 'required', or leave it out with [LuaIgnore].");
            return null;
        }

        var attributes = symbol.GetAttributes().AsEnumerable();
        if (_conversions.Read(parameter?.Type ?? candidate.Type, parameter is null ? attributes : attributes.Concat(parameter.GetAttributes()), candidate.Place) is not { } conversion)
        {
            _refusedElsewhere = true;
            return null;
        }

        var isRequired = !conversion.TakesNil && (role == ShapeRole.Argument ? !parameter!.HasExplicitDefaultValue : role == ShapeRole.Initializer && candidate.IsRequired);
        return new(LuaName(candidate.Mark, 0, symbol.Name, _naming), Display(symbol), Escape(symbol.Name), conversion, role, isRequired, candidate.Place);
    }

    // An argument, given the member's value: null if the table lacks it.
    private static string Value(ShapeMember member, int index, IParameterSymbol parameter)
    {
        var value = "m" + index.ToString(CultureInfo.InvariantCulture);
        return parameter is { HasExplicitDefaultValue: true } && !(parameter.ExplicitDefaultValue is null && member.Conversion.TakesNil)
            ? $"{value} ?? {Literal(parameter)}"
            : value;
    }

    // A parameter's default. The cast makes an enum of a number.
    private static string Literal(IParameterSymbol parameter)
    {
        var type = FullName(parameter.Type);
        return parameter.ExplicitDefaultValue switch
        {
            null => $"default({type})",
            bool value => value ? "true" : "false",
            string value => SymbolDisplay.FormatLiteral(value, quote: true),
            char value => SymbolDisplay.FormatLiteral(value, quote: true),
            double.NaN => "double.NaN",
            float.NaN => "float.NaN",
            double.PositiveInfinity => "double.PositiveInfinity",
            float.PositiveInfinity => "float.PositiveInfinity",
            double.NegativeInfinity => "double.NegativeInfinity",
            float.NegativeInfinity => "float.NegativeInfinity",
            double value => value.ToString("R", CultureInfo.InvariantCulture) + "D",
            float value => value.ToString("R", CultureInfo.InvariantCulture) + "F",
            decimal value => value.ToString(CultureInfo.InvariantCulture) + "M",
            IFormattable value => $"unchecked(({type})({value.ToString(null, CultureInfo.InvariantCulture)}))",
            _ => $"default({type})",
        };
    }

    private void Report(DiagnosticDescriptor rule, SourcePlace place, string message) => _problems.Add(new(rule, place, message));
}
