using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Looah.Generators.Tests;

/// <summary>Writes the public types of the shipped assemblies as C# declarations without bodies.</summary>
internal static class PublicApi
{
    private const SymbolDisplayMiscellaneousOptions Names =
        SymbolDisplayMiscellaneousOptions.UseSpecialTypes
        | SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers
        | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier;

    private static readonly SymbolDisplayFormat _type = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypes,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters | SymbolDisplayGenericsOptions.IncludeVariance,
        miscellaneousOptions: Names);

    private static readonly SymbolDisplayFormat _nameOnly = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameOnly,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters | SymbolDisplayGenericsOptions.IncludeVariance,
        miscellaneousOptions: Names);

    private static readonly SymbolDisplayFormat _member = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypes,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters | SymbolDisplayGenericsOptions.IncludeTypeConstraints,
        memberOptions: SymbolDisplayMemberOptions.IncludeModifiers | SymbolDisplayMemberOptions.IncludeType | SymbolDisplayMemberOptions.IncludeRef
            | SymbolDisplayMemberOptions.IncludeParameters | SymbolDisplayMemberOptions.IncludeConstantValue,
        parameterOptions: SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeName | SymbolDisplayParameterOptions.IncludeModifiers
            | SymbolDisplayParameterOptions.IncludeDefaultValue | SymbolDisplayParameterOptions.IncludeExtensionThis,
        propertyStyle: SymbolDisplayPropertyStyle.ShowReadWriteDescriptor,
        miscellaneousOptions: Names);

    // The attributes that a caller or the compiler goes by.
    private static readonly HashSet<string> _attributes =
    [
        "AttributeUsageAttribute", "DoesNotReturnAttribute", "EditorBrowsableAttribute", "ExperimentalAttribute", "FlagsAttribute",
        "MaybeNullAttribute", "MaybeNullWhenAttribute", "NotNullAttribute", "NotNullWhenAttribute", "ObsoleteAttribute",
        "RequiresDynamicCodeAttribute", "RequiresUnreferencedCodeAttribute",
    ];

    private static readonly Assembly[] _shipped = [typeof(LuaEngine).Assembly, typeof(LuaLibraries).Assembly, typeof(LuaIlCompiler).Assembly];

    /// <summary>Each public type's name, such as <c>LuaTable.Enumerator</c>, and its declaration.</summary>
    public static SortedDictionary<string, string> Types()
    {
        var references = _shipped.Select(a => MetadataReference.CreateFromFile(a.Location)).ToList();
        var compilation = CSharpCompilation.Create("api", references: [.. references, .. Generation.LoadedReferences()]);
        var types = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var reference in references)
        {
            AddPublic(((IAssemblySymbol)compilation.GetAssemblyOrModuleSymbol(reference)!).GlobalNamespace, types);
        }

        return types;
    }

    /// <summary>What the XML documentation of each public type and member says, by its documentation ID.</summary>
    public static IEnumerable<KeyValuePair<string, string>> Documentation()
    {
        var references = _shipped.Select(a => MetadataReference.CreateFromFile(a.Location)).ToList();
        var compilation = CSharpCompilation.Create("api", references: [.. references, .. Generation.LoadedReferences()]);
        foreach (var (assembly, reference) in _shipped.Zip(references))
        {
            var visible = new HashSet<string>();
            AddIds(((IAssemblySymbol)compilation.GetAssemblyOrModuleSymbol(reference)!).GlobalNamespace, visible);
            foreach (var member in XDocument.Load(Path.ChangeExtension(assembly.Location, ".xml")).Descendants("member"))
            {
                if (visible.Contains(member.Attribute("name")!.Value))
                {
                    yield return new(member.Attribute("name")!.Value, member.Value);
                }
            }
        }

        static void AddIds(INamespaceOrTypeSymbol container, HashSet<string> ids)
        {
            foreach (var member in container.GetMembers())
            {
                if (member is INamespaceSymbol || IsVisible(member) || member is INamedTypeSymbol { IsExtension: true })
                {
                    ids.Add(member.GetDocumentationCommentId() ?? "");
                    if (member is INamespaceOrTypeSymbol inner)
                    {
                        AddIds(inner, ids);
                    }
                }
            }
        }
    }

    private static void AddPublic(INamespaceOrTypeSymbol container,SortedDictionary<string, string> types)
    {
        foreach (var member in container.GetMembers())
        {
            if (member is INamespaceSymbol inner)
            {
                AddPublic(inner, types);
            }
            else if (member is INamedTypeSymbol { IsExtension: false } type && IsVisible(type))
            {
                types.Add(type.ToDisplayString(_type), Declare(type));
                AddPublic(type, types);
            }
        }
    }

    private static string Declare(INamedTypeSymbol type)
    {
        if (type.TypeKind == TypeKind.Delegate)
        {
            var invoke = type.DelegateInvokeMethod!;
            var signature = invoke.ToDisplayString(_member);
            return Attributes(type, "\n") + "public delegate " + signature[(signature.IndexOf(' ') + 1)..].Replace("Invoke(", type.ToDisplayString(_type) + "(") + ";\n";
        }

        // A record struct is only known by the operators the compiler wrote.
        var isRecord = type.IsRecord || (type.TypeKind == TypeKind.Struct && type.GetMembers("op_Equality").Any(IsCompilerGenerated));
        var defaults = Defaults(type);
        var text = new StringBuilder(Attributes(type, "\n")).Append("public ");
        text.Append(type switch
        {
            { TypeKind: TypeKind.Interface or TypeKind.Enum or TypeKind.Struct } => "",
            { IsStatic: true } => "static ",
            { IsAbstract: true } => "abstract ",
            { IsSealed: true } => "sealed ",
            _ => "",
        });
        if (type.TypeKind == TypeKind.Struct)
        {
            text.Append(type.IsReadOnly ? "readonly " : "").Append(type.IsRefLikeType ? "ref " : "");
        }

        text.Append(isRecord ? "record " : "")
            .Append(type.TypeKind switch
            {
                TypeKind.Interface => "interface ",
                TypeKind.Enum => "enum ",
                TypeKind.Struct => "struct ",
                _ => isRecord ? "" : "class ",
            })
            .Append(type.ToDisplayString(_nameOnly));

        var bases = new List<string>();
        if (type.TypeKind == TypeKind.Enum)
        {
            if (type.EnumUnderlyingType!.SpecialType != SpecialType.System_Int32)
            {
                bases.Add(type.EnumUnderlyingType.ToDisplayString(_type));
            }
        }
        else
        {
            if (type.BaseType is { SpecialType: not (SpecialType.System_Object or SpecialType.System_ValueType) } parent)
            {
                bases.Add(parent.ToDisplayString(_type));
            }

            bases.AddRange(type.Interfaces.Where(i => i.DeclaredAccessibility == Accessibility.Public).Select(i => i.ToDisplayString(_type)));
        }

        text.Append(bases.Count > 0 ? " : " + string.Join(", ", bases) : "").Append(Constraints(type)).Append("\n{\n");
        if (type is { TypeKind: TypeKind.Class, IsStatic: false } && !type.InstanceConstructors.Any(IsVisible))
        {
            text.Append("    // No public or protected constructor.\n");
        }

        foreach (var member in type.GetMembers().Where(IsShown).OrderBy(Kind))
        {
            text.Append("    ");
            if (type.TypeKind == TypeKind.Enum)
            {
                text.Append(member.Name).Append(" = ").Append(((IFieldSymbol)member).ConstantValue).Append(",\n");
                continue;
            }

            text.Append(Attributes(member, " "));
            if (type.TypeKind != TypeKind.Interface)
            {
                text.Append(member.DeclaredAccessibility == Accessibility.Public ? "public " : "protected ");
            }

            else if (member.IsStatic)
            {
                text.Append(member.IsAbstract ? "static abstract " : "static ");   // the format leaves out an interface's modifiers
            }

            AppendMember(member);
        }

        foreach (var extension in type.GetTypeMembers().Where(t => t.IsExtension))
        {
            text.Append("    extension(").Append(extension.ExtensionParameter!.ToDisplayString(_member)).Append(")\n    {\n");
            foreach (var member in extension.GetMembers().Where(IsShown))
            {
                text.Append("        ").Append(Attributes(member, " ")).Append("public ");
                AppendMember(member);
            }

            text.Append("    }\n");
        }

        return text.Append("}\n").ToString();

        void AppendMember(ISymbol member)
        {
            var line = member.ToDisplayString(_member);
            foreach (var parameter in (member as IMethodSymbol)?.Parameters ?? [])
            {
                if (Attributes(parameter, " ") is { Length: > 0 } attributes)
                {
                    var plain = parameter.ToDisplayString(_member);
                    line = line.Replace(plain, attributes + plain);
                }
            }

            text.Append(line).Append(defaults.GetValueOrDefault(member.Name)).Append(line.EndsWith('}') && !defaults.ContainsKey(member.Name) ? "\n" : ";\n");
        }
    }

    // What an options type's properties are when a host sets none, as " = 200" by name.
    private static Dictionary<string, string> Defaults(INamedTypeSymbol type)
    {
        var defaults = new Dictionary<string, string>();
        if (type.Name.EndsWith("Options", StringComparison.Ordinal))
        {
            var loaded = _shipped.Select(a => a.GetType(type.ToDisplayString())).Single(t => t is not null)!;
            var options = Activator.CreateInstance(loaded);
            foreach (var property in loaded.GetProperties())
            {
                if (property.GetValue(options) is { } value && (value is bool || value.GetType().IsPrimitive))
                {
                    defaults.Add(property.Name, " = " + (value is bool on ? (on ? "true" : "false") : Convert.ToString(value, CultureInfo.InvariantCulture)));
                }
            }
        }

        return defaults;
    }

    private static string Attributes(ISymbol symbol, string end)
    {
        var text = new StringBuilder();
        foreach (var attribute in symbol.GetAttributes().Where(a => _attributes.Contains(a.AttributeClass!.Name)))
        {
            var arguments = attribute.ConstructorArguments.Select(Shown).Concat(attribute.NamedArguments.Select(a => $"{a.Key} = {Shown(a.Value)}")).ToList();
            text.Append('[').Append(attribute.AttributeClass!.Name[..^"Attribute".Length])
                .Append(arguments.Count > 0 ? $"({string.Join(", ", arguments)})" : "").Append(']').Append(end);
        }

        return text.ToString();

        // An enum's value without its namespace: AttributeTargets.Class.
        static string Shown(TypedConstant value) => value.Kind == TypedConstantKind.Enum
            ? string.Join(" | ", value.ToCSharpString().Split(" | ").Select(v => string.Join('.', v.Split('.')[^2..])))
            : value.ToCSharpString();
    }

    private static bool IsCompilerGenerated(ISymbol member) =>
        member.GetAttributes().Any(a => a.AttributeClass?.Name == nameof(CompilerGeneratedAttribute));

    // With the constraints only: a type's own format has none in a name.
    private static string Constraints(INamedTypeSymbol type)
    {
        var full = type.ToDisplayString(_type.WithGenericsOptions(
            SymbolDisplayGenericsOptions.IncludeTypeParameters | SymbolDisplayGenericsOptions.IncludeTypeConstraints));
        var where = full.IndexOf(" where ", StringComparison.Ordinal);
        return where < 0 ? "" : full[where..];
    }

    private static bool IsVisible(ISymbol symbol) =>
        symbol.DeclaredAccessibility is Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal;

    private static bool IsShown(ISymbol member)
    {
        // Of what the compiler writes for a record, all have the same but Deconstruct.
        if (!IsVisible(member) || member is INamedTypeSymbol || (IsCompilerGenerated(member) && member.Name != "Deconstruct"))
        {
            return false;
        }

        // What any struct has without saying so, and what a type can't be used without.
        return member switch
        {
            IMethodSymbol { MethodKind: MethodKind.Constructor, Parameters.Length: 0, ContainingType.TypeKind: TypeKind.Struct or TypeKind.Enum } => false,
            // An extension property's accessors, which its extension block has.
            IMethodSymbol { IsStatic: true, Name: var name } when name.StartsWith("get_", StringComparison.Ordinal) => false,
            IMethodSymbol method => method.MethodKind is MethodKind.Constructor or MethodKind.Ordinary or MethodKind.UserDefinedOperator or MethodKind.Conversion,
            IFieldSymbol field => field.ContainingType.TypeKind != TypeKind.Enum || field.HasConstantValue,
            _ => true,
        };
    }

    private static int Kind(ISymbol member) => member switch
    {
        IFieldSymbol => 0,
        IMethodSymbol { MethodKind: MethodKind.Constructor } => 1,
        IPropertySymbol => 2,
        IEventSymbol => 3,
        IMethodSymbol { MethodKind: MethodKind.Ordinary } => 4,
        _ => 5,
    };
}
