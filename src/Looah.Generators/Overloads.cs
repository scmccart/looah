using System;
using System.Collections.Generic;
using System.Linq;

namespace Looah.Generators;

/// <summary>The order in which overloads are tried, and which can't be told apart (D-091). Pure functions of resolved models.</summary>
internal static class Overloads
{
    /// <summary>
    /// Overloads in the order to try them: by their parameters from left to right, one that takes fewer values first, and
    /// one that has no more parameters before one that has.
    /// </summary>
    public static IEnumerable<MethodModel> InOrder(IReadOnlyCollection<MethodModel> overloads)
    {
        // One place more than any has, where only those with params go on.
        var places = overloads.Max(m => m.Arguments.Length) + 1;
        return overloads.OrderBy(
            m => Enumerable.Range(0, places).Select(i => At(m, i)).ToArray(),
            Comparer<ParameterModel?[]>.Create((a, b) => a.Zip(b, Compare).FirstOrDefault(c => c != 0)));
    }

    /// <summary>
    /// The number of arguments with which a call could mean either of two overloads, and nothing about their types says
    /// which. Null if there is none.
    /// </summary>
    public static int? Ambiguity(MethodModel a, MethodModel b)
    {
        var count = Math.Max(a.Min, b.Min);
        if (count > Math.Min(a.Max, b.Max))
        {
            return null;
        }

        // Whether nil is all that both take in one of the places so far. Their order there is arbitrary.
        var arbitrary = false;
        for (var i = 0; i <= Math.Max(a.Arguments.Length, b.Arguments.Length); i++)
        {
            var (left, right) = (At(a, i), At(b, i));
            if (left is null || right is null)
            {
                return arbitrary || (left is null && right is null) ? count : null;
            }

            switch (Relate(left, right))
            {
                case Relation.Narrower:
                    return arbitrary ? count : null;
                case Relation.Apart when left.IsOptional && right.IsOptional:
                    arbitrary = true;
                    break;
                case Relation.Apart:
                    return null;
            }
        }

        return count;
    }

    /// <summary>Whether no other overload takes as many arguments as this one does.</summary>
    public static bool IsAlone(MethodModel method, IEnumerable<MethodModel> overloads) =>
        overloads.All(o => ReferenceEquals(o, method) || o.Min > method.Max || o.Max < method.Min);

    /// <summary>What the overloads take, for a script's author: <c>(integer) or (string [, number])</c>.</summary>
    public static string Describe(IEnumerable<MethodModel> overloads)
    {
        var texts = overloads.Select(Describe).ToList();
        return texts.Count == 1 ? texts[0] : string.Join(", ", texts.Take(texts.Count - 1)) + " or " + texts[texts.Count - 1];
    }

    private static string Describe(MethodModel method)
    {
        var text = "";
        var open = 0;
        for (var i = 0; i < method.Arguments.Length; i++)
        {
            var parameter = method.Arguments[i];
            if (i >= method.Min)
            {
                text += i > 0 ? " [" : "[";
                open++;
            }

            text += (i > 0 ? ", " : "") + Describe(parameter) + (parameter.IsRest ? " ..." : "");
        }

        return "(" + text + new string(']', open) + ")";
    }

    private static string Describe(ParameterModel parameter) => parameter.Takes switch
    {
        { Family: LuaFamily.Type } => "type " + parameter.Conversion.Display,
        { Family: LuaFamily.Boolean } => "boolean",
        { Family: LuaFamily.Number, Level: < NumberLevel.Fraction } => "integer",
        { Family: LuaFamily.Number } => "number",
        { Family: LuaFamily.String } => "string",
        _ when parameter.IsList || parameter.Conversion is { Kind: ConversionKind.Collection or ConversionKind.View, Parts.Count: 1 } => "list",
        { Family: LuaFamily.Table } when parameter.Conversion.Kind != ConversionKind.Marshaler => "table",
        { Family: LuaFamily.Function } => "function",
        { Family: LuaFamily.Thread } => "thread",
        { Family: LuaFamily.Object, Level: LuaForm.AnyObject } => "userdata",
        { Family: LuaFamily.Any } => "any value",
        _ => parameter.Conversion.Display,
    };

    // The parameter that takes argument i, or null.
    private static ParameterModel? At(MethodModel method, int i) =>
        method.Arguments is var all && i < all.Length ? all[i]
        : all.Length > 0 && all[all.Length - 1] is { IsRest: true } rest ? rest
        : null;

    private static int Compare(ParameterModel? a, ParameterModel? b) =>
        a is null || b is null ? (a is null ? 0 : 1) - (b is null ? 0 : 1)
        : a.Takes.Family != b.Takes.Family ? a.Takes.Family.CompareTo(b.Takes.Family)
        : a.Takes.Level.CompareTo(b.Takes.Level);

    private static Relation Relate(ParameterModel a, ParameterModel b)
    {
        if (a.IsType && b.IsType)
        {
            // Two of one name can be told apart by their class objects, if they have any.
            return a.Conversion.Type == b.Conversion.Type
                || (a.Conversion.Display == b.Conversion.Display && (a.Conversion.Kind != ConversionKind.Binding || b.Conversion.Kind != ConversionKind.Binding))
                ? Relation.Same
                : Relation.Apart;
        }

        var (left, right) = (a.Takes, b.Takes);
        if (left.Family != right.Family)
        {
            return Overlaps(left.Family) || Overlaps(right.Family) ? Relation.Narrower : Relation.Apart;
        }

        if (left.Family == LuaFamily.Object && left.Level != LuaForm.AnyObject && right.Level != LuaForm.AnyObject)
        {
            // An object is of one binding. If one class derives from the other, their levels put it first.
            return a.Conversion.Type == b.Conversion.Type ? Relation.Same : Relation.Apart;
        }

        return left.Level == right.Level ? Relation.Same : Relation.Narrower;
    }

    // Whether a family has values of others.
    private static bool Overlaps(LuaFamily family) => family is LuaFamily.Type or LuaFamily.Host or LuaFamily.Any;

    private enum Relation
    {
        /// <summary>They take the same values, as far as can be known.</summary>
        Same,

        /// <summary>One takes more than the other.</summary>
        Narrower,

        /// <summary>They have no value in common, but maybe nil.</summary>
        Apart,
    }
}

/// <summary>The levels of <see cref="LuaFamily.Number"/>.</summary>
internal static class NumberLevel
{
    public const int Integer = 0;
    public const int LongInteger = 1;
    public const int Fraction = 2;
}
