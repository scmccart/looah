using System.Collections.Generic;
using System.Linq;

namespace Looah.Generators;

/// <summary>Prints the binding of a class.</summary>
/// <remarks>
/// What the runtime's base class gives is written <c>base.X</c>: a <c>[LuaBinding]</c> class has members of the host's, which
/// can have the same names.
/// </remarks>
internal sealed class BindingWriter(BindingModel model) : CodeWriter
{
    protected override void Type()
    {
        var name = model.IsObject ? RuntimeNames.NestedBinding : model.Declaration.Substring(model.Declaration.LastIndexOf(' ') + 1);
        var bases = $"{RuntimeNames.ObjectBinding}<{model.BoundType}>, {RuntimeNames.BindingInterface}<{name}>";
        if (model.IsObject)
        {
            Open($"{model.Declaration} : {RuntimeNames.ObjectInterface}");
            Line($"{RuntimeNames.ObjectBinding} {RuntimeNames.ObjectInterface}.GetLuaBinding({RuntimeNames.Engine} engine) => engine.Binding<{name}>();");
            Line();
            Line("/// <summary>How scripts see the class.</summary>");
            Open($"public {(model.Extends is null ? "" : "new ")}sealed class {name} : {bases}");
        }
        else
        {
            Open($"{model.Declaration} : {bases}");
        }

        // Those of one name are overloads, in the order to try them.
        var methods = model.Methods.GroupBy(m => m.Name).Select(g => g.ToList()).ToList();
        var metamethods = model.Metamethods.GroupBy(m => m.Name).Select(g => g.ToList()).ToList();
        Constructor(name, methods, metamethods);
        Line();
        Line($"public static {name} Create({RuntimeNames.Engine} engine) => new {name}(engine);");
        Properties();
        for (var i = 0; i < methods.Count; i++)
        {
            Methods(methods[i], "LuaMethod" + Number(i), counted: true);
        }

        for (var i = 0; i < metamethods.Count; i++)
        {
            // An operator always gets its operands, whatever they are.
            Methods(metamethods[i], "LuaMetamethod" + Number(i), counted: metamethods[i][0].Name == "__call");
        }
    }

    private void Constructor(string name, List<List<MethodModel>> methods, List<List<MethodModel>> metamethods)
    {
        Line($"private {name}({RuntimeNames.Engine} engine)");
        Line($"    : base(engine, {Literal(model.LuaName)}{(model.Identity ? "" : ", identity: false")}{(model.Extends is null ? "" : $", extends: engine.Binding<{model.Extends}>()")})");
        Open();
        for (var i = 0; i < model.Properties.Count; i++)
        {
            var property = model.Properties[i];
            Line($"base.DefineProperty({Literal(property.Name)}, {Number(i)}{(property.Get is null ? ", canRead: false" : "")}{(property.Set is null ? "" : ", canWrite: true")});");
        }

        for (var i = 0; i < methods.Count; i++)
        {
            Line($"base.DefineMethod({Literal(methods[i][0].Name)}, LuaMethod{Number(i)});");
        }

        for (var i = 0; i < metamethods.Count; i++)
        {
            Line($"base.DefineMetamethod({Literal(metamethods[i][0].Name)}, LuaMetamethod{Number(i)});");
        }

        Close();
    }

    private void Properties()
    {
        if (model.Properties.Any(p => p.Get is not null))
        {
            Line();
            Line($"protected override {RuntimeNames.Value} GetProperty({model.BoundType} self, int id) => id switch");
            Open();
            for (var i = 0; i < model.Properties.Count; i++)
            {
                if (model.Properties[i].Get is { } get)
                {
                    Line($"{Number(i)} => {ToLua(model.Properties[i].Conversion, get)},");
                }
            }

            Line("_ => base.GetProperty(self, id),");
            Close(";");
        }

        if (model.Properties.Any(p => p.Set is not null))
        {
            Line();
            Open($"protected override void SetProperty({model.BoundType} self, int id, {RuntimeNames.Assignment} value)");
            Open("switch (id)");
            for (var i = 0; i < model.Properties.Count; i++)
            {
                if (model.Properties[i].Set is { } set)
                {
                    Open($"case {Number(i)}:");
                    Line(set.Before + Assigned(model.Properties[i].Conversion) + set.After + ";");
                    Line("break;");
                    Close();
                }
            }

            Open("default:");
            Line("base.SetProperty(self, id, value);");
            Line("break;");
            Close();
            Close();
            Close();
        }
    }

    // The function of one method, or of its overloads.
    private void Methods(List<MethodModel> overloads, string name, bool counted)
    {
        Line();
        var method = overloads[0];
        if (method.Self == SelfForm.Context)
        {
            Line($"private int {name}(ref {RuntimeNames.CallContext} c) => {method.Target}(ref c);");
            return;
        }

        Open($"private int {name}(ref {RuntimeNames.CallContext} c)");
        if (method.First > 0)
        {
            Line("var self = base.Self(ref c);");
        }

        if (overloads.Count == 1)
        {
            Arguments(method);
            Call(method);
        }
        else
        {
            if (counted)
            {
                Line("var given = c.GivenCount;");
            }

            foreach (var overload in overloads)
            {
                Open(counted ? $"if ({Takes(overload)})" : "");
                if (counted && Overloads.IsAlone(overload, overloads))
                {
                    Arguments(overload);
                    Call(overload);
                }
                else
                {
                    Try(overload);
                }

                Close();
                Line();
            }

            Line($"return c.NoOverload({Literal(method.Name)}, {Number(method.First)}, {Literal(Overloads.Describe(overloads))});");
        }

        Close();
    }

    // Whether an overload takes as many arguments as are given.
    private static string Takes(MethodModel method)
    {
        var least = Number(method.Min + method.First);
        return method.Max == int.MaxValue ? $"given >= {least}"
            : method.Min == method.Max ? $"given == {least}"
            : $"given >= {least} && given <= {Number(method.Max + method.First)}";
    }

    // The arguments converted, or the error of the first that doesn't.
    private void Arguments(MethodModel method)
    {
        var arguments = method.Arguments;
        for (var i = 0; i < arguments.Length; i++)
        {
            var argument = arguments[i];
            var n = Number(i + method.First);
            Line($"{Declaration(argument)} a{n} = {(NilValue(argument) is { } value ? $"c[{n}].IsNil ? {value} : " : "")}{Argument(argument, n)};");
        }
    }

    // Calls an overload if the arguments convert.
    private void Try(MethodModel method)
    {
        // First those that cost least, and allocate nothing (D-091).
        var arguments = method.Arguments.Select((a, i) => (Argument: a, N: Number(i + method.First))).OrderBy(a => CostOf(a.Argument)).ToList();
        foreach (var (argument, n) in arguments)
        {
            if (NilValue(argument) is { } value)
            {
                Line($"{(argument.IsList ? Buffer(argument) : argument.Conversion.DeclaredType)} {Converted(argument, n)} = {value};");
            }
        }

        if (arguments.Count > 0)
        {
            Open($"if ({string.Join(" && ", arguments.Select(a => TryArgument(a.Argument, a.N)))})");
        }

        foreach (var (argument, n) in arguments.Where(a => Converted(a.Argument, a.N) != "a" + a.N))
        {
            Line($"using var a{n} = {Converted(argument, n)};");
        }

        Call(method);
        if (arguments.Count > 0)
        {
            Close();
        }
    }

    private static int CostOf(ParameterModel argument) =>
        argument.IsRest || argument.IsList || argument.Conversion.Kind is not (ConversionKind.BuiltIn or ConversionKind.Binding) ? 2
        : argument.Conversion.Type == "string" ? 1
        : 0;

    // What nil is without a conversion, or null if nil is converted.
    private static string? NilValue(ParameterModel argument) =>
        argument.Default ?? (argument.Passing is not (Passing.Rest or Passing.RestSpan) && !argument.IsList
            && argument.Conversion is { Kind: ConversionKind.BuiltIn or ConversionKind.Binding, Null: not NullForm.None } ? "null" : null);

    // The variable an attempt converts to. A buffer is given back only by the overload that is called: one that another
    // argument rules out is left to the garbage collector.
    private static string Converted(ParameterModel argument, string n) => (argument.IsList || argument.Passing == Passing.RestSpan ? "s" : "a") + n;

    private static string Buffer(ParameterModel argument) =>
        $"{RuntimeNames.SpanArgument}<{argument.Conversion.DeclaredType}, {argument.Conversion.Marshaler}>";

    private static string Declaration(ParameterModel argument) => argument.Passing switch
    {
        Passing.Rest => "var",
        Passing.RestSpan => "using var",
        _ => argument.IsList ? "using " + Buffer(argument) : argument.Conversion.DeclaredType,
    };

    private void Call(MethodModel method)
    {
        var next = method.First;
        var arguments = method.Parameters.Select((p, i) => p.IsArgument ? Pass(p, "a" + Number(next++)) : $"out {p.Conversion.DeclaredType} o{Number(i)}").ToList();
        var call = method.Self switch
        {
            SelfForm.Operator => method.Parameters.Count == 1 ? $"({method.Target}a0)" : $"(a0 {method.Target} a1)",
            SelfForm.FirstArgument => $"{method.Target}({string.Join(", ", arguments.Prepend(method.SelfArgument))})",
            _ => $"{method.Target}({string.Join(", ", arguments)})",
        };

        // What is done with a result once the method has returned.
        next = method.First;
        var stored = new List<string>();
        var others = new List<string>();
        for (var i = 0; i < method.Parameters.Count; i++)
        {
            var parameter = method.Parameters[i];
            var name = parameter.IsArgument ? "a" + Number(next++) : "o" + Number(i);
            if (parameter.Passing == Passing.Span)
            {
                stored.Add(name + ".Store();");
            }

            if (parameter.IsResult)
            {
                others.Add(ToLua(parameter.Conversion, name));
            }
        }

        if (method.Result is not null)
        {
            var isLast = stored.Count == 0 && others.Count == 0;
            others.Insert(0, ToLua(method.Result, isLast ? call : "result"));
            call = isLast ? "" : "var result = " + call;
        }

        if (call.Length > 0)
        {
            Line(call + ";");
        }

        stored.ForEach(Line);
        if (others.Count == 1)
        {
            Line($"return c.Return({others[0]});");
            return;
        }

        others.ForEach(o => Line($"c.Push({o});"));
        Line($"return {Number(others.Count)};");
    }

    // An argument, of exactly the parameter's type.
    private static string Pass(ParameterModel parameter, string name) => parameter.Passing switch
    {
        Passing.In => "in " + name,
        Passing.Ref => "ref " + name,
        Passing.RestSpan or Passing.ReadOnlySpan => $"(global::System.ReadOnlySpan<{parameter.Conversion.DeclaredType}>){name}.Span",
        Passing.Span => name + ".Span",
        Passing.Characters => $"(global::System.ReadOnlySpan<char>){name}",
        Passing.Bytes => name + ".AsSpan()",
        _ => name,
    };

    // Argument n converted, which isn't nil if NilValue says what nil is.
    private string Argument(ParameterModel argument, string n)
    {
        var conversion = argument.Conversion;
        var types = $"<{conversion.DeclaredType}, {conversion.Marshaler}>";
        return argument.Passing switch
        {
            Passing.Rest => $"c.Rest{types}({n})",
            Passing.RestSpan => $"c.RestSpan{types}({n})",
            Passing.Span => $"c.SpanArgument{types}({n}, stored: true)",
            Passing.ReadOnlySpan => $"c.SpanArgument{types}({n})",
            _ => conversion.Kind switch
            {
                ConversionKind.BuiltIn => $"c.Argument<{conversion.Type}>({n})",
                ConversionKind.Binding => $"{Binding(conversion)}.Argument(ref c, {n})",
                _ => $"c.Argument{types}({n})",
            },
        };
    }

    // Whether argument n converts, and the variable it gives.
    private string TryArgument(ParameterModel argument, string n)
    {
        var conversion = argument.Conversion;
        var types = $"<{conversion.DeclaredType}, {conversion.Marshaler}>";
        var hasNil = NilValue(argument) is not null;
        var result = $"out {(hasNil ? "" : "var ")}{Converted(argument, n)}";
        var converts = argument.Passing switch
        {
            Passing.Rest => $"c.TryRest{types}({n}, {result})",
            Passing.RestSpan => $"c.TryRestSpan{types}({n}, {result})",
            Passing.Span or Passing.ReadOnlySpan => $"c.TrySpanArgument{types}({n}, stored: {(argument.Passing == Passing.Span ? "true" : "false")}, {result})",
            _ => conversion.Kind switch
            {
                ConversionKind.BuiltIn => $"c.TryArgument<{conversion.Type}>({n}, {result})",
                ConversionKind.Binding => $"{Binding(conversion)}.TryArgument(ref c, {n}, {result})",
                _ => $"c.TryArgument{types}({n}, {result})",
            },
        };
        return hasNil ? $"(c[{n}].IsNil || {converts})" : converts;
    }

    // The value a script assigns.
    private string Assigned(Conversion conversion) => conversion.Kind switch
    {
        ConversionKind.BuiltIn => OrNull(conversion, "value.Value", $"value.Convert<{conversion.Type}>()"),
        ConversionKind.Binding => OrNull(conversion, "value.Value", $"{Binding(conversion)}.Assigned(value)"),
        _ => $"value.Convert<{conversion.DeclaredType}, {conversion.Marshaler}>()",
    };

    private static string OrNull(Conversion conversion, string source, string convert) =>
        conversion.Null == NullForm.None ? convert : $"{source}.IsNil ? null : {convert}";

    private string ToLua(Conversion conversion, string expression) => conversion.Kind switch
    {
        ConversionKind.BuiltIn => $"{RuntimeNames.Convert}<{conversion.Type}>.ToLua(base.Engine, {expression})",
        ConversionKind.Binding => $"{Binding(conversion)}.ToLua({expression})",
        _ => $"{RuntimeNames.Marshal}.ToLua<{conversion.DeclaredType}, {conversion.Marshaler}>(base.Engine, {expression})",
    };

    // The binding a type converts through, which needs no lookup if it is the one being written.
    private string Binding(Conversion conversion) =>
        conversion.Target == model.Binding ? "base" : $"base.Engine.Binding<{conversion.Target}>()";
}
