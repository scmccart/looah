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

        // An abstract class is marked so that its members can be: the classes derived from it have them in their tables.
        if (IsSecondMark(type, RuntimeNames.TableAttribute, attribute) || IsOnlyBase(type))
        {
            return ReadResult.Nothing;
        }

        return WhyNot(type, cancel) is { } reason
            ? ReadResult.Refused(Diagnostics.Table, place, reason)
            : new ShapeReader(context.SemanticModel.Compilation, type, place).Read(attribute, cancel);
    }

    /// <summary>Whether a marked type gets no conversion. Its own error says so.</summary>
    public static bool IsRefused(INamedTypeSymbol marked, Compilation compilation) =>
        SymbolEqualityComparer.Default.Equals(marked.ContainingAssembly, compilation.Assembly) && WhyNot(marked.OriginalDefinition, default) is not null;

    /// <summary>Whether a marked type gets no conversion because no object of it can be made.</summary>
    public static bool IsOnlyBase(INamedTypeSymbol marked) => marked is { IsAbstract: true, IsStatic: false };

    private static string? WhyNot(INamedTypeSymbol type, CancellationToken cancel) =>
        WhyNotExtend(type, "conversion", "converted", cancel)
        ?? (type.IsRefLikeType ? $"'{type.Name}' is a ref struct, which can't be converted."
            : Attribute(type, RuntimeNames.ObjectAttribute) is not null || Attribute(type, RuntimeNames.BindingAttribute) is not null
                ? $"'{type.Name}' can't be both a [LuaTable], which is copied, and an object."
            : type.Name == RuntimeNames.NestedShape || !type.GetMembers(RuntimeNames.NestedShape).IsEmpty
                ? $"'{type.Name}' can't use the name '{RuntimeNames.NestedShape}', which the conversion has."
            : null);

    private ReadResult Read(AttributeData attribute, CancellationToken cancel)
    {
        var candidates = Candidates(cancel);
        var constructor = Constructor(candidates);
        var setsRequired = constructor?.GetAttributes().Any(a => a.AttributeClass?.Name == "SetsRequiredMembersAttribute") is true;
        if (constructor is not null && !setsRequired)
        {
            CheckRequired(candidates);
        }

        var parameters = constructor?.Parameters ?? ImmutableArray<IParameterSymbol>.Empty;
        var matched = parameters.Select(p => Match(p, candidates)).ToList();
        var extra = Extra(candidates);
        var indexes = new Dictionary<Candidate, int>();
        foreach (var candidate in candidates)
        {
            cancel.ThrowIfCancellationRequested();
            var parameter = matched.IndexOf(candidate);
            if (ReadMember(candidate, parameter < 0 ? null : parameters[parameter], setsRequired) is { } member)
            {
                indexes.Add(candidate, _members.Count);
                _members.Add(member);
            }
        }

        var arguments = new List<ShapeArgument>();
        for (var i = 0; i < parameters.Length; i++)
        {
            int? index = matched[i] is { } candidate && indexes.TryGetValue(candidate, out var found) ? found : null;
            arguments.Add(Argument(parameters[i], index));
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

        var hidesBase = Bases(_type).Any(b => Attribute(b, RuntimeNames.TableAttribute) is not null && !IsOnlyBase(b) && !IsRefused(b, _compilation));
        return new(
            new ShapeModel(
                NamespaceOf(_type), ContainersOf(_type), Declaration(_type), FullName(_type), _type.Name, hidesBase,
                _members.ToEquatable(), arguments.ToEquatable(), refuses, extra is null ? null : Escape(extra.Symbol.Name), _refusedElsewhere),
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
            Mark = Of(RuntimeNames.MemberAttribute);
            Conversion = new[] { Of(RuntimeNames.MarshalAttribute), Of(RuntimeNames.ViewAttribute) }.OfType<AttributeData>().ToList();
            IsIgnored = Of(RuntimeNames.IgnoreAttribute) is not null;
            IsExtra = Of(RuntimeNames.ExtraAttribute) is not null;
            IsReadOnly = Mark is { } mark && Named(mark, RuntimeNames.ReadOnly) is true;
            IsRequired = IsRequiredMember(symbol);
            Setter = symbol is IPropertySymbol set ? Accessor(set, p => p.SetMethod) : null;
            CanRead = symbol is not IPropertySymbol get || Accessor(get, p => p.GetMethod) is not null;
            CanInitialize = symbol is IFieldSymbol field ? !field.IsReadOnly : Setter is not null;
        }

        public ISymbol Symbol { get; }

        public ITypeSymbol Type { get; }

        public SourcePlace Place { get; }

        /// <summary>Its <c>[LuaMember]</c>, which asks for it. If not, one that can't be both read and set is left out.</summary>
        public AttributeData? Mark { get; }

        /// <summary>The attributes that say how it converts.</summary>
        public IReadOnlyList<AttributeData> Conversion { get; }

        public bool IsIgnored { get; }

        public bool IsExtra { get; }

        public bool IsReadOnly { get; }

        public bool IsRequired { get; }

        public bool CanRead { get; }

        /// <summary>Whether it can be set, if only in an object initializer.</summary>
        public bool CanInitialize { get; }

        /// <summary>What sets a property, or null.</summary>
        public IMethodSymbol? Setter { get; }

        /// <summary>Whether an object made from a table gets it.</summary>
        public bool IsSet => CanRead && CanInitialize && !IsIgnored && !IsExtra && !IsReadOnly;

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

    private static bool IsRequiredMember(ISymbol symbol) => symbol is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true };

    // Base classes' first. A member that overrides or hides another takes its place.
    private List<Candidate> Candidates(CancellationToken cancel)
    {
        var found = new List<Candidate>();
        foreach (var type in Bases(_type).Reverse().Append(_type))
        {
            cancel.ThrowIfCancellationRequested();
            foreach (var member in type.GetMembers())
            {
                // Whatever it is, the generated code would get it by that name, if it can be reached.
                var isAccessible = _compilation.IsSymbolAccessibleWithin(member, _type);
                var hidden = isAccessible ? found.FindIndex(c => c.Symbol.Name == member.Name) : -1;
                if (hidden >= 0)
                {
                    found.RemoveAt(hidden);
                }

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

                if (!isAccessible)
                {
                    // In a class that isn't marked itself, the mark is an error already (BindingReader.StrayMark).
                    if (Attribute(type, RuntimeNames.TableAttribute) is not null)
                    {
                        Report(Diagnostics.Member, place, $"'{Display(member)}' can't be in the table of '{_type.Name}', which has no access to it. Make it protected.");
                    }

                    continue;
                }

                if (IsObsoleteError(member))
                {
                    if (marked)
                    {
                        Report(Diagnostics.Member, place, $"'{Display(member)}' can't be in a table: using it is an error, as it is obsolete.");
                    }

                    continue;
                }

                found.Insert(hidden >= 0 ? hidden : found.Count, new Candidate(member, valueType, place));
            }
        }

        return found;
    }

    // The one without parameters, or else the only one. A struct always has one without, but one it declares says more.
    private IMethodSymbol? Constructor(List<Candidate> candidates)
    {
        var all = _type.InstanceConstructors
            .Where(c => !(_type.IsRecord && c.Parameters.Length == 1 && SymbolEqualityComparer.Default.Equals(c.Parameters[0].Type, _type)) && !IsObsoleteError(c))
            .ToList();
        var empty = all.FirstOrDefault(c => c.Parameters.IsEmpty);
        var others = all.Where(c => !c.Parameters.IsEmpty).ToList();
        if (empty is not null && !(empty.IsImplicitlyDeclared && _type.IsValueType && others.Count == 1
            && others[0].Parameters.All(p => p.HasExplicitDefaultValue || Match(p, candidates) is not null)))
        {
            return empty;
        }

        if (others.Count == 1 && others[0].Parameters.All(p => p.RefKind is RefKind.None or RefKind.In))
        {
            return others[0];
        }

        Report(Diagnostics.Table, _place, $"'{_type.Name}' can't be made from a table: it needs a constructor without parameters, or only one constructor, which takes none by reference.");
        return null;
    }

    // C# makes nothing without all of its required members. A type can have some that aren't public, if it isn't either.
    private void CheckRequired(List<Candidate> candidates)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in Bases(_type).Prepend(_type).SelectMany(t => t.GetMembers()).Where(m => IsRequiredMember(m) && seen.Add(m.Name)))
        {
            if (candidates.FirstOrDefault(c => c.Symbol.Name == member.Name) is not { IsSet: true })
            {
                Report(Diagnostics.Table, SourcePlace.Of(member, _place),
                    $"'{_type.Name}' can't be made from a table: '{Display(member)}' is required, but isn't read from it. Only a public member is, or one marked [LuaMember], whose accessors are as accessible as itself.");
            }
        }
    }

    private static Candidate? Match(IParameterSymbol parameter, List<Candidate> candidates) => candidates.FirstOrDefault(c =>
        string.Equals(c.Symbol.Name.TrimStart('_'), parameter.Name, StringComparison.OrdinalIgnoreCase)
        && SymbolEqualityComparer.Default.Equals(c.Type, parameter.Type) && c is { IsIgnored: false, IsExtra: false, CanRead: true, IsReadOnly: false });

    private Candidate? Extra(List<Candidate> candidates)
    {
        Candidate? extra = null;
        foreach (var candidate in candidates.Where(c => c.IsExtra))
        {
            if (!IsRuntimeType(candidate.Type, RuntimeNames.TableType) || !candidate.CanRead || !candidate.CanInitialize || candidate.Setter is { IsInitOnly: true })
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

    private ShapeMember? ReadMember(Candidate candidate, IParameterSymbol? parameter, bool setsRequired)
    {
        var symbol = candidate.Symbol;
        if (candidate.IsIgnored || candidate.IsExtra)
        {
            return null;
        }

        var role = parameter is not null ? (candidate.IsRequired && !setsRequired ? ShapeRole.RequiredArgument : ShapeRole.Argument)
            : !candidate.IsSet ? ShapeRole.None
            : candidate.IsRequired ? ShapeRole.Initializer
            : ShapeRole.Assigned;
        if (candidate.Mark is null && role == ShapeRole.None)
        {
            return null;
        }

        if (!candidate.CanRead)
        {
            Report(Diagnostics.Member, candidate.Place, $"'{Display(symbol)}' can't be in a table: it can't be read.");
            return null;
        }

        var init = role == ShapeRole.Assigned && candidate.Setter is { IsInitOnly: true } setter ? setter : null;
        if (init is { ContainingType.IsGenericType: true })
        {
            Report(Diagnostics.Member, candidate.Place,
                $"'{Display(symbol)}' would lose its initial value when a table lacks it, as 'init' can't be skipped in a generic class. Make it 'set' or 'required', or leave it out with [LuaIgnore].");
            return null;
        }

        var attributes = parameter is null ? candidate.Conversion : candidate.Conversion.Concat(parameter.GetAttributes());
        if (_conversions.Read(parameter?.Type ?? candidate.Type, attributes, candidate.Place) is not { } conversion)
        {
            _refusedElsewhere = true;
            return null;
        }

        return new(
            LuaName(candidate.Mark, 0, symbol.Name, _naming), Display(symbol), Escape(symbol.Name), conversion, role,
            !conversion.TakesNil && (parameter is null ? role == ShapeRole.Initializer : !parameter.HasExplicitDefaultValue),
            init is null ? null : new(FullName(init.ContainingType), init.MetadataName, init.ContainingType.IsValueType),
            candidate.Place);
    }

    // What a parameter is given: a member's value, and its default if the table lacks that.
    private ShapeArgument Argument(IParameterSymbol parameter, int? member) =>
        new(member, parameter.HasExplicitDefaultValue && !(member is { } index && parameter.ExplicitDefaultValue is null && _members[index].Conversion.TakesNil)
            ? Literal(parameter)
            : null);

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
