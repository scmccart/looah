using System;
using System.Collections.Generic;
using System.Globalization;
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
    private readonly BindingForm _form;
    private readonly bool _isObject;
    private readonly bool _isModule;
    private readonly SourcePlace _place;
    private readonly NamingPolicy _naming;
    private readonly ConversionReader _conversions;
    private readonly List<Problem> _problems = new();
    private readonly Members _ofObjects = new();
    private readonly Members _ofClass = new();
    private readonly List<MethodModel> _metamethods = new();

    private BindingReader(Compilation compilation, INamedTypeSymbol type, INamedTypeSymbol bound, BindingForm form, SourcePlace place)
    {
        _compilation = compilation;
        _class = type;
        _bound = bound;
        _form = form;
        _isObject = form == BindingForm.Object;
        _isModule = form == BindingForm.Module;
        _place = place;
        _naming = NamingOf(compilation.Assembly);
        _conversions = new(compilation, _problems);
    }

    public static ReadResult Read(GeneratorAttributeSyntaxContext context, BindingForm form, CancellationToken cancel)
    {
        var type = (INamedTypeSymbol)context.TargetSymbol;
        var node = (TypeDeclarationSyntax)context.TargetNode;
        var place = SourcePlace.Of(node.Identifier.GetLocation());
        var attribute = context.Attributes[0];
        var mark = form switch
        {
            BindingForm.Object => RuntimeNames.ObjectAttribute,
            BindingForm.Binding => RuntimeNames.BindingAttribute,
            _ => RuntimeNames.ModuleAttribute,
        };
        if (IsSecondMark(type, mark, attribute))
        {
            return ReadResult.Nothing;
        }

        if (form == BindingForm.Module)
        {
            return WhyNotModule(type, attribute, cancel) is { } why
                ? ReadResult.Refused(Diagnostics.Module, place, why)
                : new BindingReader(context.SemanticModel.Compilation, type, type, form, place).Read(attribute, cancel);
        }

        var isObject = form == BindingForm.Object;
        if ((isObject ? type : Argument(attribute, 0)) is not INamedTypeSymbol { TypeKind: not TypeKind.Error } bound)
        {
            // typeof(int[]) and the like. An unknown name is the compiler's error too, but it does no harm to say so twice.
            return ReadResult.Refused(Diagnostics.Class, place, $"'{type.Name}' must name the class it binds: [LuaBinding(typeof(...))].");
        }

        if (WhyNot(type, bound, isObject, cancel) is { } reason)
        {
            return ReadResult.Refused(Diagnostics.Class, place, reason);
        }

        return new BindingReader(context.SemanticModel.Compilation, type, bound, form, place).Read(attribute, cancel);
    }

    /// <summary>The error of a member marked in a class that isn't, or null. An interface can be the base of a contract.</summary>
    public static Problem? StrayMark(GeneratorAttributeSyntaxContext context) =>
        context.TargetSymbol.ContainingType is { TypeKind: not TypeKind.Interface } type
        && RuntimeNames.TypeMarks.All(m => Attribute(type, m) is null)
            ? new(Diagnostics.Member, SourcePlace.Of(context.TargetSymbol, SourcePlace.Of(context.TargetNode.GetLocation())),
                $"'{Display(context.TargetSymbol)}' is marked, but '{type.Name}' isn't, so scripts can't reach it. Mark the type {(type.TypeKind == TypeKind.Enum ? "[LuaEnum]" : "[LuaObject], [LuaModule] or [LuaTable]")}.")
            : null;

    // Why a class of this assembly can't be a module, or null if it can.
    private static string? WhyNotModule(INamedTypeSymbol type, AttributeData attribute, CancellationToken cancel)
    {
        if (type.IsStatic)
        {
            return $"'{type.Name}' is static, and a module is an object that the host opens. Remove 'static': its members can stay static.";
        }

        if (WhyNotNest(type, type.Name, "library", "a module", cancel) is { } reason)
        {
            return reason;
        }

        if (RuntimeNames.TypeMarks.Any(m => m != RuntimeNames.ModuleAttribute && Attribute(type, m) is not null))
        {
            return $"'{type.Name}' can't be both a [LuaModule] and something else to scripts.";
        }

        if (type.IsRecord || type.IsAbstract || type.BaseType is not { } of || !(of.SpecialType == SpecialType.System_Object || IsRuntimeType(of, RuntimeNames.LibraryType)))
        {
            return $"'{type.Name}' can't be abstract or a record, or have a base class: it becomes a LuaLibrary.";
        }

        if ((WhyNotNamed(type, "Name", "Install") ?? WhyNotNumbered(type)) is { } taken)
        {
            return taken;
        }

        if (type.Name == RuntimeNames.InstallHook)
        {
            return $"'{type.Name}' can't use its name, which a generated member has.";
        }

        if (type.GetMembers(RuntimeNames.InstallHook).FirstOrDefault(m => IsInTheHooksPlace(m, cancel)) is { } other)
        {
            return $"'{Display(other)}' must be 'partial void {RuntimeNames.InstallHook}(LuaEngine engine, LuaTable table) {{ ... }}', with no other modifier or declaration, which the module calls, or have another name.";
        }

        return Named(attribute, RuntimeNames.Type) switch
        {
            null or INamedTypeSymbol { TypeKind: TypeKind.Error } => null, // the compiler's error
            INamedTypeSymbol { IsUnboundGenericType: false, TypeKind: TypeKind.Class or TypeKind.Struct or TypeKind.Interface } from =>
                ReachOf(from) == Reach.File ? LocalToItsFile(from) : null,
            _ => $"'{type.Name}' can only include members of a class, struct or interface that isn't an open generic.",
        };
    }

    private static string LocalToItsFile(INamedTypeSymbol type) => $"'{Display(type)}' is local to its file, where generated code can't reach it.";

    // Whether a member of the hook's name leaves no place for it. An overload with other parameters does, and so does the
    // hook's body, which must have the modifiers of the generated declaration. Only 'async' needn't be on both.
    private static bool IsInTheHooksPlace(ISymbol member, CancellationToken cancel) =>
        member is not IMethodSymbol method
        || (!method.IsGenericMethod && TakesEngineAndTable(method)
            && !(method is { ReturnsVoid: true, IsPartialDefinition: false }
                && method.DeclaringSyntaxReferences.All(r => r.GetSyntax(cancel) is MethodDeclarationSyntax m
                    && m.Modifiers.Any(SyntaxKind.PartialKeyword)
                    && m.Modifiers.All(x => x.IsKind(SyntaxKind.PartialKeyword) || x.IsKind(SyntaxKind.AsyncKeyword)))));

    // Why a class of this assembly can't be bound, or null if it can.
    private static string? WhyNot(INamedTypeSymbol type, INamedTypeSymbol bound, bool isObject, CancellationToken cancel)
    {
        if (WhyNotExtend(type, "binding", "bound", cancel) is { } reason)
        {
            return reason;
        }

        var added = isObject ? new[] { RuntimeNames.NestedBinding } : new[] { "Create", "GetProperty", "SetProperty", "GetStaticProperty", "SetStaticProperty" };
        if (WhyNotNamed(type, added) is { } taken)
        {
            return taken;
        }

        if (isObject)
        {
            return Attribute(type, RuntimeNames.BindingAttribute) is null ? null : $"'{type.Name}' can't be both a [LuaObject] and a [LuaBinding].";
        }

        if (WhyNotNumbered(type) is { } numbered)
        {
            return numbered;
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

        if (UnimplementedStatic(bound) is { } missing)
        {
            return $"'{Display(bound)}' can't be bound: '{Display(missing)}' is static and abstract, so C# doesn't let the interface be a type argument.";
        }

        var reach = ReachOf(bound);
        return reach == Reach.File ? LocalToItsFile(bound)
            : reach < ReachOf(type) ? $"'{type.Name}' can't be more accessible than '{Display(bound)}', which it binds."
            : null;
    }

    private ReadResult Read(AttributeData attribute, CancellationToken cancel)
    {
        var extends = _isObject ? BaseBinding() : _isModule ? null : ExtendedBinding(attribute);
        foreach (var member in _class.GetMembers())
        {
            cancel.ThrowIfCancellationRequested();
            ReadMember(member);
        }

        var from = _isModule ? Named(attribute, RuntimeNames.Type) as INamedTypeSymbol : _bound;
        foreach (var include in _class.GetAttributes().Where(a => Is(a, RuntimeNames.IncludeAttribute)))
        {
            Include(include, from);
        }

        var model = new BindingModel(
            NamespaceOf(_class),
            ContainersOf(_class),
            Declaration(_class),
            FullName(_class),
            _form,
            FullName(_bound),
            _isModule ? LuaName(attribute, 0, _class.Name, _naming) : TypeName(_bound, attribute, _isObject ? 0 : 1),
            Named(attribute, RuntimeNames.Identity) is not false,
            extends,
            _ofObjects.ToSet(),
            _ofClass.ToSet(),
            Group(_metamethods, name => name == "__call"))
        {
            IsGlobal = Named(attribute, RuntimeNames.Global) is true,
        };

        // A binding that others can't name is a private matter, for [LuaMarshal] to pick.
        var offered = _form == BindingForm.Binding && ReachOf(_class) >= Reach.Assembly ? new BoundType(model.BoundType, model.Binding, model.LuaName) : null;
        return new(model, offered, InheritedMembers().ToEquatable(), _problems.ToEquatable());
    }

    private static EquatableArray<MethodGroup> Group(List<MethodModel> methods, Func<string, bool> isCounted) =>
        methods.GroupBy(m => m.Name).Select(g => new MethodGroup(g.Key, isCounted(g.Key), g.ToEquatable())).ToEquatable();

    // The class whose mark gives the binding that the binding of a marked class extends, or null.
    private static INamedTypeSymbol? BaseOf(INamedTypeSymbol marked)
    {
        if (Attribute(marked, RuntimeNames.BindingAttribute) is { } attribute)
        {
            return Named(attribute, RuntimeNames.Extends) as INamedTypeSymbol;
        }

        return Bases(marked).FirstOrDefault(t => Attribute(t, RuntimeNames.ObjectAttribute) is not null);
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
    // reads it. The runtime refuses those when the binding is made. What is on the class object isn't inherited (D-092).
    private IEnumerable<InheritedMember> InheritedMembers()
    {
        var seen = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default); // Extends can be a cycle, which is an error elsewhere
        for (var type = BaseOf(_class); type is not null && seen.Add(type); type = BaseOf(type))
        {
            var naming = NamingOf(type.ContainingAssembly);
            BindingOf(type, out var bound);
            var isObject = Attribute(type, RuntimeNames.BindingAttribute) is null;
            foreach (var member in type.GetMembers())
            {
                foreach (var attribute in member.GetAttributes())
                {
                    if (Is(attribute, RuntimeNames.MemberAttribute))
                    {
                        if (!IsOfClass(member, attribute, isObject))
                        {
                            foreach (var name in NamesOf(member, LuaName(attribute, 0, member.Name, naming), naming))
                            {
                                yield return new(name, Display(member));
                            }
                        }
                    }
                    else if (Is(attribute, RuntimeNames.PropertyAttribute) && Argument(attribute, 0) is string property)
                    {
                        yield return new(property, Display(member));
                    }
                }
            }

            foreach (var include in type.GetAttributes().Where(a => Is(a, RuntimeNames.IncludeAttribute)))
            {
                if (Argument(include, 0) is string member && bound is not null && Included(bound, type, member, include).FirstOrDefault(m => !IsOfClass(m)) is { } included)
                {
                    foreach (var name in NamesOf(included, LuaName(include, 1, member, naming), naming))
                    {
                        yield return new(name, $"{type.Name}: {member}");
                    }
                }
            }
        }
    }

    // What scripts reach a member by: its name, or for an event those of its two methods.
    private static string[] NamesOf(ISymbol member, string name, NamingPolicy naming) =>
        member is IEventSymbol ? new[] { Naming.Join(naming, "add", name), Naming.Join(naming, "remove", name) } : new[] { name };

    /// <summary>What scripts call a bound class: the name in this argument of its mark, or its own.</summary>
    public static string TypeName(INamedTypeSymbol bound, AttributeData mark, int index) =>
        Argument(mark, index) is string { Length: > 0 } name ? name : bound.Name;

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
            else if (Is(attribute, RuntimeNames.GenericAttribute) && Attribute(method, RuntimeNames.MemberAttribute) is null)
            {
                Report(Diagnostics.Member, SourcePlace.Of(method, _place), $"'{Display(method)}' has a [LuaGeneric], but scripts can't reach it without a [LuaMember].");
            }
        }
    }

    // Whether a marked member is on the class object, and not on the objects. A method of a binding class takes the object,
    // unless it says otherwise. A property or field can't.
    private static bool IsOfClass(ISymbol member, AttributeData mark, bool isObject) =>
        isObject ? IsOfClass(member) : member is not IMethodSymbol || Named(mark, RuntimeNames.Static) is true;

    // The same of a member of the bound class.
    private static bool IsOfClass(ISymbol member) => member.IsStatic || IsConstructor(member);

    private void ReadMarked(ISymbol member, AttributeData attribute)
    {
        var place = SourcePlace.Of(member, _place);
        if (_form != BindingForm.Binding && Named(attribute, RuntimeNames.Static) is true)
        {
            Report(Diagnostics.Member, place, $"'{Display(member)}': Static is for a method of a [LuaBinding] class.{(_isObject ? " Without it, scripts reach a static member of a [LuaObject] on the class object." : "")}");
            return;
        }

        if (_form == BindingForm.Binding && !member.IsStatic)
        {
            Report(Diagnostics.Member, place, $"'{Display(member)}' must be static, and if it is a method take the '{Display(_bound)}' first.");
            return;
        }

        if (IsWronglyReadOnly(attribute, member, place))
        {
            return;
        }

        var name = IsConstructor(member) ? RuntimeNames.Constructor : member.Name;
        var types = member.GetAttributes()
            .Where(a => Is(a, RuntimeNames.GenericAttribute))
            .Select(a => Types(a.ConstructorArguments.FirstOrDefault()))
            .OfType<ITypeSymbol?[]>()
            .ToList();
        Add(member, LuaName(attribute, 0, name, _naming), Named(attribute, RuntimeNames.ReadOnly) is true, _isModule || IsOfClass(member, attribute, _isObject), types, place);
    }

    private void Include(AttributeData attribute, INamedTypeSymbol? from)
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

        if (from is null)
        {
            Report(Diagnostics.Include, place, $"'{_class.Name}' names no class to include members of: [LuaModule(Type = typeof(...))]. Mark its own members [LuaMember].");
            return;
        }

        var found = Included(from, _class, name, attribute);
        if (_isModule)
        {
            found.RemoveAll(m => !m.IsStatic); // there is no object
        }

        var types = IncludedTypes(attribute);
        if (found.Count == 0)
        {
            var parameters = NamedTypes(attribute, RuntimeNames.Parameters);
            var arguments = parameters is null ? "" : $"({string.Join(", ", parameters.Select(Shown))})";
            var wanted = name == RuntimeNames.Constructor ? (types is null ? $"constructor '{from.Name}{arguments}'" : "constructor with type arguments")
                : types is not null ? $"method '{name}<{string.Join(", ", types.Select(Shown))}>{arguments}'"
                : parameters is null ? $"property, field, event or method '{name}'"
                : $"method '{name}{arguments}'";
            Report(Diagnostics.Include, place, $"'{Display(from)}' has no {(_isModule ? "static " : "")}{wanted} that '{_class.Name}' can use.");
            return;
        }

        if (IsWronglyReadOnly(attribute, found[0], place)) // the others are its overloads
        {
            return;
        }

        foreach (var member in found)
        {
            Add(member, LuaName(attribute, 1, name, _naming), Named(attribute, RuntimeNames.ReadOnly) is true,
                IsOfClass(member), types is null ? Array.Empty<ITypeSymbol?[]>() : new[] { types }, place);
        }
    }

    // Whether a mark says ReadOnly of something that scripts can't assign to anyway.
    private bool IsWronglyReadOnly(AttributeData attribute, ISymbol member, SourcePlace place)
    {
        if (member is IPropertySymbol or IFieldSymbol || Named(attribute, RuntimeNames.ReadOnly) is not true)
        {
            return false;
        }

        Report(Diagnostics.Member, place, $"'{Display(member)}': ReadOnly is for a property or a field. Leave it out.");
        return true;
    }

    private static string Shown(ITypeSymbol? type) => type is null ? "null" : Display(type);

    private static ITypeSymbol?[]? IncludedTypes(AttributeData include) =>
        NamedTypes(include, RuntimeNames.TypeArguments) is { Length: > 0 } types ? types : null;

    // What a [LuaInclude] of a name takes of the class that its binding binds.
    private List<ISymbol> Included(INamedTypeSymbol bound, INamedTypeSymbol binding, string name, AttributeData include)
    {
        var found = name == RuntimeNames.Constructor
            ? bound.InstanceConstructors.Where(c => _compilation.IsSymbolAccessibleWithin(c, binding)).ToList<ISymbol>()
            : MembersNamed(name, bound, binding);
        var types = IncludedTypes(include);
        if (types is not null)
        {
            found.RemoveAll(m => m is not IMethodSymbol method || method.Arity != types.Length || types.Contains(null, SymbolEqualityComparer.Default));
        }

        if (NamedTypes(include, RuntimeNames.Parameters) is { } parameters)
        {
            found.RemoveAll(m => m is not IMethodSymbol method || (types is null && method.IsGenericMethod)
                || !Closed(method, types!).Parameters.Select(p => p.Type).SequenceEqual(parameters, SymbolEqualityComparer.Default));
        }

        return found;
    }

    // A class's own and inherited members of a name: one property, field or event, or methods, without those that one of a
    // class further down overrides or hides.
    private List<ISymbol> MembersNamed(string name, INamedTypeSymbol bound, INamedTypeSymbol binding)
    {
        var found = new List<ISymbol>();
        foreach (var member in SelfAndBases(bound).SelectMany(t => t.GetMembers(name)).Where(m => _compilation.IsSymbolAccessibleWithin(m, binding)))
        {
            if (member is IPropertySymbol { IsIndexer: false } or IFieldSymbol or IEventSymbol)
            {
                return found.Count > 0 ? found : new List<ISymbol> { member };
            }

            if (member is IMethodSymbol { MethodKind: MethodKind.Ordinary } method && !found.Any(f => HaveOneSignature((IMethodSymbol)f, method)))
            {
                found.Add(member);
            }
        }

        return found;
    }

    private static bool HaveOneSignature(IMethodSymbol a, IMethodSymbol b) =>
        a.Arity == b.Arity && a.Parameters.Length == b.Parameters.Length
        && a.Parameters.Zip(Closed(b, a.TypeArguments).Parameters, (p, q) => (p.RefKind == RefKind.None) == (q.RefKind == RefKind.None) && SymbolEqualityComparer.Default.Equals(p.Type, q.Type)).All(same => same);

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

    // Adds a member to the objects or to the class object. A generic method is added once for each list of types.
    private void Add(ISymbol member, string name, bool readOnly, bool isOfClass, IReadOnlyCollection<ITypeSymbol?[]> types, SourcePlace place)
    {
        if (member.IsStatic && (member.IsVirtual || member.IsAbstract))
        {
            Report(Diagnostics.Member, place, $"'{Display(member)}' can't be bound: it belongs to the types that implement '{Display(member.ContainingType)}', and not to it.");
            return;
        }

        if (IsObsolete(member, place) || (_isModule && IsNotForModule(member, place)))
        {
            return;
        }

        var members = isOfClass ? _ofClass : _ofObjects;
        var self = isOfClass ? (_isModule && !member.IsStatic ? SelfForm.Module : SelfForm.Static)
            : member.IsStatic ? SelfForm.FirstArgument
            : SelfForm.Instance;
        switch (member)
        {
            case IPropertySymbol { IsIndexer: false, ExplicitInterfaceImplementations.IsEmpty: true } property:
                var canRead = Usable(property, p => p.GetMethod) is not null;
                var canWrite = !readOnly && Usable(property, p => p.SetMethod) is { IsInitOnly: false };
                AddProperty(members.Properties, name, property, property.Type, canRead, canWrite, place);
                break;
            case IFieldSymbol { AssociatedSymbol: null } field:
                AddProperty(members.Properties, name, field, field.Type, canRead: true, canWrite: !readOnly && !field.IsReadOnly && !field.IsConst, place);
                break;
            case IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.Constructor } method:
                foreach (var closed in Close(method, types, place))
                {
                    if (ReadMethod(closed, name, place, self) is { } model)
                    {
                        members.Methods.Add(model);
                    }
                }

                break;
            case IEventSymbol { ExplicitInterfaceImplementations.IsEmpty: true } @event:
                AddEvent(members.Methods, name, @event, self, place);
                break;
            default:
                Report(Diagnostics.Member, place, $"'{Display(member)}' can't be bound: it isn't an ordinary property, field, event or method.");
                break;
        }
    }

    // Whether a member can't be in a module's table, which holds values: what changes would look live there, and isn't.
    private bool IsNotForModule(ISymbol member, SourcePlace place)
    {
        var reason = member switch
        {
            IPropertySymbol { IsIndexer: false } or IFieldSymbol { IsConst: false, IsReadOnly: false } =>
                "a module's table would only have the value it has when the module is opened. Mark a method that gives it, or give scripts an object of a [LuaObject] class",
            IMethodSymbol { MethodKind: MethodKind.Constructor } =>
                "a module makes no objects of itself. Constructors are for a [LuaObject] class, whose class object OnInstall can put in the module",
            _ => null,
        };
        if (reason is not null)
        {
            Report(Diagnostics.Member, place, $"'{Display(member)}' can't be in a module: {reason}.");
        }

        return reason is not null;
    }

    private void AddEvent(List<MethodModel> methods, string name, IEventSymbol @event, SelfForm self, SourcePlace place)
    {
        if (@event.Type.WithNullableAnnotation(NullableAnnotation.None) is not INamedTypeSymbol type
            || _conversions.ReadDelegate(type, @event, place) is not { } handler)
        {
            return; // an error already
        }

        var names = NamesOf(@event, name, _naming);
        var add = new MethodModel(names[0], Display(@event), On("self", @event), self, new[] { new ParameterModel(handler, Passing.Value) }.ToEquatable(), null, place)
        {
            Event = EventForm.Add,
        };
        methods.Add(add);
        methods.Add(add with { Name = names[1], Event = EventForm.Remove });
    }

    // Whether to use a member is the compiler's error, which would be in the generated code.
    private bool IsObsolete(ISymbol member, SourcePlace place)
    {
        if (!IsObsoleteError(member))
        {
            return false;
        }

        Report(Diagnostics.Member, place, $"'{Display(member)}' can't be bound: using it is an error, as it is obsolete.");
        return true;
    }

    // A generic method with each of the lists of types, without those that don't fit it. Another method as it is.
    private List<IMethodSymbol> Close(IMethodSymbol method, IReadOnlyCollection<ITypeSymbol?[]> types, SourcePlace place)
    {
        var closed = new List<IMethodSymbol>();
        if (method.IsGenericMethod != types.Count > 0)
        {
            Report(Diagnostics.Member, place, method.IsGenericMethod
                ? $"'{Display(method)}' is generic. Name the types to bind it for with [LuaGeneric(typeof(...))], or TypeArguments of [LuaInclude]."
                : $"'{Display(method)}' has a [LuaGeneric], but isn't generic.");
            return closed;
        }

        if (!method.IsGenericMethod)
        {
            closed.Add(method);
            return closed;
        }

        foreach (var list in types)
        {
            if (TypeArguments.WhyNot(_compilation, method, list) is { } reason)
            {
                Report(Diagnostics.Member, place, $"'{Display(method)}' can't be bound for ({string.Join(", ", list.Select(Shown))}): {reason}.");
            }
            else
            {
                closed.Add(Closed(method, list!));
            }
        }

        return closed;
    }

    private static IMethodSymbol Closed(IMethodSymbol method, IEnumerable<ITypeSymbol> types) =>
        method.IsGenericMethod ? method.ConstructedFrom.Construct(types.ToArray()) : method;

    // A constructor, a static member, or one of an object. An interface can inherit one name from two others, so the one
    // meant is said.
    private string On(string self, ISymbol member)
    {
        if (IsConstructor(member))
        {
            return "new " + FullName(_bound);
        }

        if (member.IsStatic)
        {
            return FullName(member.ContainingType) + "." + Escape(member.Name);
        }

        var from = member is IMethodSymbol method ? DeclaringType(method)
            : _bound.TypeKind == TypeKind.Interface ? member.ContainingType
            : _bound;
        return (SymbolEqualityComparer.Default.Equals(from, _bound) ? self : $"(({FullName(from)}){self})") + "." + Escape(member.Name);
    }

    // The class to call a method on, so that C# can't prefer another. It ignores an override, and a method of a base class,
    // if a class further down has one of the same name that fits. Among those of one class, the types of the arguments
    // are exactly the marked one's.
    private INamedTypeSymbol DeclaringType(IMethodSymbol method)
    {
        var root = Root(method);
        return _bound.TypeKind == TypeKind.Interface || (Below(root).Any() && IsCallable(root, method)) ? root.ContainingType : _bound;
    }

    // The method that the marked one overrides, from the class that first declared it, for the same types if it is generic.
    private static IMethodSymbol Root(IMethodSymbol method)
    {
        var root = method.ConstructedFrom;
        while (root.OverriddenMethod is { } overridden)
        {
            root = overridden;
        }

        return Closed(root, method.TypeArguments);
    }

    // What has the name of a method in the classes further down than the one that declares it.
    private IEnumerable<ISymbol> Below(IMethodSymbol root) => SelfAndBases(_bound)
        .TakeWhile(t => !SymbolEqualityComparer.Default.Equals(t, root.ContainingType))
        .SelectMany(t => t.GetMembers(root.Name))
        .Where(m => m is not IMethodSymbol { IsOverride: true });

    // Whether the marked method can be called as the one it overrides. Not if that is protected, which C# lets nobody call on
    // a base class, if to use it is an error, or if it returns another type.
    private bool IsCallable(IMethodSymbol root, IMethodSymbol method) =>
        !IsObsoleteError(root) && _compilation.IsSymbolAccessibleWithin(root, _class, root.ContainingType)
        && SymbolEqualityComparer.Default.Equals(root.ReturnType, method.ReturnType);

    // Whether C# would call another method with the marked one's arguments, and nothing generated code can write prevents it.
    // That is an error, as scripts would reach a method that isn't marked.
    private bool IsHidden(IMethodSymbol method, SourcePlace place)
    {
        var root = Root(method);
        var priority = PriorityOf(root);
        var rivals = root.ContainingType.GetMembers(method.Name).Where(m =>
            m is IMethodSymbol other && (PriorityOf(other) is var others && others > priority || (others == priority && IsPreferred(other, root))));
        if (!method.IsStatic && _bound.TypeKind != TypeKind.Interface && !IsCallable(root, method))
        {
            rivals = rivals.Concat(Below(root));
        }

        if (rivals.FirstOrDefault(r => Accessible(r) && Fits(r, method)) is not { } rival)
        {
            return false;
        }

        Report(Diagnostics.Member, place, $"'{Display(method)}' can't be bound: C# would call '{Display(rival)}' for it. Rename one, or bind a method of another name that calls it.");
        return true;
    }

    // Whether C# may prefer another method of the same class, whose parameters are of the same types once T is known, as in
    // Get<T>(T) and Get<T>(string). It takes the one that was declared with the more specific types, and neither if none was.
    private bool IsPreferred(IMethodSymbol other, IMethodSymbol method)
    {
        if (SymbolEqualityComparer.Default.Equals(other.OriginalDefinition, method.OriginalDefinition)
            || other.Arity != method.Arity || other.Parameters.Length != method.Parameters.Length
            || !Closed(other, method.TypeArguments).Parameters.Zip(method.Parameters, (a, b) => _compilation.ClassifyConversion(a.Type, b.Type).IsIdentity).All(same => same))
        {
            return false;
        }

        // An argument passed by value also fits an 'in' parameter, but C# takes that one only if its types are more specific.
        var isByIn = false;
        foreach (var (from, to) in method.Parameters.Zip(other.Parameters, (a, b) => (a.RefKind, b.RefKind)))
        {
            if (from == RefKind.None && IsIn(to))
            {
                isByIn = true;
            }
            else if (from != to && !(IsIn(from) && IsIn(to)))
            {
                return false;
            }
        }

        var types = method.OriginalDefinition.Parameters.Select(p => p.Type);
        var others = other.OriginalDefinition.Parameters.Select(p => p.Type);
        return isByIn ? IsMoreSpecific(others, types) : !IsMoreSpecific(types, others);

        static bool IsIn(RefKind kind) => kind is RefKind.In or RefKind.RefReadOnlyParameter;
    }

    private static bool IsMoreSpecific(IEnumerable<ITypeSymbol> types, IEnumerable<ITypeSymbol> others)
    {
        var pairs = types.Zip(others, (a, b) => (Type: a, Other: b)).ToList();
        return pairs.Any(p => IsMoreSpecific(p.Type, p.Other)) && !pairs.Any(p => IsMoreSpecific(p.Other, p.Type));
    }

    private static bool IsMoreSpecific(ITypeSymbol type, ITypeSymbol other) => (type, other) switch
    {
        (ITypeParameterSymbol, _) => false,
        (_, ITypeParameterSymbol) => true,
        (IArrayTypeSymbol a, IArrayTypeSymbol b) => IsMoreSpecific(a.ElementType, b.ElementType),
        (INamedTypeSymbol a, INamedTypeSymbol b) => IsMoreSpecific(a.TypeArguments, b.TypeArguments),
        _ => false,
    };

    // Whether a call with a method's arguments could be one of another member. If in doubt, it could.
    private bool Fits(ISymbol member, IMethodSymbol method)
    {
        if (member is not IMethodSymbol other || (other.IsGenericMethod && !method.IsGenericMethod))
        {
            return true;
        }

        if (other.Arity != method.Arity)
        {
            return false; // the call says for which types it is
        }

        other = Closed(other, method.TypeArguments);
        return other.Parameters.Any(p => p.IsParams)
            || (other.Parameters.Length >= method.Parameters.Length
                && other.Parameters.Skip(method.Parameters.Length).All(p => p.IsOptional)
                && method.Parameters.Zip(other.Parameters, (from, to) => _compilation.ClassifyConversion(from.Type, to.Type).IsImplicit).All(fits => fits));
    }

    private static int PriorityOf(IMethodSymbol method) => Root(method).GetAttributes().FirstOrDefault(a => a.AttributeClass is
    {
        Name: "OverloadResolutionPriorityAttribute",
        ContainingNamespace: { Name: "CompilerServices", ContainingNamespace: { Name: "Runtime", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } } },
    }) is { } attribute && Argument(attribute, 0) is int priority ? priority : 0;

    // The object as the first argument of a static method: of exactly the parameter's type.
    private string SelfFor(IMethodSymbol method) =>
        SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, _bound) ? "self" : $"({FullName(method.Parameters[0].Type)})self";

    private IMethodSymbol? Usable(IPropertySymbol property, Func<IPropertySymbol, IMethodSymbol?> accessor) =>
        Accessor(property, accessor) is { } found && (_isObject || Accessible(found)) ? found : null;

    private bool Accessible(ISymbol member) => _compilation.IsSymbolAccessibleWithin(member, _class);

    private void AddProperty(List<PropertyModel> properties, string name, ISymbol member, ITypeSymbol type, bool canRead, bool canWrite, SourcePlace place)
    {
        if (!canRead && !canWrite)
        {
            Report(Diagnostics.Member, place, $"'{Display(member)}' has no accessor that scripts could use.");
            return;
        }

        if (Convert(type, member.GetAttributes(), place) is { } conversion)
        {
            var target = On(_isModule ? "this" : "self", member);
            properties.Add(new(name, Display(member), conversion, canRead ? target : null, canWrite ? new(target + " = ", "") : null, place));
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

        if (_isModule)
        {
            Report(Diagnostics.Member, place, $"'{Display(method)}': [LuaProperty] is for a [LuaBinding] class. A module's table has only functions and constants.");
            return;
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

        if (IsObsolete(method, place) || IsHidden(method, place))
        {
            return;
        }

        var conversion = isGetter
            ? Convert(method.ReturnType, method.GetReturnTypeAttributes(), place)
            : Convert(method.Parameters[1].Type, method.Parameters[1].GetAttributes(), place);
        if (conversion is null)
        {
            return;
        }

        var call = FullName(_class) + "." + Escape(method.Name) + "(" + SelfFor(method);
        var added = new PropertyModel(name, Display(method), conversion, isGetter ? call + ")" : null, isGetter ? null : new(call + ", ", ")"), place);
        var properties = _ofObjects.Properties;
        var index = properties.FindIndex(p => p.Name == name);
        if (index < 0 || (properties[index].Get is null) == (added.Get is null))
        {
            properties.Add(added); // on its own, or a clash for the resolver
        }
        else if (properties[index] is var other && other.Conversion != conversion)
        {
            Report(Diagnostics.Member, place, $"'{other.Display}' and '{added.Display}' must have one type, and convert it alike, to be the property '{name}'.");
        }
        else
        {
            // At the getter, which is what a warning of a copy is about.
            properties[index] = other with { Get = other.Get ?? added.Get, Set = other.Set ?? added.Set, Place = isGetter ? place : other.Place };
        }
    }

    private void ReadMetamethod(IMethodSymbol method, AttributeData attribute)
    {
        var place = SourcePlace.Of(method, _place);
        if (Argument(attribute, 0) is not int value || RuntimeNames.MetamethodOf(value) is not { } metamethod)
        {
            return; // the compiler's error, or a cast number
        }

        if (_isModule)
        {
            Report(Diagnostics.Metamethod, place, $"'{Display(method)}' can't be {metamethod.Event}: a module is a plain table.");
            return;
        }

        if (method.MethodKind != MethodKind.Ordinary && OperatorOf(method) is null)
        {
            Report(Diagnostics.Metamethod, place, $"'{Display(method)}' must be an ordinary method, or an operator such as +, to be {metamethod.Event}.");
            return;
        }

        if (method.IsGenericMethod)
        {
            Report(Diagnostics.Metamethod, place, $"'{Display(method)}' is generic, and nothing in an operator could say for which type it is.");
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

        if (!isCall && IsTask(method.ReturnType))
        {
            Report(Diagnostics.Metamethod, place, $"'{Display(method)}' returns a task, and a script can't wait inside {metamethod.Event}. Make it a [LuaMember] method.");
            return;
        }

        if (!isCall && method.Parameters.FirstOrDefault(p => p.RefKind is RefKind.Ref or RefKind.Out || p.IsParams) is { } odd)
        {
            Report(Diagnostics.Metamethod, place, $"'{Display(method)}': parameter '{odd.Name}' can't be ref, out or params, as {metamethod.Event} gets its operands and gives one result.");
            return;
        }

        if (!IsObsolete(method, place) && ReadMethod(method, metamethod.Event, place, SelfForm.None) is { } model)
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

    // Why generated code can't make an object with a constructor, or null if it can.
    private string? WhyNotNew(IMethodSymbol constructor) =>
        _bound.IsAbstract ? $"'{_bound.Name}' is abstract"
        : !SetsRequiredMembers(constructor) && RequiredMembers(_bound).FirstOrDefault() is { } required
            ? $"'{Display(required)}' is required, and the constructor doesn't say that it sets it, with [SetsRequiredMembers]. Bind a static method that does"
        : null;

    // How to call a method: self is Instance, FirstArgument, Static, or None for a metamethod.
    private MethodModel? ReadMethod(IMethodSymbol method, string name, SourcePlace place, SelfForm self)
    {
        var isConstructor = IsConstructor(method);
        string Target(string on) => On(on, method) + (method.IsGenericMethod ? $"<{string.Join(", ", method.TypeArguments.Select(FullName))}>" : "");

        if (isConstructor && WhyNotNew(method) is { } reason)
        {
            Report(Diagnostics.Member, place, $"'{Display(method)}' can't be bound: {reason}.");
            return null;
        }

        if (method.IsVararg)
        {
            Report(Diagnostics.Member, place, $"'{Display(method)}' takes __arglist, which isn't supported.");
            return null;
        }

        if (IsHidden(method, place))
        {
            return null;
        }

        if (self != SelfForm.None && method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.Ref
            && IsRuntimeType(method.Parameters[0].Type, RuntimeNames.CallContextType))
        {
            if (isConstructor)
            {
                Report(Diagnostics.Member, place, $"'{Display(method)}' takes the call context, and a constructor can't return a number of results. Mark a static method named 'New' instead.");
                return null;
            }

            if (method.IsGenericMethod)
            {
                Report(Diagnostics.Member, place, $"'{Display(method)}' takes the call context, and reads all arguments itself, so it can't be generic.");
                return null;
            }

            if (method.ReturnType.SpecialType != SpecialType.System_Int32)
            {
                Report(Diagnostics.Member, place, $"'{Display(method)}' takes the call context, so it must return its number of results, an int.");
                return null;
            }

            return new(name, Display(method), Target(_isModule ? "this" : "base.Self(ref c)"), SelfForm.Context, default, null, place);
        }

        if (self == SelfForm.FirstArgument && !TakesObject(method))
        {
            Report(Diagnostics.Member, place, $"'{Display(method)}' must take the '{Display(_bound)}' first, or be marked [LuaMember(Static = true)] to be on the class object.");
            return null;
        }

        // All of them, so that each that can't be converted is reported.
        var types = method.TypeArguments.Select(t => (ParameterModel?)new ParameterModel(_conversions.OfTypeArgument(t), Passing.TypeArgument));
        var parameters = types.Concat(method.Parameters.Skip(self == SelfForm.FirstArgument ? 1 : 0).Select(p => ReadParameter(p, place))).ToList();
        var isAwaited = IsTask(method.ReturnType);
        if (isAwaited && method.Parameters.FirstOrDefault(p => p.RefKind is RefKind.Ref or RefKind.Out || (IsSystemType(p.Type, "Span") && !p.IsParams)) is { } early)
        {
            Report(Diagnostics.Member, place, $"'{Display(method)}' returns a task, so its parameter '{early.Name}' can't be ref, out or a Span<T>: what it gives back is read before the task is done.");
            return null;
        }

        // Of a task, what it gives.
        var returned = isAwaited ? ((INamedTypeSymbol)method.ReturnType).TypeArguments.FirstOrDefault() : method.ReturnsVoid ? null : method.ReturnType;
        var result = isConstructor ? ConversionReader.OfBound(_bound, BindingOf(_class, out _)!)
            : returned is null ? null
            : Convert(returned, method.GetReturnTypeAttributes(), place);
        return !parameters.Contains(null) && (returned is null || result is not null)
            ? new(name, Display(method), Target("self"), self, parameters.Select(p => p!).ToEquatable(), result, place)
            {
                IsAwaited = isAwaited,
                SelfArgument = self == SelfForm.FirstArgument ? SelfFor(method) : "self",
            }
            : null;
    }

    private ParameterModel? ReadParameter(IParameterSymbol parameter, SourcePlace place)
    {
        var span = parameter.Type is INamedTypeSymbol { Name: "Span" or "ReadOnlySpan", Arity: 1, ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } } type ? type : null;
        var item = span?.TypeArguments[0];
        var isReadOnly = span?.Name == "ReadOnlySpan";
        Passing? passing;
        if (parameter.IsParams)
        {
            item ??= (parameter.Type as IArrayTypeSymbol)?.ElementType;
            passing = isReadOnly ? Passing.RestSpan : span is null && item is not null ? Passing.Rest : null;
        }
        else if (span is not null)
        {
            var isText = isReadOnly && !parameter.GetAttributes().Any(a => Is(a, RuntimeNames.MarshalAttribute));
            passing = parameter.RefKind != RefKind.None ? null
                : isText && item!.SpecialType == SpecialType.System_Char ? Passing.Characters
                : isText && item!.SpecialType == SpecialType.System_Byte ? Passing.Bytes
                : isReadOnly ? Passing.ReadOnlySpan
                : Passing.Span;
        }
        else
        {
            passing = parameter.RefKind switch
            {
                RefKind.None => Passing.Value,
                RefKind.Ref => Passing.Ref,
                RefKind.Out => Passing.Out,
                _ => Passing.In,
            };
        }

        if (passing is not { } known)
        {
            Report(Diagnostics.Member, place, parameter.IsParams
                ? $"'{Display(parameter.ContainingSymbol)}': parameter '{parameter.Name}' is params, which only an array or a ReadOnlySpan<T> can be."
                : $"'{Display(parameter.ContainingSymbol)}': parameter '{parameter.Name}' is a span by reference, which isn't supported.");
            return null;
        }

        var conversion = known is Passing.Characters or Passing.Bytes
            ? ConversionReader.OfText(known == Passing.Bytes)
            : known == Passing.Value ? _conversions.ReadParameter(parameter, place)
            : Convert(item ?? parameter.Type, parameter.GetAttributes(), place);
        return conversion is null ? null : new(conversion, known, parameter.IsOptional ? Default(parameter, known) : null);
    }

    // The default of an optional parameter, as an expression of the type its argument is converted to.
    private static string Default(IParameterSymbol parameter, Passing passing)
    {
        switch (passing)
        {
            case Passing.Characters:
                return "\"\"";
            case Passing.Bytes:
                return $"{RuntimeNames.String}.Create(default(global::System.ReadOnlySpan<byte>))";
        }

        if (!parameter.HasExplicitDefaultValue || parameter.ExplicitDefaultValue is not { } value || Constant(value) is not { } text)
        {
            return "default";
        }

        return value is string or bool or char && parameter.Type.SpecialType != SpecialType.None ? text : $"({FullName(parameter.Type)})({text})";
    }

    private bool TakesObject(IMethodSymbol method) =>
        method.Parameters.Length > 0 && method.Parameters[0].RefKind == RefKind.None && Converts(_bound, method.Parameters[0].Type);

    private bool Converts(ITypeSymbol from, ITypeSymbol to) => _compilation.ClassifyConversion(from, to) is { IsImplicit: true, IsUserDefined: false };

    private Conversion? Convert(ITypeSymbol type, IEnumerable<AttributeData> attributes, SourcePlace place) => _conversions.Read(type, attributes, place);

    /// <summary>The name of the binding generated for a <c>[LuaObject]</c> class.</summary>
    public static string NestedBinding(ITypeSymbol type) => FullName(type) + "." + RuntimeNames.NestedBinding;

    private void Report(DiagnosticDescriptor rule, SourcePlace place, string message) => _problems.Add(new(rule, place, message));

    // The members read so far, of the objects or of the class object.
    private sealed class Members
    {
        public List<PropertyModel> Properties { get; } = new();

        public List<MethodModel> Methods { get; } = new();

        public MemberSet ToSet() => new(Properties.ToEquatable(), Group(Methods, _ => true));
    }
}
