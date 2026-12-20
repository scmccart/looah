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
        var asView = memberAttributes.Any(a => Is(a, "LuaCollectionViewAttribute"));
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
            case SpecialType.System_Char: return Make(ConvKind.Char);
        }

        if (type is INamedTypeSymbol { TypeKind: TypeKind.Delegate, DelegateInvokeMethod: { } invoke })
        {
            return new Conv(ConvKind.Delegate, fq, display, NullableRef: nullableRef,
                DelegateParams: invoke.Parameters.Select(p => Classify(p.Type, ImmutableArray<AttributeData>.Empty)).ToEquatable(),
                DelegateReturn: invoke.ReturnsVoid ? null : Classify(invoke.ReturnType, ImmutableArray<AttributeData>.Empty));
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
            return Make(asView ? ConvKind.ListView : ConvKind.Array, Classify(arr.ElementType, ImmutableArray<AttributeData>.Empty).NonNull);

        if (type is INamedTypeSymbol named)
        {
            var def = named.OriginalDefinition.ToDisplayString();
            if (def == "System.Collections.Generic.List<T>")
                return Make(asView ? ConvKind.ListView : ConvKind.List, Classify(named.TypeArguments[0], ImmutableArray<AttributeData>.Empty).NonNull);
            if (def == "System.Collections.Generic.Dictionary<TKey, TValue>" && named.TypeArguments[0].SpecialType == SpecialType.System_String)
                return Make(asView ? ConvKind.DictView : ConvKind.Dictionary, Classify(named.TypeArguments[1], ImmutableArray<AttributeData>.Empty).NonNull);
            // Interfaces can't be copied into without picking a concrete type, so they cross as views.
            if (def is "System.Collections.Generic.IList<T>")
                return Make(ConvKind.ListView, Classify(named.TypeArguments[0], ImmutableArray<AttributeData>.Empty).NonNull);
            if (def is "System.Collections.Generic.IDictionary<TKey, TValue>" && named.TypeArguments[0].SpecialType == SpecialType.System_String)
                return Make(ConvKind.DictView, Classify(named.TypeArguments[1], ImmutableArray<AttributeData>.Empty).NonNull);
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
        if (c.Kind == ConvKind.Delegate)
            c = c with
            {
                DelegateParams = c.DelegateParams.Select(p => Resolve(p, r, unresolved)).ToEquatable(),
                DelegateReturn = c.DelegateReturn is null ? null : Resolve(c.DelegateReturn, r, unresolved),
            };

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
        var staticProps = new Dictionary<string, (Conv Conv, string? Get, string? Set)>();
        var groups = new Dictionary<string, List<Overload>>();
        var statics = new Dictionary<string, List<Overload>>();
        var metas = new List<Metamethod>();
        var identity = Named(attr, "Identity", true);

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
                    {
                        var owner = p.IsStatic ? typeFq : "self";
                        (p.IsStatic ? staticProps : props)[name] = (Classify(p.Type, attrs),
                            p.GetMethod is { DeclaredAccessibility: Accessibility.Public } ? $"{owner}.{p.Name}" : null,
                            p.SetMethod is { DeclaredAccessibility: Accessibility.Public, IsInitOnly: false } ? $"{owner}.{p.Name} = {{0}};" : null);
                        break;
                    }

                    case IFieldSymbol f:
                    {
                        var owner = f.IsStatic ? typeFq : "self";
                        (f.IsStatic ? staticProps : props)[name] = (Classify(f.Type, attrs), $"{owner}.{f.Name}",
                            f.IsReadOnly || f.IsConst ? null : $"{owner}.{f.Name} = {{0}};");
                        break;
                    }

                    case IEventSymbol ev:
                    {
                        // Events become add_<name>/remove_<name>, mirroring .NET's accessors; the delegate cache makes remove work.
                        var conv = Classify(ev.Type, ImmutableArray<AttributeData>.Empty);
                        if (conv.Kind != ConvKind.Delegate) break;
                        var ps = new[] { new Param(conv) }.ToEquatable();
                        Add(groups, "add_" + name, new Overload($"self.{ev.Name} += {{0}}", ps, null));
                        Add(groups, "remove_" + name, new Overload($"self.{ev.Name} -= {{0}}", ps, null));
                        break;
                    }

                    case IMethodSymbol { MethodKind: MethodKind.Constructor } c:
                        Add(statics, luaMember.ConstructorArguments.FirstOrDefault().Value as string ?? "new",
                            new Overload($"new {typeFq}({{0}})", Params(c, diags), Classify(type, ImmutableArray<AttributeData>.Empty)));
                        break;
                    case IMethodSymbol m when m.IsGenericMethod:
                        AddGeneric(m, name, m.IsStatic ? statics : groups, m.IsStatic ? typeFq : "self", diags);
                        break;
                    case IMethodSymbol m:
                        Add(m.IsStatic ? statics : groups, name, new Overload(
                            m.IsStatic ? $"{typeFq}.{m.Name}({{0}})" : $"self.{m.Name}({{0}})",
                            Params(m, diags),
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
                        Params(vm, diags, skip: 1),
                        vm.ReturnsVoid ? null : Classify(vm.ReturnType, vm.GetReturnTypeAttributes())));
                }
            }
        }

        // Overloads Lua can't tell apart (design D1): at some argument count both accept, every argument has the same tag class.
        foreach (var g in groups.Concat(statics))
        {
            var reported = false;
            for (var i = 0; i < g.Value.Count && !reported; i++)
            for (var j = i + 1; j < g.Value.Count && !reported; j++)
            {
                var n = Collide(g.Value[i], g.Value[j]);
                if (n < 0) continue;
                diags.Add(new("LUA003", $"overloads of '{g.Key}' with {n} argument(s) can't be told apart by Lua type", DiagLocation.From(type.Locations.FirstOrDefault())));
                reported = true;
            }
        }

        return new ObjectModel(
            Namespace(type), type.Name, type.IsStatic ? "static partial class" : "partial class", typeFq,
            Fq(target), target.Name, isView, dispatch,
            props.Select(kv => new LuaProp(kv.Key, kv.Value.Conv, kv.Value.Get, kv.Value.Set)).ToEquatable(),
            groups.Select(kv => new MethodGroup(kv.Key, kv.Value.ToEquatable())).ToEquatable(),
            metas.ToEquatable(), diags.ToEquatable(),
            statics.Select(kv => new MethodGroup(kv.Key, kv.Value.ToEquatable())).ToEquatable(),
            staticProps.Select(kv => new LuaProp(kv.Key, kv.Value.Conv, kv.Value.Get, kv.Value.Set)).ToEquatable(),
            identity);
    }

    /// <summary>The first argument count at which two overloads accept the same tags, or -1.</summary>
    private static int Collide(Overload x, Overload y)
    {
        var (xMin, xMax) = Arity(x);
        var (yMin, yMax) = Arity(y);
        var xs = Tags(x);
        var ys = Tags(y);
        var top = Math.Max(xs.Count, ys.Count) + 1;
        for (var n = Math.Max(xMin, yMin); n <= Math.Min(Math.Min(xMax, yMax), top); n++)
        {
            var same = true;
            for (var k = 0; k < n && same; k++) same = TagAt(xs, k) == TagAt(ys, k);
            if (same) return n;
        }

        return -1;

        static List<string> Tags(Overload o) => o.Params.Where(p => p.Mode != ParamMode.Out).Select(Emitter.ParamTag).ToList();

        // Past the fixed parameters, a params tail repeats its element's tag.
        static string TagAt(List<string> tags, int k) => k < tags.Count ? tags[k] : tags.Count > 0 ? tags[tags.Count - 1] : "";
    }

    /// <summary>The range of Lua argument counts an overload accepts (optional parameters and <c>params</c> widen it).</summary>
    public static (int Min, int Max) Arity(Overload o)
    {
        int min = 0, max = 0;
        foreach (var p in o.Params)
        {
            switch (p.Mode)
            {
                case ParamMode.Out:
                    break;
                case ParamMode.ParamsArray:
                case ParamMode.ParamsSpan:
                    max = int.MaxValue;
                    break;
                default:
                    if (max != int.MaxValue) max++;
                    if (p.Default is null) min++;
                    break;
            }
        }

        return (min, max);
    }

    /// <summary>Parameters of a Lua-callable method (design D4).</summary>
    private static EquatableArray<Param> Params(IMethodSymbol m, List<Diag> diags, int skip = 0) =>
        m.Parameters.Skip(skip).Select(p => ParamOf(p, m, diags)).ToEquatable();

    private static Param ParamOf(IParameterSymbol p, IMethodSymbol m, List<Diag> diags)
    {
        var attrs = p.GetAttributes();
        if (p.Type is INamedTypeSymbol { IsGenericType: true } span &&
            span.OriginalDefinition.ToDisplayString() is "System.Span<T>" or "System.ReadOnlySpan<T>")
        {
            var elem = Classify(span.TypeArguments[0], ImmutableArray<AttributeData>.Empty).NonNull;
            var ro = span.Name == "ReadOnlySpan";
            if (p.IsParamsCollection && ro) return new Param(elem, ParamMode.ParamsSpan);
            if (p.IsParamsCollection) diags.Add(new("LUA103", $"'{m.Name}': params Span<T> is not supported; use params ReadOnlySpan<T>", DiagLocation.From(m.Locations.FirstOrDefault())));
            return new Param(elem, ro ? ParamMode.ReadOnlySpan : ParamMode.Span);
        }

        if (p.IsParamsArray && p.Type is IArrayTypeSymbol pa)
            return new Param(Classify(pa.ElementType, ImmutableArray<AttributeData>.Empty).NonNull, ParamMode.ParamsArray);
        if (p.IsParamsCollection)
            diags.Add(new("LUA103", $"'{m.Name}': params collections other than T[] and ReadOnlySpan<T> are not supported", DiagLocation.From(m.Locations.FirstOrDefault())));

        var conv = Classify(p.Type, attrs);
        switch (p.RefKind)
        {
            case RefKind.Out:
                return new Param(conv, ParamMode.Out);
            case RefKind.Ref:
                return new Param(conv, ParamMode.Ref);
            case RefKind.In or RefKind.RefReadOnlyParameter:
                break;
        }

        return new Param(conv, ParamMode.In, p.HasExplicitDefaultValue ? DefaultLiteral(p) : null);
    }

    /// <summary>The C# expression for an optional parameter's compile-time default.</summary>
    private static string DefaultLiteral(IParameterSymbol p)
    {
        var t = Fq(p.Type);
        var v = p.ExplicitDefaultValue;
        if (v is null) return $"default({t})!";
        if (p.Type.TypeKind == TypeKind.Enum) return $"({t})({Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatPrimitive(v, false, false)})";
        return $"({t})({Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatPrimitive(v, true, false)})";
    }

    /// <summary>One overload per <c>[LuaGeneric]</c> instantiation, selected by a leading type argument (design D2).</summary>
    private static void AddGeneric(IMethodSymbol m, string name, Dictionary<string, List<Overload>> into, string owner, List<Diag> diags)
    {
        var regs = m.GetAttributes().Where(a => Is(a, "LuaGenericAttribute")).ToList();
        if (regs.Count == 0)
        {
            diags.Add(new("LUA102", $"generic method '{m.Name}' needs [LuaGeneric(typeof(...))] for each instantiation Lua may call", DiagLocation.From(m.Locations.FirstOrDefault())));
            return;
        }

        foreach (var reg in regs)
        {
            var types = reg.ConstructorArguments.FirstOrDefault().Values.Select(v => v.Value).OfType<ITypeSymbol>().ToArray();
            if (types.Length != m.TypeParameters.Length)
            {
                diags.Add(new("LUA102", $"[LuaGeneric] on '{m.Name}' gives {types.Length} type argument(s), the method has {m.TypeParameters.Length}", DiagLocation.From(m.Locations.FirstOrDefault())));
                continue;
            }

            var closed = m.Construct(types);
            var tokens = types.Select(t => new Param(new Conv(ConvKind.LuaValue, "", ""), ParamMode.TypeToken, Token: TypeToken(t)));
            var typeArgs = string.Join(", ", types.Select(Fq));
            Add(into, name, new Overload($"{owner}.{m.Name}<{typeArgs}>({{0}})",
                tokens.Concat(closed.Parameters.Select(p => ParamOf(p, closed, diags))).ToEquatable(),
                closed.ReturnsVoid ? null : Classify(closed.ReturnType, closed.GetReturnTypeAttributes())));
        }
    }

    /// <summary>The name Lua uses for a type argument: the C# keyword for primitives, else the type's simple name.</summary>
    public static string TypeToken(ITypeSymbol t) => t.SpecialType switch
    {
        SpecialType.System_Int32 => "int",
        SpecialType.System_Int64 => "long",
        SpecialType.System_Double => "double",
        SpecialType.System_Single => "float",
        SpecialType.System_Boolean => "bool",
        SpecialType.System_String => "string",
        _ => t.Name,
    };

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
        11 => "__concat",
        _ => "__gc",
    };

    // ---------------------------------------------------------------- enums

    public static EnumModel Enum(GeneratorAttributeSyntaxContext ctx, CancellationToken ct)
    {
        var e = (INamedTypeSymbol)ctx.TargetSymbol;
        var c = Classify(e, ImmutableArray<AttributeData>.Empty);
        return new EnumModel(Namespace(e), e.Name, Fq(e), c.EnumAsName, c.EnumUnderlying ?? "int", c.EnumMembers);
    }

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
