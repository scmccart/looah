using System;
using System.Collections.Generic;
using System.Linq;

namespace Looah.Generators;

/// <summary>
/// Decides what the class alone doesn't: conversions through the assembly's other bindings, and names used twice. A pure
/// function from model to model (pure-core R6). A member that is refused is left out, so that it gives one error and not
/// more in the generated code.
/// </summary>
internal static class BindingResolver
{
    public static ReadResult Resolve(ReadResult read, EquatableArray<BoundType> bound) => read.Model switch
    {
        BindingModel binding => Resolve(read, binding, bound),
        ShapeModel shape => Resolve(read, shape, bound),
        TableViewModel view => Resolve(read, view, bound),
        _ => read,
    };

    // A property that is refused keeps its place, as the compiler wants a body for it.
    private static ReadResult Resolve(ReadResult read, TableViewModel model, EquatableArray<BoundType> bound)
    {
        var problems = new List<Problem>(read.Problems);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var properties = new List<ViewProperty>();
        foreach (var property in model.Properties)
        {
            var isTaken = names.TryGetValue(property.Name, out var first);
            if (isTaken)
            {
                problems.Add(InOneTable(first!, property.Display, property.Name, property.Place));
            }
            else
            {
                names.Add(property.Name, property.Display);
            }

            properties.Add(property with
            {
                Conversion = isTaken || property.Conversion is null ? null : Convert(property.Conversion, property.Place, bound, problems),
            });
        }

        return read with { Model = model with { Properties = properties.ToEquatable() }, Problems = problems.ToEquatable() };
    }

    private static Problem InOneTable(string first, string second, string name, SourcePlace place) =>
        new(Diagnostics.NameClash, place, $"'{first}' and '{second}' are both '{name}' in the table. Give one another name.");

    // A type is refused as a whole if a member is: an object can't be made without all of what its constructor wants.
    private static ReadResult Resolve(ReadResult read, ShapeModel model, EquatableArray<BoundType> bound)
    {
        var problems = new List<Problem>(read.Problems);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var members = new List<ShapeMember>();
        foreach (var member in model.Members)
        {
            if (names.TryGetValue(member.Name, out var first))
            {
                problems.Add(InOneTable(first, member.Display, member.Name, member.Place));
            }
            else
            {
                names.Add(member.Name, member.Display);
            }

            if (Convert(member.Conversion, member.Place, bound, problems, ", or leave the member out with [LuaIgnore]") is { } conversion)
            {
                members.Add(member with { Conversion = conversion });
            }
        }

        return read with
        {
            Model = model with { Members = members.ToEquatable(), IsRefused = model.IsRefused || problems.Count > 0 },
            Problems = problems.ToEquatable(),
        };
    }

    private static Conversion? Convert(Conversion conversion, SourcePlace place, EquatableArray<BoundType> bound, List<Problem> problems, string otherwise = "")
    {
        var hasParts = conversion.Kind is ConversionKind.Collection or ConversionKind.View;
        if (!hasParts && conversion.Kind != ConversionKind.Unknown)
        {
            return conversion;
        }

        // A host that binds a collection's type wants it live, and in its own way.
        var bindings = bound.Where(b => b.Type == conversion.Type && !conversion.IsChosen).ToList();
        if (bindings.Count == 1)
        {
            return conversion with { Kind = ConversionKind.Binding, Target = bindings[0].Binding };
        }

        if (hasParts && bindings.Count == 0)
        {
            if (conversion.Parts.Count == 2 && !conversion.Parts[0].IsKey)
            {
                problems.Add(new(Diagnostics.NoConversion, place, $"'{conversion.Display}' has no Lua conversion: its keys must be strings, numbers, enums, bool or char."));
                return null;
            }

            var parts = conversion.Parts.Select(p => Convert(p, place, bound, problems, otherwise)).ToList();
            return parts.Contains(null) ? null : conversion with { Parts = parts.Select(p => p!).ToEquatable() };
        }

        problems.Add(new(Diagnostics.NoConversion, place, bindings.Count == 0
            ? $"'{conversion.Display}' has no Lua conversion. Mark the type [LuaObject] or [LuaTable], write a [LuaBinding] for it, or convert it with [LuaMarshal] or [assembly: LuaMarshaler]{otherwise}."
            : $"'{conversion.Display}' has several bindings in this assembly. Pick one with [LuaMarshal]."));
        return null;
    }

    private static ReadResult Resolve(ReadResult read, BindingModel model, EquatableArray<BoundType> bound)
    {
        var problems = new List<Problem>(read.Problems);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);

        bool Take(string name, string display, SourcePlace place)
        {
            if (names.TryGetValue(name, out var first))
            {
                problems.Add(new(Diagnostics.NameClash, place,
                    $"'{first}' and '{display}' are both '{name}' to scripts. Give one another name; overloads aren't supported."));
                return false;
            }

            names.Add(name, display);
            return true;
        }

        // The base's binding accepts this one's objects, so a script could always use its member instead (D-086).
        bool TakeMember(string name, string display, SourcePlace place)
        {
            if (read.Inherited.FirstOrDefault(m => m.Name == name) is { } inherited)
            {
                problems.Add(new(Diagnostics.NameClash, place,
                    $"'{display}' can't replace '{inherited.Display}', which is '{name}' to scripts: they could still use that one. Give it another name, or don't mark it if it is an override."));
                return false;
            }

            return Take(name, display, place);
        }

        EquatableArray<MethodModel> ResolveAll(EquatableArray<MethodModel> methods, Func<string, string, SourcePlace, bool> take)
        {
            var resolved = new List<MethodModel>();
            foreach (var method in methods)
            {
                if (!take(method.Name, method.Display, method.Place))
                {
                    continue;
                }

                var parameters = method.Parameters.Select(p => Convert(p, method.Place, bound, problems)).ToList();
                var result = method.Result is null ? null : Convert(method.Result, method.Place, bound, problems);
                if (!parameters.Contains(null) && (method.Result is null || result is not null))
                {
                    resolved.Add(method with { Parameters = parameters.Select(p => p!).ToEquatable(), Result = result });
                }
            }

            return resolved.ToEquatable();
        }

        var properties = new List<PropertyModel>();
        foreach (var property in model.Properties)
        {
            if (TakeMember(property.Name, property.Display, property.Place) && Convert(property.Conversion, property.Place, bound, problems) is { } conversion)
            {
                properties.Add(property with { Conversion = conversion });
                if (property.Get is not null && conversion.Copies)
                {
                    problems.Add(new(Diagnostics.Copy, property.Place, conversion.Kind == ConversionKind.View
                        ? $"'{property.Display}' is a view, but its elements are collections, which are copied each time a script reads one, and changes to the copy are lost. Make the elements IList<T> or IDictionary<TKey, TValue>, which scripts can change, or read them with a method."
                        : $"'{property.Display}' is copied each time a script reads it, and changes to the copy are lost. Mark it [LuaCollectionView] to give scripts the collection itself, or make it a method."));
                }
            }
        }

        var members = ResolveAll(model.Methods, TakeMember);

        // Events have their own names: a member may be called '__add'.
        names.Clear();
        var metamethods = ResolveAll(model.Metamethods, Take);
        return read with
        {
            Model = model with { Properties = properties.ToEquatable(), Methods = members, Metamethods = metamethods },
            Problems = problems.ToEquatable(),
        };
    }
}
