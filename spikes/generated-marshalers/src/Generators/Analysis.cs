using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Looah.Spikes.Generators;

/// <summary>Symbol → model. Runs in the pipeline's transform steps; nothing here leaks symbols into models.</summary>
internal static class Analysis
{
    public const string Ns = "Looah.Spikes.Interop";

    public static readonly SymbolDisplayFormat TypeFormat = SymbolDisplayFormat.FullyQualifiedFormat
        .AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    private static string Fq(ITypeSymbol t) => t.ToDisplayString(TypeFormat);

    private static bool Is(AttributeData a, string name) => a.AttributeClass?.ToDisplayString() == $"{Ns}.{name}";

    private static AttributeData? Find(ISymbol s, string name) => s.GetAttributes().FirstOrDefault(a => Is(a, name));

    private static T Named<T>(AttributeData a, string name, T fallback)
    {
        foreach (var kv in a.NamedArguments)
            if (kv.Key == name && kv.Value.Value is T v) return v;
        return fallback;
    }

    // ---------------------------------------------------------------- naming

    public static int AssemblyNaming(Compilation c)
    {
        var a = Find(c.Assembly, "LuaNamingPolicyAttribute");
        return a?.ConstructorArguments.FirstOrDefault().Value is int n ? n : 0;
    }

    public static string ApplyNaming(string name, int naming)
    {
        switch (naming)
        {
            case 1:
                return name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name.Substring(1);
            case 2:
                var sb = new StringBuilder();
                for (var i = 0; i < name.Length; i++)
                {
                    var ch = name[i];
                    if (char.IsUpper(ch))
                    {
                        if (i > 0 && (char.IsLower(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1])))) sb.Append('_');
                        sb.Append(char.ToLowerInvariant(ch));
                    }
                    else
                    {
                        sb.Append(ch);
                    }
                }

                return sb.ToString();
            default:
                return name;
        }
    }

    // ---------------------------------------------------------------- conversions

    /// <summary>Classifies a member type. Unknown types become <see cref="ConvKind.Unresolved"/>, settled later against views and assembly marshalers.</summary>
    public static Conv Classify(ITypeSymbol type, ImmutableArray<AttributeData> memberAttributes)
    {
        var marshal = memberAttributes.FirstOrDefault(a => Is(a, "LuaMarshalAttribute"));
        if (marshal?.ConstructorArguments.FirstOrDefault().Value is ITypeSymbol m)
            return new Conv(ConvKind.Marshaler, Fq(type), type.Name, Target: Fq(m));

        var nullableRef = type.IsReferenceType && type.NullableAnnotation == NullableAnnotation.Annotated;
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nt)
        {
            var inner = Classify(nt.TypeArguments[0], ImmutableArray<AttributeData>.Empty);
            return inner with { NullableValue = true, Type = Fq(type) };
        }

        var fq = Fq(type);
        var display = type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
        Conv Make(ConvKind k, Conv? element = null, string? target = null) =>
            new(k, fq, display, NullableRef: nullableRef, Element: element, Target: target);

        switch (type.SpecialType)
        {
            case SpecialType.System_Double: return Make(ConvKind.Double);
            case SpecialType.System_Single: return Make(ConvKind.Single);
            case SpecialType.System_Int32: return Make(ConvKind.Int32);
            case SpecialType.System_Int64: return Make(ConvKind.Int64);
            case SpecialType.System_Int16: return Make(ConvKind.Int16);
            case SpecialType.System_Byte: return Make(ConvKind.Byte);
            case SpecialType.System_Boolean: return Make(ConvKind.Boolean);
            case SpecialType.System_String: return Make(ConvKind.String);
        }

        if (type is INamedTypeSymbol { TypeKind: TypeKind.Enum } e)
        {
            var members = e.GetMembers().OfType<IFieldSymbol>()
                .Where(f => f.HasConstantValue)
                .Select(f => new EnumMember(f.Name, Convert.ToString(f.ConstantValue, System.Globalization.CultureInfo.InvariantCulture)!))
                .ToEquatable();
            return new Conv(ConvKind.Enum, fq, display, EnumMembers: members,
                EnumAsName: Find(e, "LuaEnumAsNameAttribute") is not null,
                EnumUnderlying: e.EnumUnderlyingType?.ToDisplayString(TypeFormat) ?? "int");
        }

        if (type is IArrayTypeSymbol { Rank: 1 } arr)
            return Make(ConvKind.Array, Classify(arr.ElementType, ImmutableArray<AttributeData>.Empty).NonNull);

        if (type is INamedTypeSymbol named)
        {
            var def = named.OriginalDefinition.ToDisplayString();
            if (def == "System.Collections.Generic.List<T>")
                return Make(ConvKind.List, Classify(named.TypeArguments[0], ImmutableArray<AttributeData>.Empty).NonNull);
            if (def == "System.Collections.Generic.Dictionary<TKey, TValue>" && named.TypeArguments[0].SpecialType == SpecialType.System_String)
                return Make(ConvKind.Dictionary, Classify(named.TypeArguments[1], ImmutableArray<AttributeData>.Empty).NonNull);
            var plain = named.ToDisplayString();
            if (plain is $"{Ns}.LuaTable" or $"{Ns}.LuaTable?") return Make(ConvKind.LuaTable);
            if (plain == $"{Ns}.LuaValue") return Make(ConvKind.LuaValue);
            if (Find(named, "LuaTableAttribute") is not null) return Make(ConvKind.Shape);
            if (Find(named, "LuaTableViewAttribute") is not null) return Make(ConvKind.TableView);
            if (Find(named, "LuaObjectAttribute") is not null) return Make(ConvKind.Object);
        }

        return Make(ConvKind.Unresolved);
    }

    /// <summary>Settles unresolved types (and assembly-wide marshaler overrides) against the collected maps.</summary>
    public static Conv Resolve(Conv c, Resolution r, List<string> unresolved)
    {
        var bare = c.NonNull.Type;
        foreach (var m in r.Marshalers)
            if (m.From == bare && c.Kind != ConvKind.Marshaler)
                return c with { Kind = ConvKind.Marshaler, Target = m.To };

        if (c.Element is not null)
            c = c with { Element = Resolve(c.Element, r, unresolved) };

        if (c.Kind != ConvKind.Unresolved) return c;
        foreach (var v in r.Views)
            if (v.From == bare) return c with { Kind = ConvKind.View, Target = v.To };
        unresolved.Add(c.Display);
        return c;
    }

    // ---------------------------------------------------------------- shapes

    public static ShapeModel Shape(GeneratorAttributeSyntaxContext ctx, CancellationToken ct)
    {
        var type = (INamedTypeSymbol)ctx.TargetSymbol;
        var attr = ctx.Attributes[0];
        var diags = new List<Diag>();
        CheckPartial(ctx, type, diags);

        var naming = Named(attr, "Naming", -1);
        if (naming < 0) naming = AssemblyNaming(ctx.SemanticModel.Compilation);
        var unknown = (Unknown)Named(attr, "UnknownKeys", 0);

        var props = type.GetMembers().OfType<IPropertySymbol>()
            .Where(p => !p.IsStatic && !p.IsIndexer && p.DeclaredAccessibility == Accessibility.Public && p.GetMethod is not null && !p.IsImplicitlyDeclared && p.Name != "EqualityContract")
            .ToList();

        // Constructor: the public one with the most parameters that all match properties (a positional record's primary ctor).
        var ctor = type.InstanceConstructors
            .Where(c => c.DeclaredAccessibility == Accessibility.Public && c.Parameters.Length > 0 &&
                        c.Parameters.All(p => props.Any(pr => string.Equals(pr.Name, p.Name, StringComparison.OrdinalIgnoreCase))) &&
                        !(c.Parameters.Length == 1 && SymbolEqualityComparer.Default.Equals(c.Parameters[0].Type, type)))
            .OrderByDescending(c => c.Parameters.Length)
            .FirstOrDefault();

        var members = new List<ShapeMember>();
        foreach (var p in props)
        {
            ct.ThrowIfCancellationRequested();
            var ctorIndex = ctor is null ? -1 : ctor.Parameters.IndexOf(ctor.Parameters.FirstOrDefault(cp => string.Equals(cp.Name, p.Name, StringComparison.OrdinalIgnoreCase))!);
            var attrs = p.GetAttributes();
            var isExtra = attrs.Any(a => Is(a, "LuaExtraAttribute"));
            var key = attrs.FirstOrDefault(a => Is(a, "LuaNameAttribute"))?.ConstructorArguments.FirstOrDefault().Value as string ?? ApplyNaming(p.Name, naming);
            var conv = Classify(p.Type, attrs);
            var settable = p.SetMethod is { IsInitOnly: false } && p.SetMethod.DeclaredAccessibility == Accessibility.Public;
            var canInit = p.SetMethod is not null;
            if (!settable && !canInit && ctorIndex < 0) continue; // computed, read-only: output-only members aren't part of the shape
            var requiredByCtor = ctorIndex >= 0 && !ctor!.Parameters[ctorIndex].HasExplicitDefaultValue && !conv.NullableRef && !conv.NullableValue;
            if (isExtra)
            {
                if (conv.Kind != ConvKind.LuaTable) diags.Add(new("LUA004", $"[LuaExtra] member '{p.Name}' must be a LuaTable", DiagLocation.From(p.Locations.FirstOrDefault())));
                if (unknown != Unknown.Capture) diags.Add(new("LUA004", $"[LuaExtra] member '{p.Name}' needs UnknownKeys = Capture", DiagLocation.From(p.Locations.FirstOrDefault())));
            }

            members.Add(new ShapeMember(p.Name, key, conv, p.IsRequired || requiredByCtor, ctorIndex, settable, isExtra));
        }

        if (unknown == Unknown.Capture && !members.Any(m => m.IsExtra))
            diags.Add(new("LUA004", $"'{type.Name}' uses UnknownKeys = Capture but has no [LuaExtra] LuaTable member", DiagLocation.From(type.Locations.FirstOrDefault())));
        if (ctor is null && !type.IsValueType && !type.InstanceConstructors.Any(c => c.Parameters.Length == 0 && c.DeclaredAccessibility == Accessibility.Public))
            diags.Add(new("LUA005", $"'{type.Name}' needs a public parameterless constructor or a constructor whose parameters match its properties", DiagLocation.From(type.Locations.FirstOrDefault())));

        return new ShapeModel(
            Namespace(type), type.Name, Keyword(type), Fq(type), type.IsValueType,
            members.ToEquatable(), ctor?.Parameters.Length ?? 0, unknown, diags.ToEquatable());
    }

    // ---------------------------------------------------------------- table views

    public static TableViewModel TableView(GeneratorAttributeSyntaxContext ctx, CancellationToken ct)
    {
        var type = (INamedTypeSymbol)ctx.TargetSymbol;
        var diags = new List<Diag>();
        CheckPartial(ctx, type, diags);
        var naming = Named(ctx.Attributes[0], "Naming", -1);
        if (naming < 0) naming = AssemblyNaming(ctx.SemanticModel.Compilation);
        var members = new List<ViewMember>();
        foreach (var p in type.GetMembers().OfType<IPropertySymbol>())
        {
            if (!p.IsPartialDefinition) continue;
            var attrs = p.GetAttributes();
            var key = attrs.FirstOrDefault(a => Is(a, "LuaNameAttribute"))?.ConstructorArguments.FirstOrDefault().Value as string ?? ApplyNaming(p.Name, naming);
            members.Add(new ViewMember(p.Name, key, Classify(p.Type, attrs), p.SetMethod is not null));
        }

        return new TableViewModel(Namespace(type), type.Name, Fq(type), members.ToEquatable(), diags.ToEquatable());
    }

    // ---------------------------------------------------------------- objects

    public static ObjectModel Object(GeneratorAttributeSyntaxContext ctx, CancellationToken ct)
    {
        var type = (INamedTypeSymbol)ctx.TargetSymbol;
        var attr = ctx.Attributes[0];
        var isView = Is(attr, "LuaViewAttribute");
        var diags = new List<Diag>();
        CheckPartial(ctx, type, diags);
        var target = isView ? attr.ConstructorArguments.FirstOrDefault().Value as INamedTypeSymbol ?? type : type;
        var dispatch = Named(attr, "Dispatch", 0);
        var typeFq = Fq(type);

        var props = new Dictionary<string, (Conv Conv, string? Get, string? Set)>();
        var groups = new Dictionary<string, List<Overload>>();
        var metas = new List<Metamethod>();

        foreach (var member in type.GetMembers())
        {
            ct.ThrowIfCancellationRequested();
            var attrs = member.GetAttributes();
            var luaMember = attrs.FirstOrDefault(a => Is(a, "LuaMemberAttribute"));
            var luaProp = attrs.FirstOrDefault(a => Is(a, "LuaPropertyAttribute"));
            var luaMeta = attrs.FirstOrDefault(a => Is(a, "LuaMetamethodAttribute"));

            if (luaMeta is not null && member is IMethodSymbol mm)
            {
                if (!mm.IsStatic)
                {
                    diags.Add(new("LUA006", $"metamethod '{mm.Name}' must be static", DiagLocation.From(mm.Locations.FirstOrDefault())));
                    continue;
                }

                var evt = MetaEvent((int)luaMeta.ConstructorArguments[0].Value!);
                metas.Add(new Metamethod(evt, $"{typeFq}.{mm.Name}",
                    mm.Parameters.Select(p => Classify(p.Type, p.GetAttributes())).ToEquatable(),
                    mm.ReturnsVoid ? null : Classify(mm.ReturnType, mm.GetReturnTypeAttributes())));
                continue;
            }

            if (!isView && luaMember is not null)
            {
                var name = luaMember.ConstructorArguments.FirstOrDefault().Value as string ?? member.Name;
                switch (member)
                {
                    case IPropertySymbol p:
                        props[name] = (Classify(p.Type, attrs),
                            p.GetMethod is { DeclaredAccessibility: Accessibility.Public } ? $"self.{p.Name}" : null,
                            p.SetMethod is { DeclaredAccessibility: Accessibility.Public, IsInitOnly: false } ? $"self.{p.Name} = {{0}};" : null);
                        break;
                    case IFieldSymbol f:
                        props[name] = (Classify(f.Type, attrs), $"self.{f.Name}", f.IsReadOnly ? null : $"self.{f.Name} = {{0}};");
                        break;
                    case IMethodSymbol m when !m.IsStatic:
                        Add(groups, name, new Overload($"self.{m.Name}({{0}})",
                            m.Parameters.Select(p => Classify(p.Type, p.GetAttributes())).ToEquatable(),
                            m.ReturnsVoid ? null : Classify(m.ReturnType, m.GetReturnTypeAttributes())));
                        break;
                }

                continue;
            }

            if (isView && member is IMethodSymbol vm && vm.IsStatic && vm.Parameters.Length > 0 &&
                SymbolEqualityComparer.Default.Equals(vm.Parameters[0].Type, target))
            {
                if (luaProp is not null)
                {
                    var name = (string)luaProp.ConstructorArguments[0].Value!;
                    props.TryGetValue(name, out var existing);
                    if (vm.Parameters.Length == 1 && !vm.ReturnsVoid)
                        props[name] = (Classify(vm.ReturnType, vm.GetReturnTypeAttributes()), $"{typeFq}.{vm.Name}(self)", existing.Set);
                    else if (vm.Parameters.Length == 2 && vm.ReturnsVoid)
                        props[name] = (existing.Conv ?? Classify(vm.Parameters[1].Type, vm.Parameters[1].GetAttributes()), existing.Get, $"{typeFq}.{vm.Name}(self, {{0}});");
                    else
                        diags.Add(new("LUA007", $"[LuaProperty] '{vm.Name}' must be 'T Get(Target)' or 'void Set(Target, T)'", DiagLocation.From(vm.Locations.FirstOrDefault())));
                }
                else if (luaMember is not null)
                {
                    var name = luaMember.ConstructorArguments.FirstOrDefault().Value as string ?? vm.Name;
                    Add(groups, name, new Overload($"{typeFq}.{vm.Name}(self{{1}}{{0}})",
                        vm.Parameters.Skip(1).Select(p => Classify(p.Type, p.GetAttributes())).ToEquatable(),
                        vm.ReturnsVoid ? null : Classify(vm.ReturnType, vm.GetReturnTypeAttributes())));
                }
            }
        }

        // Same-arity overloads must be distinguishable by argument tags (task 6.2).
        foreach (var g in groups)
        {
            foreach (var arity in g.Value.GroupBy(o => o.Params.Length).Where(x => x.Count() > 1))
            {
                var sigs = arity.Select(o => string.Join(",", o.Params.Select(Emitter.TagClass))).ToList();
                if (sigs.Distinct().Count() != sigs.Count)
                    diags.Add(new("LUA003", $"overloads of '{g.Key}' with {arity.Key} argument(s) can't be told apart by Lua type", DiagLocation.From(type.Locations.FirstOrDefault())));
            }
        }

        return new ObjectModel(
            Namespace(type), type.Name, type.IsStatic ? "static partial class" : "partial class", typeFq,
            Fq(target), target.Name, isView, dispatch,
            props.Select(kv => new LuaProp(kv.Key, kv.Value.Conv, kv.Value.Get, kv.Value.Set)).ToEquatable(),
            groups.Select(kv => new MethodGroup(kv.Key, kv.Value.ToEquatable())).ToEquatable(),
            metas.ToEquatable(), diags.ToEquatable());
    }

    private static void Add(Dictionary<string, List<Overload>> groups, string name, Overload o)
    {
        if (!groups.TryGetValue(name, out var list)) groups[name] = list = [];
        list.Add(o);
    }

    private static string MetaEvent(int kind) => kind switch
    {
        0 => "__tostring",
        1 => "__eq",
        2 => "__lt",
        3 => "__le",
        4 => "__add",
        5 => "__sub",
        6 => "__mul",
        7 => "__div",
        8 => "__unm",
        9 => "__len",
        10 => "__call",
        _ => "__concat",
    };

    // ---------------------------------------------------------------- shared

    private static void CheckPartial(GeneratorAttributeSyntaxContext ctx, INamedTypeSymbol type, List<Diag> diags)
    {
        if (ctx.TargetNode is TypeDeclarationSyntax decl && !decl.Modifiers.Any(m => m.ValueText == "partial"))
            diags.Add(new("LUA002", $"'{type.Name}' must be partial", DiagLocation.From(decl.Identifier.GetLocation())));
        if (type.ContainingType is not null)
            diags.Add(new("LUA002", $"'{type.Name}' must not be nested", DiagLocation.From(type.Locations.FirstOrDefault())));
    }

    private static string Namespace(INamedTypeSymbol t) =>
        t.ContainingNamespace.IsGlobalNamespace ? "" : t.ContainingNamespace.ToDisplayString();

    private static string Keyword(INamedTypeSymbol t) => (t.IsRecord, t.IsValueType) switch
    {
        (true, true) => "record struct",
        (true, false) => "record",
        (false, true) => "struct",
        _ => "class",
    };

    public static Resolution ReadResolution(Compilation c, ImmutableArray<TypeMapping> views)
    {
        var marshalers = new List<TypeMapping>();
        foreach (var a in c.Assembly.GetAttributes())
        {
            if (!Is(a, "LuaMarshalerAttribute") || a.ConstructorArguments.FirstOrDefault().Value is not INamedTypeSymbol m) continue;
            var iface = m.AllInterfaces.FirstOrDefault(i => i.OriginalDefinition.ToDisplayString() == $"{Ns}.ILuaMarshaler<T>");
            if (iface is not null) marshalers.Add(new TypeMapping(Fq(iface.TypeArguments[0]), Fq(m)));
        }

        marshalers.Sort();
        return new Resolution(views.Sort().ToEquatable(), marshalers.ToEquatable());
    }
}
