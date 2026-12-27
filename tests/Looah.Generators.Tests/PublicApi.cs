using System.Runtime.CompilerServices;
using System.Text;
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

    /// <summary>Each public type's name, such as <c>LuaTable.Enumerator</c>, and its declaration.</summary>
    public static SortedDictionary<string, string> Types()
    {
        var shipped = new[] { typeof(LuaEngine), typeof(LuaLibraries), typeof(LuaIlCompiler) }.Select(t => t.Assembly.Location);
        var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p).StartsWith("System.", StringComparison.Ordinal));
        var references = shipped.Select(p => MetadataReference.CreateFromFile(p)).ToList();
        var compilation = CSharpCompilation.Create("api", references: [.. references, .. platform.Select(p => MetadataReference.CreateFromFile(p))]);
        var types = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var reference in references)
        {
            AddPublic(((IAssemblySymbol)compilation.GetAssemblyOrModuleSymbol(reference)!).GlobalNamespace, types);
        }

        return types;
    }

    private static void AddPublic(INamespaceOrTypeSymbol container, SortedDictionary<string, string> types)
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
            return "public delegate " + signature[(signature.IndexOf(' ') + 1)..].Replace("Invoke(", type.ToDisplayString(_type) + "(") + ";\n";
        }

        var text = new StringBuilder("public ");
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

        text.Append(type.IsRecord ? "record " : "")
            .Append(type.TypeKind switch
            {
                TypeKind.Interface => "interface ",
                TypeKind.Enum => "enum ",
                TypeKind.Struct => "struct ",
                _ => type.IsRecord ? "" : "class ",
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
        foreach (var member in type.GetMembers().Where(IsShown).OrderBy(Kind))
        {
            text.Append("    ");
            if (type.TypeKind == TypeKind.Enum)
            {
                text.Append(member.Name).Append(" = ").Append(((IFieldSymbol)member).ConstantValue).Append(",\n");
                continue;
            }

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
                text.Append("        public ");
                AppendMember(member);
            }

            text.Append("    }\n");
        }

        return text.Append("}\n").ToString();

        void AppendMember(ISymbol member)
        {
            var line = member.ToDisplayString(_member);
            text.Append(line).Append(line.EndsWith('}') ? "\n" : ";\n");
        }
    }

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
        if (!IsVisible(member) || member is INamedTypeSymbol || member.IsOverride
            || member.GetAttributes().Any(a => a.AttributeClass?.Name == nameof(CompilerGeneratedAttribute)))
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
