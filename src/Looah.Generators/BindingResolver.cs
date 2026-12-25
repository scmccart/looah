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
    public static ReadResult Resolve(ReadResult read, EquatableArray<BoundType> bound)
    {
        if (read.Model is not { } model)
        {
            return read;
        }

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

        Conversion? Convert(Conversion conversion, SourcePlace place)
        {
            if (conversion.Kind != ConversionKind.Unknown)
            {
                return conversion;
            }

            var bindings = bound.Where(b => b.Type == conversion.Type).ToList();
            if (bindings.Count == 1)
            {
                return conversion with { Kind = ConversionKind.Binding, Target = bindings[0].Binding };
            }

            problems.Add(new(Diagnostics.NoConversion, place, bindings.Count == 0
                ? $"'{conversion.Display}' has no Lua conversion. Mark the class [LuaObject], write a [LuaBinding] for it, or convert it with [LuaMarshal] or [assembly: LuaMarshaler]."
                : $"'{conversion.Display}' has several bindings in this assembly. Pick one with [LuaMarshal]."));
            return null;
        }

        MethodModel? ResolveMethod(MethodModel method)
        {
            var parameters = method.Parameters.Select(p => Convert(p, method.Place)).ToList();
            var result = method.Result is null ? null : Convert(method.Result, method.Place);
            return parameters.Contains(null) || (method.Result is not null && result is null)
                ? null
                : method with { Parameters = parameters.Select(p => p!).ToEquatable(), Result = result };
        }

        var properties = new List<PropertyModel>();
        foreach (var property in model.Properties)
        {
            if (Take(property.Name, property.Display, property.Place) && Convert(property.Conversion, property.Place) is { } conversion)
            {
                properties.Add(property with { Conversion = conversion });
            }
        }

        var methods = new List<MethodModel>();
        foreach (var method in model.Methods)
        {
            if (Take(method.Name, method.Display, method.Place) && ResolveMethod(method) is { } resolved)
            {
                methods.Add(resolved);
            }
        }

        // Events have their own names: a member may be called '__add'.
        names.Clear();
        var metamethods = new List<MethodModel>();
        foreach (var method in model.Metamethods)
        {
            if (Take(method.Name, method.Display, method.Place) && ResolveMethod(method) is { } resolved)
            {
                metamethods.Add(resolved);
            }
        }

        return new(
            model with { Properties = properties.ToEquatable(), Methods = methods.ToEquatable(), Metamethods = metamethods.ToEquatable() },
            problems.ToEquatable());
    }
}
