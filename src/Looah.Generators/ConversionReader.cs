using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using static Looah.Generators.Symbols;

namespace Looah.Generators;

/// <summary>Finds how a type crosses between .NET and Lua, for the readers of marked types.</summary>
internal sealed class ConversionReader
{
    private readonly Compilation _compilation;
    private readonly List<Problem> _problems;
    private readonly List<INamedTypeSymbol> _marshalers;

    /// <param name="compilation">The host's code.</param>
    /// <param name="problems">Gets what is refused.</param>
    public ConversionReader(Compilation compilation, List<Problem> problems)
    {
        _compilation = compilation;
        _problems = problems;
        _marshalers = compilation.Assembly.GetAttributes()
            .Where(a => Is(a, RuntimeNames.DefaultMarshalerAttribute))
            .Select(a => Argument(a, 0))
            .OfType<INamedTypeSymbol>()
            .ToList();
    }

    /// <summary>
    /// The conversion of a member, parameter or result with these attributes. Null if there is an error already: of a
    /// marshaler that doesn't fit, reported here, or of a marked class that is refused. A type without a conversion is left
    /// to the resolver.
    /// </summary>
    public Conversion? Read(ITypeSymbol type, IEnumerable<AttributeData> attributes, SourcePlace place) => Read(type, attributes, place, null);

    // Given what takes it, for a parameter, which can be a delegate.
    private Conversion? Read(ITypeSymbol type, IEnumerable<AttributeData> attributes, SourcePlace place, ISymbol? taker)
    {
        var value = type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable ? nullable.TypeArguments[0] : null;
        if (attributes.FirstOrDefault(a => Is(a, RuntimeNames.MarshalAttribute)) is { } marshal)
        {
            if (Argument(marshal, 0) is not INamedTypeSymbol marshaler)
            {
                return null; // the compiler's error
            }

            if (BindingReader.BindingOf(marshaler, out var bound) is { } binding && SymbolEqualityComparer.Default.Equals(bound, type))
            {
                return BindingReader.IsRefused(marshaler, _compilation) ? null : Make(ConversionKind.Binding, type, binding);
            }

            if (Marshals(marshaler, type))
            {
                return FromMarshaler(marshaler, type, NullForm.None, place);
            }

            if (value is not null && Marshals(marshaler, value))
            {
                return FromMarshaler(marshaler, value, NullForm.Value, place);
            }

            Report(Diagnostics.Marshaler, place, $"'{Display(marshaler)}' isn't an ILuaMarshaler<{Display(type)}>, nor a binding of that class.");
            return null;
        }

        if (attributes.FirstOrDefault(a => Is(a, RuntimeNames.ViewAttribute)) is { } view)
        {
            var readOnly = Named(view, RuntimeNames.ReadOnly) is true;
            if (ViewOf(type, readOnly) is { } interfaceOf)
            {
                // A class can have an interface whose elements its users can't name.
                if (interfaceOf.TypeArguments.FirstOrDefault(a => ReachOf(a) < ReachOf(type) && !_compilation.IsSymbolAccessibleWithin(a, _compilation.Assembly)) is { } hidden)
                {
                    Report(Diagnostics.NoConversion, place, $"'{Display(type.WithNullableAnnotation(NullableAnnotation.None))}' can't be a view: generated code can't reach '{Display(hidden)}', the type of what is in it.");
                    return null;
                }

                return ReadParts(ConversionKind.View, type, RuntimeNames.ViewMarshaler(interfaceOf.MetadataName)!, interfaceOf.TypeArguments, place) is { } chosen
                    ? chosen with { IsChosen = true }
                    : null;
            }

            Report(Diagnostics.NoConversion, place, readOnly
                ? $"'{Display(type)}' can't be a read-only view: that takes a class or interface that is one IReadOnlyList<T> or IReadOnlyDictionary<TKey, TValue>."
                : $"'{Display(type)}' can't be a view: that takes a class or interface that is one IList<T> or IDictionary<TKey, TValue>, or a read-only one.");
            return null;
        }

        if (_marshalers.FirstOrDefault(m => Marshals(m, type)) is { } own)
        {
            return FromMarshaler(own, type, NullForm.None, place);
        }

        if (value is not null && _marshalers.FirstOrDefault(m => Marshals(m, value)) is { } values)
        {
            return FromMarshaler(values, value, NullForm.Value, place);
        }

        if (type is INamedTypeSymbol named && Attribute(named, RuntimeNames.ObjectAttribute) is not null)
        {
            return BindingReader.IsRefused(named, _compilation) ? null : Make(ConversionKind.Binding, type, BindingReader.NestedBinding(type));
        }

        if ((value ?? type) is INamedTypeSymbol shape && Attribute(shape, RuntimeNames.TableAttribute) is not null)
        {
            if (ShapeReader.IsOnlyBase(shape))
            {
                Report(Diagnostics.NoConversion, place, $"'{shape.Name}' is abstract, so no object of it can be made from a table. Convert it with [LuaMarshal] or [assembly: LuaDefaultMarshaler].");
                return null;
            }

            return ShapeReader.IsRefused(shape, _compilation) ? null : ByNested(shape, RuntimeNames.NestedShape);
        }

        if ((value ?? type) is INamedTypeSymbol overTable && Attribute(overTable, RuntimeNames.TableViewAttribute) is not null)
        {
            return TableViewReader.IsRefused(overTable, _compilation)
                ? null
                : ByNested(overTable, RuntimeNames.NestedView) with { IsUselessByDefault = overTable.IsValueType, Takes = LuaForm.AnyTable };
        }

        if (type is INamedTypeSymbol { TypeKind: TypeKind.Interface } contract && Attribute(contract, RuntimeNames.ContractAttribute) is not null)
        {
            var name = FullName(contract);
            return ContractReader.IsRefused(contract, _compilation)
                ? null
                : Make(ConversionKind.Marshaler, type, $"{RuntimeNames.ContractMarshaler}<{name}, {name}{RuntimeNames.BesideSuffix}>") with { Takes = LuaForm.AnyTable };
        }

        if (IsBuiltIn(type) || (value is not null && IsBuiltIn(value) && value.ContainingNamespace?.Name != RuntimeNames.Namespace))
        {
            // Of the runtime's own types only a string would do as a key, and that has a .NET one.
            return Make(ConversionKind.BuiltIn, type, "") with { IsKey = value is null && !IsRuntimeType(type, type.Name) };
        }

        if (CollectionOf(type, out var parts) is { } collection)
        {
            return ReadParts(ConversionKind.Collection, type, collection, parts, place);
        }

        if (type is INamedTypeSymbol { TypeKind: TypeKind.Delegate } function)
        {
            if (taker is not null)
            {
                return ReadDelegate(function, taker, place);
            }

            Report(Diagnostics.NoConversion, place, $"'{Display(type.WithNullableAnnotation(NullableAnnotation.None))}' has no Lua conversion here: only events and parameters passed by value can be delegates. Use a LuaFunction, or convert it with [LuaMarshal] or [assembly: LuaDefaultMarshaler].");
            return null;
        }

        return IsViewInterface(type) && type.Name is "IList" or "IDictionary"
            ? ReadParts(ConversionKind.View, type, RuntimeNames.ViewMarshaler(type.MetadataName)!, ((INamedTypeSymbol)type).TypeArguments, place)
            : Make(ConversionKind.Unknown, type, "");

        // By the marshaler generated in the type, or in the one that it is the nullable form of.
        Conversion ByNested(INamedTypeSymbol marked, string marshaler) =>
            Make(ConversionKind.Marshaler, marked, FullName(marked) + "." + marshaler, value is null ? NullForm.None : NullForm.Value) with { Takes = LuaForm.Shape };
    }

    /// <summary>The same for a method's parameter, which can be a delegate.</summary>
    /// <param name="parameter">The parameter.</param>
    /// <param name="place">Where to report what is refused.</param>
    public Conversion? ReadParameter(IParameterSymbol parameter, SourcePlace place) =>
        Read(parameter.Type, parameter.GetAttributes(), place, parameter.ContainingSymbol);

    /// <summary>
    /// The conversion of a function to a delegate that <paramref name="taker"/>, an event or a method, takes. Null if there
    /// is an error already, for a signature that a function can't have.
    /// </summary>
    public Conversion? ReadDelegate(INamedTypeSymbol type, ISymbol taker, SourcePlace place)
    {
        if (type.DelegateInvokeMethod is not { } invoke)
        {
            return null; // the compiler's error
        }

        if (invoke.Parameters.FirstOrDefault(p => p.RefKind != RefKind.None || IsOnStack(p.Type)) is { } odd)
        {
            Report(Diagnostics.Member, place, $"'{Display(taker)}': parameter '{odd.Name}' of '{Display(type.WithNullableAnnotation(NullableAnnotation.None))}' is by reference, a span or a pointer, which a Lua function can't take.");
            return null;
        }

        if (invoke.ReturnsByRef || invoke.ReturnsByRefReadonly || IsOnStack(invoke.ReturnType))
        {
            Report(Diagnostics.Member, place, $"'{Display(taker)}': the result of '{Display(type.WithNullableAnnotation(NullableAnnotation.None))}' is by reference, a span or a pointer, which a Lua function can't return.");
            return null;
        }

        // All of them, so that each that can't be converted is reported. An object that a method gives its callback is no sender.
        var hasSender = (taker is IEventSymbol || IsSystemType(type, "EventHandler"))
            && invoke.Parameters.Length == 2 && invoke.Parameters[0].Type.SpecialType == SpecialType.System_Object
            && Attribute(invoke.Parameters[0], RuntimeNames.MarshalAttribute) is null;
        var parameters = invoke.Parameters.Select((p, i) =>
        {
            var name = FullName(p.Type) + (p.Type is { IsReferenceType: true, NullableAnnotation: NullableAnnotation.Annotated } ? "?" : "");
            return hasSender && i == 0 ? new(name, null, HandlerRole.Sender)
                : hasSender && IsSystemType(p.Type, "EventArgs") ? new(name, null, HandlerRole.LeftOut)
                : Read(p.Type, p.GetAttributes(), place) is { } conversion ? new HandlerParameter(name, conversion)
                : null;
        }).ToList();
        var result = invoke.ReturnsVoid ? null : Read(invoke.ReturnType, invoke.GetReturnTypeAttributes(), place);
        return parameters.Contains(null) || (result is null && !invoke.ReturnsVoid)
            ? null
            : Make(ConversionKind.Handler, type, "") with
            {
                Takes = new(LuaFamily.Function, 0),
                Handler = new(parameters.Select(p => p!).ToEquatable(), result),
            };
    }

    /// <summary>Whether a type is a span or a pointer, which Lua can't hold.</summary>
    public static bool IsOnStack(ITypeSymbol type) => type.IsRefLikeType || type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer;

    /// <summary>The conversion of a string for a span: of a <c>string</c>, or of a <c>LuaString</c> for its bytes.</summary>
    public static Conversion OfText(bool bytes) =>
        new(ConversionKind.BuiltIn, bytes ? RuntimeNames.String : "string", "string", TypeForm.Reference, NullForm.None, "") { Takes = new(LuaFamily.String, 1) };

    /// <summary>The conversion of an object that a constructor makes: by the binding it is a constructor of.</summary>
    public static Conversion OfBound(ITypeSymbol type, string binding) => Make(ConversionKind.Binding, type, binding);

    /// <summary>
    /// What names a type argument: its binding, which the resolver may find, or its name. It needs no conversion. Its
    /// <see cref="Conversion.Display"/> is what scripts call it.
    /// </summary>
    public Conversion OfTypeArgument(ITypeSymbol type) =>
        type is INamedTypeSymbol named && Attribute(named, RuntimeNames.ObjectAttribute) is { } mark && !BindingReader.IsRefused(named, _compilation)
            ? OfBound(type, BindingReader.NestedBinding(type)) with { Display = BindingReader.TypeName(named, mark, 0) }
            : Make(ConversionKind.Unknown, type, "");

    private static bool IsViewInterface(ITypeSymbol type) =>
        type.TypeKind == TypeKind.Interface && RuntimeNames.ViewMarshaler(type.MetadataName) is not null && IsGenericCollection(type);

    private static bool IsGenericCollection(ITypeSymbol type) =>
        type is INamedTypeSymbol { ContainingType: null } && type.ContainingNamespace?.ToDisplayString() == "System.Collections.Generic";

    // The interface a view of a type goes through: one that scripts can change it by, if it has one. Null if it has none, or
    // several of one kind, as a list of two types of elements.
    private static INamedTypeSymbol? ViewOf(ITypeSymbol type, bool readOnly)
    {
        if (!type.IsReferenceType)
        {
            return null;
        }

        var interfaces = type.AllInterfaces.Concat(type is INamedTypeSymbol self ? new[] { self } : Enumerable.Empty<INamedTypeSymbol>()).Where(IsViewInterface).ToList();
        foreach (var name in readOnly ? new[] { "IReadOnlyDictionary", "IReadOnlyList" } : new[] { "IDictionary", "IList", "IReadOnlyDictionary", "IReadOnlyList" })
        {
            var found = interfaces.Where(i => i.Name == name).ToList();
            if (found.Count > 0)
            {
                return found.Count == 1 ? found[0] : null;
            }
        }

        return null;
    }

    private Conversion? ReadParts(ConversionKind kind, ITypeSymbol type, string marshaler, IEnumerable<ITypeSymbol> parts, SourcePlace place)
    {
        var conversions = new List<Conversion>();
        foreach (var part in parts)
        {
            if (Read(part, Enumerable.Empty<AttributeData>(), place) is not { } conversion)
            {
                return null;
            }

            conversions.Add(conversion);
        }

        // A dictionary comes after a list, which refuses a table that isn't one.
        return Make(kind, type, marshaler) with { Parts = conversions.ToEquatable(), Takes = new(LuaFamily.Table, conversions.Count) };
    }

    private static string? CollectionOf(ITypeSymbol type, out ITypeSymbol[] parts)
    {
        parts = type switch
        {
            IArrayTypeSymbol { IsSZArray: true } array => new[] { array.ElementType },
            INamedTypeSymbol named when IsGenericCollection(named) => named.TypeArguments.ToArray(),
            _ => System.Array.Empty<ITypeSymbol>(),
        };
        return parts.Length == 0 ? null : RuntimeNames.CollectionMarshaler(type is IArrayTypeSymbol ? "T[]" : type.MetadataName);
    }

    private static Conversion Make(ConversionKind kind, ITypeSymbol type, string target, NullForm nullForm = NullForm.None)
    {
        var form = type.IsReferenceType ? TypeForm.Reference
            : type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T ? TypeForm.NullableValue
            : TypeForm.Value;

        // More than any base or interface of the type has.
        var above = Bases(type).Count() + type.AllInterfaces.Length + (type.TypeKind == TypeKind.Class ? 1 : 0);
        var bound = new LuaForm(LuaFamily.Object, -above);
        return new(
            kind, FullName(type), Display(type.WithNullableAnnotation(NullableAnnotation.None)), form,
            type is { IsReferenceType: true, NullableAnnotation: NullableAnnotation.Annotated } ? NullForm.Reference : nullForm, target)
        {
            Takes = kind == ConversionKind.Binding ? bound
                : kind == ConversionKind.BuiltIn ? BuiltInForm(form == TypeForm.NullableValue ? ((INamedTypeSymbol)type).TypeArguments[0] : type)
                : default,
            TakesBound = bound,
        };
    }

    private static LuaForm BuiltInForm(ITypeSymbol type)
    {
        var plain = type is INamedTypeSymbol { EnumUnderlyingType: { } underlying } ? underlying : type;
        return plain.SpecialType switch
        {
            SpecialType.System_Boolean => new(LuaFamily.Boolean, 0),
            SpecialType.System_Char => new(LuaFamily.String, 0),
            SpecialType.System_String => new(LuaFamily.String, 1),
            SpecialType.System_Double or SpecialType.System_Single or SpecialType.System_Decimal => new(LuaFamily.Number, NumberLevel.Fraction),
            SpecialType.System_Int64 or SpecialType.System_UInt64 or SpecialType.System_IntPtr or SpecialType.System_UIntPtr => new(LuaFamily.Number, NumberLevel.LongInteger),
            not SpecialType.None => new(LuaFamily.Number, NumberLevel.Integer),
            _ => type.Name switch
            {
                "LuaString" => new(LuaFamily.String, 1),
                "LuaTable" => LuaForm.AnyTable,
                "LuaFunction" => new(LuaFamily.Function, 0),
                "LuaThread" => new(LuaFamily.Thread, 0),
                "LuaUserdata" => new(LuaFamily.Object, LuaForm.AnyObject),
                "LuaObject" => new(LuaFamily.Any, 0),
                _ => new(LuaFamily.Any, 1),
            },
        };
    }

    private Conversion? FromMarshaler(INamedTypeSymbol marshaler, ITypeSymbol type, NullForm nullForm, SourcePlace place)
    {
        if (ReachOf(marshaler) == Reach.File)
        {
            Report(Diagnostics.Marshaler, place, $"'{Display(marshaler)}' is local to its file, where generated code can't reach it.");
            return null;
        }

        return Make(ConversionKind.Marshaler, type, FullName(marshaler), nullForm) with { IsKey = nullForm == NullForm.None };
    }

    private static bool Marshals(INamedTypeSymbol marshaler, ITypeSymbol type) => marshaler.AllInterfaces.Any(i =>
        i.TypeArguments.Length == 1 && IsRuntimeType(i, RuntimeNames.MarshalerInterface)
        && SymbolEqualityComparer.Default.Equals(i.TypeArguments[0], type));

    private static bool IsBuiltIn(ITypeSymbol type) =>
        type.TypeKind == TypeKind.Enum
        || type.SpecialType is SpecialType.System_Boolean or SpecialType.System_Char or SpecialType.System_String or SpecialType.System_Decimal
            or SpecialType.System_Double or SpecialType.System_Single or SpecialType.System_SByte or SpecialType.System_Byte
            or SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Int32 or SpecialType.System_UInt32
            or SpecialType.System_Int64 or SpecialType.System_UInt64 or SpecialType.System_IntPtr or SpecialType.System_UIntPtr
        || (RuntimeNames.IsConvertible(type.Name) && IsRuntimeType(type, type.Name));

    private void Report(DiagnosticDescriptor rule, SourcePlace place, string message) => _problems.Add(new(rule, place, message));
}
