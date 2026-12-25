using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Looah.Generators;

/// <summary>Reads a marked class into a <see cref="BindingModel"/>. The only place that sees symbols.</summary>
internal sealed class BindingReader
{
    private readonly Compilation _compilation;
    private readonly INamedTypeSymbol _class;
    private readonly INamedTypeSymbol _bound;
    private readonly bool _isObject;
    private readonly SourcePlace _place;
    private readonly NamingPolicy _naming;
    private readonly List<Problem> _problems = new();
    private readonly List<PropertyModel> _properties = new();
    private readonly List<MethodModel> _methods = new();
    private readonly List<MethodModel> _metamethods = new();

    private BindingReader(Compilation compilation, INamedTypeSymbol type, INamedTypeSymbol bound, bool isObject, SourcePlace place)
    {
        _compilation = compilation;
        _class = type;
        _bound = bound;
        _isObject = isObject;
        _place = place;
        _naming = Attribute(compilation.Assembly, RuntimeNames.NamingAttribute) is { } attribute && Argument(attribute, 0) is int naming
            ? (NamingPolicy)naming
            : NamingPolicy.SnakeCase;
    }

    public static ReadResult Read(GeneratorAttributeSyntaxContext context, bool isObject, CancellationToken cancel)
    {
        var type = (INamedTypeSymbol)context.TargetSymbol;
        var node = (TypeDeclarationSyntax)context.TargetNode;
        var place = SourcePlace.Of(node.Identifier.GetLocation());
        var attribute = context.Attributes[0];
        INamedTypeSymbol bound;
        if (isObject)
        {
            bound = type;
        }
        else if (attribute.ConstructorArguments.FirstOrDefault().Value is INamedTypeSymbol { TypeKind: not TypeKind.Error } named)
        {
            bound = named;
        }
        else
        {
            // typeof(int[]) and the like. An unknown name is the compiler's error too, but it does no harm to say so twice.
            return Refused(place, $"'{type.Name}' must name the class it binds: [LuaBinding(typeof(...))].");
        }

        if (WhyNot(type, bound, isObject, cancel) is { } reason)
        {
            return Refused(place, reason);
        }

        var reader = new BindingReader(context.SemanticModel.Compilation, type, bound, isObject, place);
        return reader.Read(node, attribute, cancel);
    }

    private static ReadResult Refused(SourcePlace place, string message) =>
        new(null, new[] { new Problem(Diagnostics.Class, place, message) }.ToEquatable());

    private static string? WhyNot(INamedTypeSymbol type, INamedTypeSymbol bound, bool isObject, CancellationToken cancel)
    {
        if (type.IsStatic)
        {
            return $"'{type.Name}' is static, so there are no objects of it to give to scripts.";
        }

        if (type.IsFileLocal)
        {
            return $"'{type.Name}' is local to its file, where generated code can't reach it.";
        }

        for (var outer = type; outer is not null; outer = outer.ContainingType)
        {
            if (outer.IsGenericType)
            {
                return $"'{type.Name}' can't be bound: '{outer.Name}' is generic.";
            }

            if (!outer.DeclaringSyntaxReferences.Any(r => r.GetSyntax(cancel) is TypeDeclarationSyntax t && t.Modifiers.Any(SyntaxKind.PartialKeyword)))
            {
                return $"'{outer.Name}' must be partial, so that the binding of '{type.Name}' can be added to it.";
            }
        }

        if (isObject)
        {
            return null;
        }

        if (type.BaseType is { SpecialType: not SpecialType.System_Object })
        {
            return $"'{type.Name}' can't have a base class: it becomes a LuaObjectBinding.";
        }

        return bound.TypeKind is not (TypeKind.Class or TypeKind.Interface) || bound.IsStatic || bound.IsUnboundGenericType
            ? $"'{Display(bound)}' can't be bound: only classes and interfaces that aren't static or open generics can."
            : null;
    }

    private ReadResult Read(TypeDeclarationSyntax node, AttributeData attribute, CancellationToken cancel)
    {
        var extends = _isObject ? BaseBinding() : ExtendedBinding(attribute);
        foreach (var member in _class.GetMembers())
        {
            cancel.ThrowIfCancellationRequested();
            ReadMember(member);
        }

        foreach (var include in _class.GetAttributes().Where(a => Is(a, RuntimeNames.IncludeAttribute)))
        {
            Include(include);
        }

        var containers = new List<string>();
        for (var outer = _class.ContainingType; outer is not null; outer = outer.ContainingType)
        {
            containers.Insert(0, Declaration(outer));
        }

        var luaName = Argument(attribute, _isObject ? 0 : 1) as string;
        return new(
            new BindingModel(
                _class.ContainingNamespace.IsGlobalNamespace ? "" : _class.ContainingNamespace.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat.WithGlobalNamespaceStyle(SymbolDisplayGlobalNamespaceStyle.Omitted)),
                containers.ToEquatable(),
                Declaration(_class),
                FullName(_class),
                _isObject,
                FullName(_bound),
                string.IsNullOrEmpty(luaName) ? _bound.Name : luaName!,
                Named(attribute, RuntimeNames.Identity) is not false,
                extends,
                _properties.ToEquatable(),
                _methods.ToEquatable(),
                _metamethods.ToEquatable()),
            _problems.ToEquatable());
    }

    private static string Declaration(INamedTypeSymbol type)
    {
        var keyword = type.TypeKind switch
        {
            TypeKind.Interface => "interface",
            TypeKind.Struct => type.IsRecord ? "record struct" : "struct",
            _ => type.IsRecord ? "record" : "class",
        };
        return $"partial {keyword} {Escape(type.Name)}";
    }

    // The binding of the nearest base class that has one.
    private string? BaseBinding()
    {
        for (var type = _class.BaseType; type is not null; type = type.BaseType)
        {
            if (Attribute(type, RuntimeNames.ObjectAttribute) is not null)
            {
                return FullName(type) + "." + RuntimeNames.NestedBinding;
            }
        }

        return null;
    }

    private string? ExtendedBinding(AttributeData attribute)
    {
        if (Named(attribute, RuntimeNames.Extends) is not INamedTypeSymbol extended)
        {
            return null;
        }

        var binding = BindingOf(extended, out var bound);
        if (binding is null || SymbolEqualityComparer.Default.Equals(bound, _bound) || !Converts(_bound, bound!))
        {
            Report(Diagnostics.Class, _place, $"'{_class.Name}' can't extend '{Display(extended)}', which isn't the binding of a base of '{Display(_bound)}'.");
            return null;
        }

        return binding;
    }

    // The binding a class is or has, and the class it binds.
    private static string? BindingOf(INamedTypeSymbol type, out INamedTypeSymbol? bound)
    {
        if (Attribute(type, RuntimeNames.BindingAttribute) is { } attribute)
        {
            bound = attribute.ConstructorArguments.FirstOrDefault().Value as INamedTypeSymbol;
            return bound is null ? null : FullName(type);
        }

        bound = type;
        return Attribute(type, RuntimeNames.ObjectAttribute) is null ? null : FullName(type) + "." + RuntimeNames.NestedBinding;
    }

    private void ReadMember(ISymbol member)
    {
        foreach (var attribute in member.GetAttributes())
        {
            if (Is(attribute, RuntimeNames.MemberAttribute))
            {
                ReadMarked(member, attribute);
            }
            else if (Is(attribute, RuntimeNames.PropertyAttribute))
            {
                ReadAccessor((IMethodSymbol)member, attribute);
            }
            else if (Is(attribute, RuntimeNames.MetamethodAttribute))
            {
                ReadMetamethod((IMethodSymbol)member, attribute);
            }
        }
    }

    private void ReadMarked(ISymbol member, AttributeData attribute)
    {
        var place = SourcePlace.Of(member, _place);
        if (_isObject && member.IsStatic)
        {
            Report(Diagnostics.Member, place, $"'{Display(member)}' is static. Only an object's own members can be marked.");
            return;
        }

        if (!_isObject && member is not IMethodSymbol { IsStatic: true })
        {
            Report(Diagnostics.Member, place, $"'{Display(member)}' must be a static method that takes the '{Display(_bound)}' first.");
            return;
        }

        Add(member, Argument(attribute, 0) as string,Named(attribute, RuntimeNames.ReadOnly) is true, place);
    }

    private void Include(AttributeData attribute)
    {
        var place = attribute.ApplicationSyntaxReference is { } syntax
            ? SourcePlace.Of(Location.Create(syntax.SyntaxTree, syntax.Span))
            : _place;
        if (Argument(attribute, 0) is not string name)
        {
            return; // the compiler's error
        }

        if (_isObject)
        {
            Report(Diagnostics.Include, place, "[LuaInclude] is for a [LuaBinding] class. Mark the member [LuaMember].");
            return;
        }

        var found = new List<ISymbol>();
        foreach (var type in SelfAndBases(_bound))
        {
            found.AddRange(type.GetMembers(name).Where(m => !m.IsStatic && Accessible(m)
                && m is IPropertySymbol { IsIndexer: false } or IFieldSymbol or IMethodSymbol { MethodKind: MethodKind.Ordinary }));
            if (found.Count > 0)
            {
                break;
            }
        }

        if (found.Count == 0)
        {
            Report(Diagnostics.Include, place, $"'{Display(_bound)}' has no property, field or method '{name}' that '{_class.Name}' can use.");
            return;
        }

        // Overloads clash by name, which the resolver reports.
        foreach (var member in found)
        {
            Add(member, Argument(attribute, 1) as string,Named(attribute, RuntimeNames.ReadOnly) is true, place);
        }
    }

    private static IEnumerable<INamedTypeSymbol> SelfAndBases(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            yield return current;
        }

        if (type.TypeKind == TypeKind.Interface)
        {
            foreach (var inherited in type.AllInterfaces)
            {
                yield return inherited;
            }
        }
    }

    private void Add(ISymbol member, string? luaName, bool readOnly, SourcePlace place)
    {
        var name = string.IsNullOrEmpty(luaName) ? Naming.Apply(_naming, member.Name) : luaName!;
        var target = "self." + Escape(member.Name);
        switch (member)
        {
            case IPropertySymbol { IsIndexer: false, ExplicitInterfaceImplementations.IsEmpty: true } property:
                var canRead = property.GetMethod is { } get && Usable(get, property);
                var canWrite = !readOnly && property.SetMethod is { IsInitOnly: false } set && Usable(set, property);
                AddProperty(name, property, property.Type, canRead ? target : null, canWrite ? target : null, place);
                break;
            case IFieldSymbol field:
                AddProperty(name, field, field.Type, target, readOnly || field.IsReadOnly ? null : target, place);
                break;
            case IMethodSymbol { MethodKind: MethodKind.Ordinary } method:
                if (ReadMethod(method, name, place) is { } model)
                {
                    _methods.Add(model);
                }

                break;
            default:
                Report(Diagnostics.Member, place, $"'{Display(member)}' can't be bound: it isn't an ordinary property, field or method.");
                break;
        }
    }

    // A setter narrower than its property is not for users of the class, and so not for scripts.
    private bool Usable(IMethodSymbol accessor, IPropertySymbol property) =>
        _isObject ? accessor.DeclaredAccessibility == property.DeclaredAccessibility : Accessible(accessor);

    private bool Accessible(ISymbol member) => _compilation.IsSymbolAccessibleWithin(member, _class);

    private void AddProperty(string name, ISymbol member, ITypeSymbol type, string? get, string? set, SourcePlace place)
    {
        if (get is null && set is null)
        {
            Report(Diagnostics.Member, place, $"'{Display(member)}' has no accessor that scripts could use.");
            return;
        }

        if (Convert(type, member.GetAttributes(), place) is { } conversion)
        {
            _properties.Add(new(name, Display(member), conversion, get, set is null ? null : new(set + " = ", ""), place));
        }
    }

    // [LuaProperty]: T Get(TObject self) or void Set(TObject self, T value), joined if they have one name.
    private void ReadAccessor(IMethodSymbol method, AttributeData attribute)
    {
        var place = SourcePlace.Of(method, _place);
        if (Argument(attribute, 0) is not string name)
        {
            return; // the compiler's error
        }

        var isGetter = method is { Parameters.Length: 1, ReturnsVoid: false };
        if (_isObject || name.Length == 0 || !method.IsStatic || method.IsGenericMethod || !TakesObject(method)
            || !(isGetter || method is { Parameters.Length: 2, ReturnsVoid: true }) || method.Parameters.Any(p => p.RefKind != RefKind.None))
        {
            Report(Diagnostics.Member, place, _isObject
                ? $"'{Display(method)}': [LuaProperty] is for a [LuaBinding] class. Mark a property [LuaMember]."
                : $"'{Display(method)}' must be a static getter, T Get({_bound.Name} self), or setter, void Set({_bound.Name} self, T value).");
            return;
        }

        var conversion = isGetter
            ? Convert(method.ReturnType, method.GetReturnTypeAttributes(), place)
            : Convert(method.Parameters[1].Type, method.Parameters[1].GetAttributes(), place);
        if (conversion is null)
        {
            return;
        }

        var call = FullName(_class) + "." + Escape(method.Name) + "(self";
        var added = new PropertyModel(name, Display(method), conversion, isGetter ? call + ")" : null, isGetter ? null : new(call + ", ", ")"), place);
        var index = _properties.FindIndex(p => p.Name == name);
        if (index >= 0 && _properties[index] is var other && other.Conversion == conversion && (other.Get is null) != (added.Get is null))
        {
            _properties[index] = other with { Get = other.Get ?? added.Get, Set = other.Set ?? added.Set };
        }
        else
        {
            _properties.Add(added); // on its own, or a clash for the resolver
        }
    }

    private void ReadMetamethod(IMethodSymbol method, AttributeData attribute)
    {
        var place = SourcePlace.Of(method, _place);
        if (Argument(attribute, 0) is not int value ||RuntimeNames.MetamethodOf(value) is not { } metamethod)
        {
            return; // the compiler's error, or a cast number
        }

        var count = method.Parameters.Length;
        var result = FullName(method.ReturnType);
        if (!method.IsStatic || (metamethod.Parameters is { } wanted ? count != wanted : count == 0)
            || (metamethod.Event != "__call" && method.ReturnsVoid) || (metamethod.Result is { } type && result != type)
            || !(metamethod.Event == "__call" ? TakesObject(method) : method.Parameters.Any(p => Converts(_bound, p.Type))))
        {
            var parameters = metamethod.Parameters switch { null => $"a {_bound.Name} and any others", 1 => $"one {_bound.Name}", _ => $"two parameters, one of them a {_bound.Name}" };
            Report(Diagnostics.Metamethod, place,
                $"'{Display(method)}' must be static, take {parameters}{(metamethod.Event == "__call" ? "" : $" and return {metamethod.Result ?? "a value"}")} to be {metamethod.Event}.");
            return;
        }

        if (ReadMethod(method, metamethod.Event, place, SelfForm.None) is { } model)
        {
            _metamethods.Add(model);
        }
    }

    private MethodModel? ReadMethod(IMethodSymbol method, string name, SourcePlace place, SelfForm? form = null)
    {
        var isStatic = method.IsStatic;
        var target = isStatic ? FullName(_class) + "." + Escape(method.Name) : "self." + Escape(method.Name);
        if (method.IsGenericMethod)
        {
            Report(Diagnostics.Member, place, $"'{Display(method)}' is generic, which isn't supported.");
            return null;
        }

        if (form is null && method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.Ref
            && IsRuntimeType(method.Parameters[0].Type, RuntimeNames.CallContextType))
        {
            if (method.ReturnType.SpecialType != SpecialType.System_Int32)
            {
                Report(Diagnostics.Member, place, $"'{Display(method)}' takes the call context, so it must return its number of results, an int.");
                return null;
            }

            return new(name, Display(method), target, isStatic ? SelfForm.StaticContext : SelfForm.InstanceContext, default, null, place);
        }

        var self = form ?? (isStatic ? SelfForm.FirstArgument : SelfForm.Instance);
        if (self == SelfForm.FirstArgument && !TakesObject(method))
        {
            Report(Diagnostics.Member, place, $"'{Display(method)}' must take the '{Display(_bound)}' first.");
            return null;
        }

        var ok = true;
        var parameters = new List<Conversion>();
        foreach (var parameter in method.Parameters.Skip(self == SelfForm.FirstArgument ? 1 : 0))
        {
            var kind = parameter.RefKind != RefKind.None ? "by reference"
                : parameter.IsParams ? "params"
                : parameter.IsOptional ? "optional"
                : null;
            if (kind is not null)
            {
                Report(Diagnostics.Member, place, $"'{Display(method)}': parameter '{parameter.Name}' is {kind}, which isn't supported.");
                ok = false;
            }
            else if (Convert(parameter.Type, parameter.GetAttributes(), place) is { } conversion)
            {
                parameters.Add(conversion);
            }
            else
            {
                ok = false;
            }
        }

        var result = method.ReturnsVoid ? null : Convert(method.ReturnType, method.GetReturnTypeAttributes(), place);
        return ok && (method.ReturnsVoid || result is not null)
            ? new(name, Display(method), target, self, parameters.ToEquatable(), result, place)
            : null;
    }

    private bool TakesObject(IMethodSymbol method) =>
        method.Parameters.Length > 0 && method.Parameters[0].RefKind == RefKind.None && Converts(_bound, method.Parameters[0].Type);

    private bool Converts(ITypeSymbol from, ITypeSymbol to) => _compilation.ClassifyConversion(from, to) is { IsImplicit: true, IsUserDefined: false };

    // Null after reporting a marshaler that doesn't fit. A type without a conversion is left to the resolver.
    private Conversion? Convert(ITypeSymbol type, IEnumerable<AttributeData> attributes, SourcePlace place)
    {
        var value = type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable ? nullable.TypeArguments[0] : null;
        if (attributes.FirstOrDefault(a => Is(a, RuntimeNames.MarshalAttribute)) is { } marshal)
        {
            if (marshal.ConstructorArguments.FirstOrDefault().Value is not INamedTypeSymbol marshaler)
            {
                return null; // the compiler's error
            }

            if (BindingOf(marshaler, out var bound) is { } binding && SymbolEqualityComparer.Default.Equals(bound, type))
            {
                return Make(ConversionKind.Binding, type, binding);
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

        foreach (var candidate in new[] { type, value })
        {
            if (candidate is null)
            {
                continue;
            }

            foreach (var attribute in _compilation.Assembly.GetAttributes().Where(a => Is(a, RuntimeNames.MarshalerAttribute)))
            {
                if (attribute.ConstructorArguments.FirstOrDefault().Value is INamedTypeSymbol marshaler && Marshals(marshaler, candidate))
                {
                    return FromMarshaler(marshaler, candidate, ReferenceEquals(candidate, type) ? NullForm.None : NullForm.Value, place);
                }
            }
        }

        if (type is INamedTypeSymbol named && Attribute(named, RuntimeNames.ObjectAttribute) is not null)
        {
            return Make(ConversionKind.Binding, type, FullName(type) + "." + RuntimeNames.NestedBinding);
        }

        return Make(IsBuiltIn(type) || (value is not null && IsBuiltIn(value) && value.ContainingNamespace?.Name != RuntimeNames.Namespace)
            ? ConversionKind.BuiltIn : ConversionKind.Unknown, type, "");
    }

    private static Conversion Make(ConversionKind kind, ITypeSymbol type, string target, NullForm nullForm = NullForm.None) => new(
        kind, FullName(type), Display(type.WithNullableAnnotation(NullableAnnotation.None)), type.IsReferenceType,
        type is { IsReferenceType: true, NullableAnnotation: NullableAnnotation.Annotated } ? NullForm.Reference : nullForm, target);

    private Conversion? FromMarshaler(INamedTypeSymbol marshaler, ITypeSymbol type, NullForm nullForm, SourcePlace place)
    {
        // Generated code calls the methods by name (D-014), so they must have one.
        var contract = marshaler.AllInterfaces.First(i => IsMarshalerOf(i, type));
        foreach (var member in contract.GetMembers())
        {
            var explicitly = marshaler.FindImplementationForInterfaceMember(member) switch
            {
                IMethodSymbol m => !m.ExplicitInterfaceImplementations.IsEmpty,
                IPropertySymbol p => !p.ExplicitInterfaceImplementations.IsEmpty,
                _ => false,
            };
            if (explicitly)
            {
                Report(Diagnostics.Marshaler, place, $"'{Display(marshaler)}' must implement '{member.Name}' as a public member, not explicitly.");
                return null;
            }
        }

        return Make(ConversionKind.Marshaler, type, FullName(marshaler), nullForm);
    }

    private static bool Marshals(INamedTypeSymbol marshaler, ITypeSymbol type) => marshaler.AllInterfaces.Any(i => IsMarshalerOf(i, type));

    private static bool IsMarshalerOf(INamedTypeSymbol contract, ITypeSymbol type) =>
        contract.TypeArguments.Length == 1 && IsRuntimeType(contract, RuntimeNames.MarshalerInterface)
        && SymbolEqualityComparer.Default.Equals(contract.TypeArguments[0], type);

    private static bool IsBuiltIn(ITypeSymbol type) =>
        type.TypeKind == TypeKind.Enum
        || type.SpecialType is SpecialType.System_Boolean or SpecialType.System_Char or SpecialType.System_String or SpecialType.System_Decimal
            or SpecialType.System_Double or SpecialType.System_Single or SpecialType.System_SByte or SpecialType.System_Byte
            or SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Int32 or SpecialType.System_UInt32
            or SpecialType.System_Int64 or SpecialType.System_UInt64 or SpecialType.System_IntPtr or SpecialType.System_UIntPtr
        || (RuntimeNames.IsConvertible(type.Name) && IsRuntimeType(type, type.Name));

    private static bool IsRuntimeType(ITypeSymbol type, string name) =>
        type.Name == name && type.ContainingType is null
        && type.ContainingNamespace is { Name: RuntimeNames.Namespace, ContainingNamespace.IsGlobalNamespace: true };

    private static AttributeData? Attribute(ISymbol symbol, string name) => symbol.GetAttributes().FirstOrDefault(a => Is(a, name));

    private static bool Is(AttributeData attribute, string name) => attribute.AttributeClass?.ToDisplayString() == name;

    // Null too for an argument the compiler refuses.
    private static object? Argument(AttributeData attribute, int index) =>
        index < attribute.ConstructorArguments.Length && attribute.ConstructorArguments[index] is { Kind: not TypedConstantKind.Array } argument
            ? argument.Value
            : null;

    private static object? Named(AttributeData attribute, string name) => attribute.NamedArguments.FirstOrDefault(a => a.Key == name).Value.Value;

    private static string FullName(ITypeSymbol type) =>
        type.WithNullableAnnotation(NullableAnnotation.None).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    private static string Display(ISymbol symbol) => symbol.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat);

    private static string Escape(string name) =>
        SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None || SyntaxFacts.GetContextualKeywordKind(name) != SyntaxKind.None ? "@" + name : name;

    private void Report(string id, SourcePlace place, string message) => _problems.Add(new(id, place, message));
}
