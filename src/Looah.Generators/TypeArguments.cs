using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Looah.Generators.Symbols;

namespace Looah.Generators;

/// <summary>
/// Whether types fit a generic method (D-092). Roslyn has no public API that says so. What this misses is the compiler's
/// error in the generated code.
/// </summary>
internal static class TypeArguments
{
    /// <summary>Why a method can't be closed with these types, or null if it can.</summary>
    public static string? WhyNot(Compilation compilation, IMethodSymbol method, IReadOnlyList<ITypeSymbol?> types)
    {
        if (types.Count != method.Arity)
        {
            return method.Arity == 1 ? "it takes one type" : $"it takes {method.Arity.ToString(System.Globalization.CultureInfo.InvariantCulture)} types";
        }

        foreach (var type in types)
        {
            if (type is null or { TypeKind: TypeKind.Error or TypeKind.Pointer or TypeKind.FunctionPointer } or { SpecialType: SpecialType.System_Void }
                or { IsRefLikeType: true } or { IsStatic: true } or INamedTypeSymbol { IsUnboundGenericType: true })
            {
                return $"'{(type is null ? "null" : Display(type))}' can't be a type argument";
            }

            if (UnimplementedStatic(type) is { } missing)
            {
                return $"'{Display(type)}' can't be a type argument, as '{Display(missing)}' is static and abstract";
            }

            if (ReachOf(type) == Reach.File)
            {
                return $"'{Display(type)}' is local to its file, where generated code can't reach it";
            }
        }

        for (var i = 0; i < types.Count; i++)
        {
            if (!Fits(compilation, method.TypeParameters[i], types[i]!, types!))
            {
                return $"'{Display(types[i]!)}' doesn't meet the constraints of '{method.TypeParameters[i].Name}'";
            }
        }

        return null;
    }

    private static bool Fits(Compilation compilation, ITypeParameterSymbol parameter, ITypeSymbol type, IReadOnlyList<ITypeSymbol> types)
    {
        var isNullable = type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
        return (!parameter.HasReferenceTypeConstraint || type.IsReferenceType)
            && (!parameter.HasValueTypeConstraint || (type.IsValueType && !isNullable))
            && (!parameter.HasUnmanagedTypeConstraint || type.IsUnmanagedType)
            && (!parameter.HasConstructorConstraint || HasPublicConstructor(type))
            && parameter.ConstraintTypes.All(constraint =>
                compilation.ClassifyConversion(type, Substitute(compilation, constraint, types)) is { IsImplicit: true } conversion
                && (conversion.IsIdentity || conversion.IsReference || (conversion.IsBoxing && (!isNullable || constraint.TypeKind != TypeKind.Interface))));
    }

    // One without parameters, which a struct or enum always has.
    private static bool HasPublicConstructor(ITypeSymbol type) =>
        type is INamedTypeSymbol { IsAbstract: false } named
        && (named.InstanceConstructors.FirstOrDefault(c => c.Parameters.IsEmpty) is { } constructor
            ? constructor.DeclaredAccessibility == Accessibility.Public && (SetsRequiredMembers(constructor) || !RequiredMembers(named).Any())
            : type.IsValueType);

    // A constraint such as IComparable<T>, for the types T is.
    private static ITypeSymbol Substitute(Compilation compilation, ITypeSymbol constraint, IReadOnlyList<ITypeSymbol> types) => constraint switch
    {
        ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Method } parameter => types[parameter.Ordinal],
        IArrayTypeSymbol array => compilation.CreateArrayTypeSymbol(Substitute(compilation, array.ElementType, types), array.Rank),
        INamedTypeSymbol { IsGenericType: true } generic => Substitute(compilation, generic, types),
        _ => constraint,
    };

    // The type it is nested in can have type arguments too.
    private static INamedTypeSymbol Substitute(Compilation compilation, INamedTypeSymbol generic, IReadOnlyList<ITypeSymbol> types)
    {
        var definition = generic.ContainingType is { IsGenericType: true } outer
            ? Substitute(compilation, outer, types).GetTypeMembers(generic.Name, generic.Arity)[0]
            : generic.ConstructedFrom;
        return generic.Arity == 0 ? definition : definition.Construct(generic.TypeArguments.Select(a => Substitute(compilation, a, types)).ToArray());
    }
}
