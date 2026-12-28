using System;
using System.Collections.Generic;
using System.Globalization;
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
        ContractModel contract => Resolve(read, contract, bound),
        _ => read,
    };

    // Overloads share a function, which can tell them apart. A member that is refused keeps its place, as the compiler wants
    // all of them implemented.
    private static ReadResult Resolve(ReadResult read, ContractModel model, EquatableArray<BoundType> bound)
    {
        var problems = new List<Problem>(read.Problems);
        var names = new Dictionary<string, ContractMember>(StringComparer.Ordinal);
        var members = new List<ContractMember>();
        foreach (var member in model.Members)
        {
            if (member.Form == ContractForm.Other)
            {
                members.Add(member);
                continue;
            }

            var found = member.IsLeftOutIfOdd ? new List<Problem>() : problems;
            var otherwise = member is { IsOptional: true, IsLeftOutIfOdd: false } ? ", or leave the member to its body with [LuaIgnore]" : "";
            var parameters = member.Parameters.Select(p => Convert(p, member.Place, bound, found, otherwise)).ToList();
            var result = member.Result is null ? null : Convert(member.Result, member.Place, bound, found, otherwise);
            var isKnown = !parameters.Contains(null) && (member.Result is null || result is not null);
            if (!isKnown && member.IsLeftOutIfOdd)
            {
                continue;
            }

            if (!names.TryGetValue(member.Name, out var first))
            {
                names.Add(member.Name, member);
            }
            else if (first.Form != member.Form || first.Member != member.Member)
            {
                problems.Add(InOneTable(first.Display, member.Display, member.Name, member.Place));
            }

            members.Add(isKnown ? member with { Parameters = parameters.Select(p => p!).ToEquatable(), Result = result } : member);
        }

        // A member can be refused without a problem here, if the error is that of its type.
        return read with
        {
            Model = model with { Members = members.ToEquatable(), IsRefused = problems.Count > 0 || members.Any(m => m.Form == ContractForm.Other) },
            Problems = problems.ToEquatable(),
        };
    }

    // A property that is refused keeps its place, as the compiler wants a body for it.
    private static ReadResult Resolve(ReadResult read, TableViewModel model, EquatableArray<BoundType> bound)
    {
        var problems = new List<Problem>(read.Problems);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var properties = new List<ViewProperty>();
        foreach (var property in model.Properties)
        {
            Conversion? conversion = null;
            if (names.TryGetValue(property.Name, out var first))
            {
                problems.Add(InOneTable(first, property.Display, property.Name, property.Place));
            }
            else
            {
                names.Add(property.Name, property.Display);
                conversion = property.Conversion is { } known ? Convert(known, property.Place, bound, problems) : null;
            }

            properties.Add(property with { Conversion = conversion });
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
        var bindings = BindingsOf(conversion, bound);
        if (bindings.Count == 1)
        {
            return conversion with { Kind = ConversionKind.Binding, Target = bindings[0].Binding, Takes = conversion.TakesBound };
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
            ? $"'{conversion.Display}' has no Lua conversion. Mark the type [LuaObject] or [LuaTable], write a [LuaBinding] for it, or convert it with [LuaMarshal] or [assembly: LuaDefaultMarshaler]{otherwise}."
            : $"'{conversion.Display}' has several bindings in this assembly. Pick one with [LuaMarshal]."));
        return null;
    }

    // The assembly's bindings of a type, unless the host chose how it converts.
    private static List<BoundType> BindingsOf(Conversion type, EquatableArray<BoundType> bound) =>
        bound.Where(b => b.Type == type.Type && !type.IsChosen).ToList();

    private static ReadResult Resolve(ReadResult read, BindingModel model, EquatableArray<BoundType> bound)
    {
        var problems = new List<Problem>(read.Problems);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var handlers = new List<Conversion>();

        bool Take(string name, string display, SourcePlace place)
        {
            if (names.TryGetValue(name, out var first))
            {
                Clash(first, display, name, place, "");
                return false;
            }

            names.Add(name, display);
            return true;
        }

        void Clash(string first, string second, string name, SourcePlace place, string why) =>
            problems.Add(new(Diagnostics.NameClash, place, $"'{first}' and '{second}' are both '{name}' to scripts{why}. Give one another name."));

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

        EquatableArray<MethodGroup> ResolveAll(EquatableArray<MethodGroup> groups, Func<string, string, SourcePlace, bool> take)
        {
            var resolved = new List<MethodGroup>();
            foreach (var group in groups)
            {
                if (!take(group.Name, group.Overloads[0].Display, group.Overloads[0].Place))
                {
                    continue;
                }

                var overloads = new List<MethodModel>();
                foreach (var method in group.Overloads)
                {
                    if (ResolveMethod(method) is { } known && !Clashes(known, overloads))
                    {
                        overloads.Add(known);
                    }
                }

                if (overloads.Count > 0)
                {
                    var ordered = Overloads.InOrder(overloads).Select(m => m with { IsAlone = Overloads.IsAlone(m, overloads) });
                    resolved.Add(group with { Overloads = ordered.ToEquatable() });
                }
            }

            return resolved.ToEquatable();
        }

        // A delegate's conversion, by the class to generate for it. Members that take the same one share it.
        Conversion? ResolveHandler(Conversion conversion, HandlerModel handler, SourcePlace place, List<Problem> found)
        {
            var parameters = handler.Parameters
                .Select(p => p.Role == HandlerRole.Sender && model.Form == BindingForm.Module ? p with { Role = HandlerRole.Nil }
                    : p.Conversion is null ? p
                    : Convert(p.Conversion, place, bound, found) is { } known ? p with { Conversion = known } : null)
                .ToList();
            var result = handler.Result is null ? null : Convert(handler.Result, place, bound, found);
            if (parameters.Contains(null) || (handler.Result is not null && result is null))
            {
                return null;
            }

            var resolved = conversion with { Null = NullForm.None, Handler = new(parameters.Select(p => p!).ToEquatable(), result) };
            var index = handlers.IndexOf(resolved);
            if (index < 0)
            {
                index = handlers.Count;
                handlers.Add(resolved);
            }

            return resolved with { Null = conversion.Null, Target = HandlerName(index) };
        }

        MethodModel? ResolveMethod(MethodModel method)
        {
            // An event is two methods, of which the first has the errors.
            var found = method.Event == EventForm.Remove ? new List<Problem>() : problems;
            var parameters = method.Parameters
                .Select(p => (p.IsType ? NameOf(p.Conversion)
                    : p.Conversion.Handler is { } handler ? ResolveHandler(p.Conversion, handler, method.Place, found)
                    : Convert(p.Conversion, method.Place, bound, problems)) is { } conversion ? p with { Conversion = conversion } : null)
                .ToList();
            var result = method.Result is null ? null : Convert(method.Result, method.Place, bound, problems);

            // Storing the copies back would put other tables in the place of the script's, without what they don't have.
            if (parameters.FirstOrDefault(p => p is { Passing: Passing.Span, Conversion: var item } && (item.Kind == ConversionKind.Collection || item.Takes == LuaForm.Shape)) is { } copied)
            {
                problems.Add(new(Diagnostics.Member, method.Place,
                    $"'{method.Display}' takes a Span<T> of '{copied.Conversion.Display}', which is copied, so the script's own tables would be replaced. Take a ReadOnlySpan<T>, or tables or views of them."));
                return null;
            }

            return parameters.Contains(null) || (method.Result is not null && result is null)
                ? null
                : method with { Parameters = parameters.Select(p => p!).ToEquatable(), Result = result };
        }

        // A type argument's class object, if the assembly has one binding for it. Otherwise its name has to do.
        Conversion NameOf(Conversion type) =>
            type.Kind == ConversionKind.Unknown && BindingsOf(type, bound) is { Count: 1 } bindings
                ? type with { Kind = ConversionKind.Binding, Target = bindings[0].Binding, Display = bindings[0].LuaName }
                : type;

        bool Clashes(MethodModel method, List<MethodModel> others)
        {
            foreach (var other in others)
            {
                if (method.Self == SelfForm.Context || other.Self == SelfForm.Context)
                {
                    Clash(other.Display, method.Display, method.Name, method.Place, ", and one that takes the call context can't have overloads");
                    return true;
                }

                if (method.Event != EventForm.None || other.Event != EventForm.None)
                {
                    Clash(other.Display, method.Display, method.Name, method.Place, ", and an event's can't have overloads");
                    return true;
                }

                if (Overloads.Ambiguity(other, method) is { } count)
                {
                    var arguments = count switch { 0 => "no arguments", 1 => "1 argument", _ => $"{count.ToString(CultureInfo.InvariantCulture)} arguments" };
                    Clash(other.Display, method.Display, method.Name, method.Place, $", and a call with {arguments} can't tell which it means");
                    return true;
                }
            }

            return false;
        }

        EquatableArray<PropertyModel> ResolveProperties(EquatableArray<PropertyModel> properties, Func<string, string, SourcePlace, bool> take)
        {
            var resolved = new List<PropertyModel>();
            foreach (var property in properties)
            {
                if (take(property.Name, property.Display, property.Place) && Convert(property.Conversion, property.Place, bound, problems) is { } conversion)
                {
                    resolved.Add(property with { Conversion = conversion });
                    if (property.Get is not null && conversion.Copies && model.Form != BindingForm.Module) // which converts it once
                    {
                        problems.Add(new(Diagnostics.Copy, property.Place, conversion.Kind == ConversionKind.View
                            ? $"'{property.Display}' is a view, but its elements are collections, which are copied each time a script reads one, and changes to the copy are lost. Make the elements IList<T> or IDictionary<TKey, TValue>, which scripts can change, or read them with a method."
                            : $"'{property.Display}' is copied each time a script reads it, and changes to the copy are lost. Mark it [LuaCollectionView] to give scripts the collection itself, or make it a method."));
                    }
                }
            }

            return resolved.ToEquatable();
        }

        MemberSet ResolveSet(MemberSet members, Func<string, string, SourcePlace, bool> take) =>
            new(ResolveProperties(members.Properties, take), ResolveAll(members.Methods, take));

        var ofObjects = ResolveSet(model.OfObjects, TakeMember);

        // The class object has names of its own, and inherits none (D-092).
        names.Clear();
        var ofClass = ResolveSet(model.OfClass, Take);

        // So do events: a member may be called '__add'.
        names.Clear();
        var metamethods = ResolveAll(model.Metamethods, Take);
        return read with
        {
            Model = model with
            {
                OfObjects = ofObjects,
                OfClass = ofClass,
                Metamethods = metamethods,
                Handlers = handlers.Select((h, i) => h with { Target = HandlerName(i) }).ToEquatable(),
            },
            Problems = problems.ToEquatable(),
        };
    }

    private static string HandlerName(int index) => "LuaHandler" + index.ToString(CultureInfo.InvariantCulture);
}
