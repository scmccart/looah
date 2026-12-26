using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Looah.Generators.Symbols;

namespace Looah.Generators;

/// <summary>Reads a marked class into a <see cref="BindingModel"/>.</summary>
internal sealed class BindingReader
{
    private readonly Compilation _compilation;
    private readonly INamedTypeSymbol _class;
    private readonly INamedTypeSymbol _bound;
    private readonly bool _isObject;
    private readonly SourcePlace _place;
    private readonly NamingPolicy _naming;
    private readonly ConversionReader _conversions;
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
        _naming = NamingOf(compilation.Assembly);
        _conversions = new(compilation, _problems);
    }

    public static ReadResult Read(GeneratorAttributeSyntaxContext context, bool isObject, CancellationToken cancel)
    {
        var type = (INamedTypeSymbol)context.TargetSymbol;
        var node = (TypeDeclarationSyntax)context.TargetNode;
        var place = SourcePlace.Of(node.Identifier.GetLocation());
        var attribute = context.Attributes[0];
        if (IsSecondMark(type, isObject ? RuntimeNames.ObjectAttribute : RuntimeNames.BindingAttribute, attribute))
        {
            return new(null, null, default, default);
        }

        if ((isObject ? type : Argument(attribute, 0)) is not INamedTypeSymbol { TypeKind: not TypeKind.Error } bound)
        {
            // typeof(int[]) and the like. An unknown name is the compiler's error too, but it does no harm to say so twice.
            return Refused(place, $"'{type.Name}' must name the class it binds: [LuaBinding(typeof(...))].");
        }

        if (WhyNot(type, bound, isObject, cancel) is { } reason)
        {
            return Refused(place, reason);
        }

        return new BindingReader(context.SemanticModel.Compilation, type, bound, isObject, place).Read(attribute, cancel);
    }

    /// <summary>The error of a member marked in a class that isn't, or null.</summary>
    public static Problem? StrayMark(GeneratorAttributeSyntaxContext context) =>
        context.TargetSymbol.ContainingType is { } type
        && Attribute(type, RuntimeNames.ObjectAttribute) is null && Attribute(type, RuntimeNames.BindingAttribute) is null
        && Attribute(type, RuntimeNames.TableAttribute) is null
            ? new(Diagnostics.Member, SourcePlace.Of(context.TargetSymbol, SourcePlace.Of(context.TargetNode.GetLocation())),
                $"'{Display(context.TargetSymbol)}' is marked, but '{type.Name}' isn't, so scripts can't reach it. Mark the type [LuaObject] or [LuaTable].")
            : null;

    private static ReadResult Refused(SourcePlace place, string message) =>
        new(null, null, default, new[] { new Problem(Diagnostics.Class, place, message) }.ToEquatable());

    // Why a class of this assembly can't be bound, or null if it can.
    private static string? WhyNot(INamedTypeSymbol type, INamedTypeSymbol bound, bool isObject, CancellationToken cancel)
    {
        if (WhyNotExtend(type, "binding", "bound", cancel) is { } reason)
        {
            return reason;
        }

        var added = isObject ? new[] { RuntimeNames.NestedBinding } : new[] { "Create", "GetProperty", "SetProperty" };
        if (added.FirstOrDefault(n => type.Name == n || !type.GetMembers(n).IsEmpty) is { } taken)
        {
            return $"'{type.Name}' can't use the name '{taken}', which a generated member has.";
        }

        if (isObject)
        {
            return Attribute(type, RuntimeNames.BindingAttribute) is null ? null : $"'{type.Name}' can't be both a [LuaObject] and a [LuaBinding].";
        }

        if (type.BaseType is { SpecialType: not SpecialType.System_Object })
        {
            return $"'{type.Name}' can't have a base class: it becomes a LuaObjectBinding.";
        }

        if (type.IsRecord || type.IsAbstract || type.InstanceConstructors.Any(c => !c.IsImplicitlyDeclared))
        {
            return $"'{type.Name}' can't be abstract or a record, or have a constructor: it becomes a LuaObjectBinding, which the engine makes.";
        }

        if (bound.TypeKind is not (TypeKind.Class or TypeKind.Interface) || bound.IsStatic || bound.IsUnboundGenericType)
        {
            return $"'{Display(bound)}' can't be bound: only classes and interfaces that aren't static or open generics can.";
        }

        var reach = ReachOf(bound);
        return reach == Reach.File ? $"'{Display(bound)}' is local to its file, where generated code can't reach it."
            : reach < ReachOf(type) ? $"'{type.Name}' can't be more accessible than '{Display(bound)}', which it binds."
            : null;
    }

    private ReadResult Read(AttributeData attribute, CancellationToken cancel)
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

        var luaName = Argument(attribute, _isObject ? 0 : 1) as string;
        var model = new BindingModel(
            NamespaceOf(_class),
            ContainersOf(_class),
            Declaration(_class),
            FullName(_class),
            _isObject,
            FullName(_bound),
            string.IsNullOrEmpty(luaName) ? _bound.Name : luaName!,
            Named(attribute, RuntimeNames.Identity) is not false,
            extends,
            _properties.ToEquatable(),
            _methods.ToEquatable(),
            _metamethods.ToEquatable());

        // A binding that others can't name is a private matter, for [LuaMarshal] to pick.
        var offered = !_isObject && ReachOf(_class) >= Reach.Assembly ? new BoundType(model.BoundType, model.Binding) : null;
        return new(model, offered, InheritedMembers().ToEquatable(), _problems.ToEquatable());
    }

    // The class whose mark gives the binding that the binding of a marked class extends, or null.
    private static INamedTypeSymbol? BaseOf(INamedTypeSymbol marked)
    {
        if (Attribute(marked, RuntimeNames.BindingAttribute) is { } attribute)
        {
            return Named(attribute, RuntimeNames.Extends) as INamedTypeSymbol;
        }

        var type = marked.BaseType;
        while (type is not null && Attribute(type, RuntimeNames.ObjectAttribute) is null)
        {
            type = type.BaseType;
        }

        return type;
    }

    private string? BaseBinding() => BaseOf(_class) is { } type && !IsRefused(type, _compilation) ? NestedBinding(type) : null;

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

        if (Attribute(_bound, RuntimeNames.ObjectAttribute) is not null)
        {
            // The runtime refuses such objects (LuaObjectBinding.HidesInVain).
            Report(Diagnostics.Class, _place, $"'{_class.Name}' can't extend another binding: '{Display(_bound)}' is a [LuaObject], and scripts could get what its own binding shows through the other.");
            return null;
        }

        return IsRefused(extended, _compilation) ? null : binding;
    }

    // The members of the bindings this one extends. Private ones of another assembly aren't in its metadata as the compiler
    // reads it. The runtime refuses those when the binding is made.
    private IEnumerable<InheritedMember> InheritedMembers()
    {
        var seen = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default); // Extends can be a cycle, which is an error elsewhere
        for (var type = BaseOf(_class); type is not null && seen.Add(type); type = BaseOf(type))
        {
            var naming = NamingOf(type.ContainingAssembly);
            foreach (var member in type.GetMembers())
            {
                foreach (var attribute in member.GetAttributes())
                {
                    if (Is(attribute, RuntimeNames.MemberAttribute))
                    {
                        yield return new(LuaName(attribute, 0, member.Name, naming), Display(member));
                    }
                    else if (Is(attribute, RuntimeNames.PropertyAttribute) && Argument(attribute, 0) is string name)
                    {
                        yield return new(name, Display(member));
                    }
                }
            }

            foreach (var include in type.GetAttributes().Where(a => Is(a, RuntimeNames.IncludeAttribute)))
            {
                if (Argument(include, 0) is string member)
                {
                    yield return new(LuaName(include, 1, member, naming), $"{type.Name}: {member}");
                }
            }
        }
    }

    /// <summary>The binding a class is or has, and the class it binds.</summary>
    public static string? BindingOf(INamedTypeSymbol type, out INamedTypeSymbol? bound)
    {
        if (Attribute(type, RuntimeNames.BindingAttribute) is { } attribute)
        {
            bound = Argument(attribute, 0) as INamedTypeSymbol;
            return bound is null ? null : FullName(type);
        }

        bound = type;
        return Attribute(type, RuntimeNames.ObjectAttribute) is null ? null : NestedBinding(type);
    }

    /// <summary>Whether a marked class gets no binding. Its own error says so, and code that names the binding would only add others.</summary>
    public static bool IsRefused(INamedTypeSymbol marked, Compilation compilation)
    {
        var isObject = Attribute(marked, RuntimeNames.BindingAttribute) is null;
        BindingOf(marked, out var bound);
        return SymbolEqualityComparer.Default.Equals(marked.ContainingAssembly, compilation.Assembly)
            && (bound is null || WhyNot(marked.OriginalDefinition, bound, isObject, default) is not null);
    }

    private void ReadMember(ISymbol member)
    {
        foreach (var attribute in member.GetAttributes())
        {
            if (Is(attribute, RuntimeNames.MemberAttribute))
            {
                ReadMarked(member, attribute);
            }
            else if (member is not IMethodSymbol method)
            {
                continue; // the others are for methods: the compiler's error
            }
            else if (Is(attribute, RuntimeNames.PropertyAttribute))
            {
                ReadAccessor(method, attribute);
            }
            else if (Is(attribute, RuntimeNames.MetamethodAttribute))
            {
                ReadMetamethod(method, attribute);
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

        Add(member, LuaName(attribute, 0, member.Name, _naming), Named(attribute, RuntimeNames.ReadOnly) is true, place);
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

        var found = SelfAndBases(_bound)
            .Select(t => t.GetMembers(name)
                .Where(m => !m.IsStatic && Accessible(m)
                    && m is IPropertySymbol { IsIndexer: false } or IFieldSymbol or IMethodSymbol { MethodKind: MethodKind.Ordinary })
                .ToList())
            .FirstOrDefault(m => m.Count > 0);
        if (found is null)
        {
            Report(Diagnostics.Include, place, $"'{Display(_bound)}' has no property, field or method '{name}' that '{_class.Name}' can use.");
            return;
        }

        // Overloads clash by name, which the resolver reports.
        foreach (var member in found)
        {
            Add(member, LuaName(attribute, 1, name, _naming), Named(attribute, RuntimeNames.ReadOnly) is true, place);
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

    private void Add(ISymbol member, string name, bool readOnly, SourcePlace place)
    {
        var target = On("self", member);
        switch (member)
        {
            case IPropertySymbol { IsIndexer: false, ExplicitInterfaceImplementations.IsEmpty: true } property:
                var canRead = Usable(property, p => p.GetMethod) is not null;
                var canWrite = !readOnly && Usable(property, p => p.SetMethod) is { IsInitOnly: false };
                AddProperty(name, property, property.Type, canRead ? target : null, canWrite ? target : null, place);
                break;
            case IFieldSymbol { AssociatedSymbol: null } field:
                AddProperty(name, field, field.Type, target, readOnly || field.IsReadOnly ? null : target, place);
                break;
            case IMethodSymbol { MethodKind: MethodKind.Ordinary } method:
                if (ReadMethod(method, name, place, method.IsStatic ? SelfForm.FirstArgument : SelfForm.Instance) is { } model)
                {
                    _methods.Add(model);
                }

                break;
            default:
                Report(Diagnostics.Member, place, $"'{Display(member)}' can't be bound: it isn't an ordinary property, field or method.");
                break;
        }
    }

    // A member of an object. An interface can inherit one name from two others, so the one meant is said.
    private string On(string self, ISymbol member) =>
        (_bound.TypeKind == TypeKind.Interface && !SymbolEqualityComparer.Default.Equals(member.ContainingType, _bound)
            ? $"(({FullName(member.ContainingType)}){self})"
            : self) + "." + Escape(member.Name);

    private IMethodSymbol? Usable(IPropertySymbol property, Func<IPropertySymbol, IMethodSymbol?> accessor) =>
        Accessor(property, accessor) is { } found && (_isObject || Accessible(found)) ? found : null;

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
        if (_isObject || name.Length == 0 || method is not { IsStatic: true, IsGenericMethod: false, MethodKind: MethodKind.Ordinary } || !TakesObject(method)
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
        if (index < 0 || (_properties[index].Get is null) == (added.Get is null))
        {
            _properties.Add(added); // on its own, or a clash for the resolver
        }
        else if (_properties[index] is var other && other.Conversion != conversion)
        {
            Report(Diagnostics.Member, place, $"'{other.Display}' and '{added.Display}' must have one type, and convert it alike, to be the property '{name}'.");
        }
        else
        {
            _properties[index] = other with { Get = other.Get ?? added.Get, Set = other.Set ?? added.Set };
        }
    }

    private void ReadMetamethod(IMethodSymbol method, AttributeData attribute)
    {
        var place = SourcePlace.Of(method, _place);
        if (Argument(attribute, 0) is not int value || RuntimeNames.MetamethodOf(value) is not { } metamethod)
        {
            return; // the compiler's error, or a cast number
        }

        if (method.MethodKind != MethodKind.Ordinary && OperatorOf(method) is null)
        {
            Report(Diagnostics.Metamethod, place, $"'{Display(method)}' must be an ordinary method, or an operator such as +, to be {metamethod.Event}.");
            return;
        }

        var isCall = metamethod.Event == "__call";
        var count = method.Parameters.Length;
        if (!method.IsStatic || (metamethod.Parameters is { } wanted ? count != wanted : count == 0)
            || (!isCall && method.ReturnsVoid) || (metamethod.Result is { } type && FullName(method.ReturnType) != type)
            || !(isCall ? TakesObject(method) : method.Parameters.Any(p => Converts(_bound, p.Type))))
        {
            var parameters = metamethod.Parameters switch { null => $"a {_bound.Name} and any others", 1 => $"one {_bound.Name}", _ => $"two parameters, one of them a {_bound.Name}" };
            Report(Diagnostics.Metamethod, place,
                $"'{Display(method)}' must be static, take {parameters}{(isCall ? "" : $" and return {metamethod.Result ?? "a value"}")} to be {metamethod.Event}.");
            return;
        }

        if (ReadMethod(method, metamethod.Event, place, SelfForm.None) is { } model)
        {
            _metamethods.Add(OperatorOf(method) is { } symbol ? model with { Self = SelfForm.Operator, Target = symbol } : model);
        }
    }

    private static string? OperatorOf(IMethodSymbol method) => method.MethodKind != MethodKind.UserDefinedOperator ? null : method.Name switch
    {
        "op_Addition" => "+",
        "op_Subtraction" or "op_UnaryNegation" => "-",
        "op_Multiply" => "*",
        "op_Division" => "/",
        "op_Modulus" => "%",
        "op_ExclusiveOr" => "^",
        "op_Equality" => "==",
        "op_LessThan" => "<",
        "op_LessThanOrEqual" => "<=",
        _ => null,
    };

    // How to call a method: self is Instance, FirstArgument, or None for a metamethod.
    private MethodModel? ReadMethod(IMethodSymbol method, string name, SourcePlace place, SelfForm self)
    {
        string Target(string on) => method.IsStatic ? FullName(_class) + "." + Escape(method.Name) : On(on, method);

        if (method.IsGenericMethod)
        {
            Report(Diagnostics.Member, place, $"'{Display(method)}' is generic, which isn't supported.");
            return null;
        }

        if (self != SelfForm.None && method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.Ref
            && IsRuntimeType(method.Parameters[0].Type, RuntimeNames.CallContextType))
        {
            if (method.ReturnType.SpecialType != SpecialType.System_Int32)
            {
                Report(Diagnostics.Member, place, $"'{Display(method)}' takes the call context, so it must return its number of results, an int.");
                return null;
            }

            return new(name, Display(method), Target("base.Self(ref c)"), SelfForm.Context, default, null, place);
        }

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
            ? new(name, Display(method), Target("self"), self, parameters.ToEquatable(), result, place)
            : null;
    }

    private bool TakesObject(IMethodSymbol method) =>
        method.Parameters.Length > 0 && method.Parameters[0].RefKind == RefKind.None && Converts(_bound, method.Parameters[0].Type);

    private bool Converts(ITypeSymbol from, ITypeSymbol to) => _compilation.ClassifyConversion(from, to) is { IsImplicit: true, IsUserDefined: false };

    private Conversion? Convert(ITypeSymbol type, IEnumerable<AttributeData> attributes, SourcePlace place) => _conversions.Read(type, attributes, place);

    /// <summary>The name of the binding generated for a <c>[LuaObject]</c> class.</summary>
    public static string NestedBinding(ITypeSymbol type) => FullName(type) + "." + RuntimeNames.NestedBinding;

    private void Report(DiagnosticDescriptor rule, SourcePlace place, string message) => _problems.Add(new(rule, place, message));
}
