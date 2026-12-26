using System.Collections.Generic;
using System.Linq;

namespace Looah.Generators;

/// <summary>Prints the functions through which scripts call the host's methods, for a binding or a module.</summary>
/// <param name="model">The class.</param>
/// <param name="ownEngine">The engine, as an expression in those functions.</param>
internal abstract class MemberWriter(BindingModel model, string ownEngine) : CodeWriter
{
    protected void Handlers()
    {
        foreach (var handler in model.Handlers)
        {
            Handler(handler.Type, handler.Target, handler.Handler!);
        }
    }

    // The class whose method a delegate of a function calls.
    private void Handler(string type, string name, HandlerModel handler)
    {
        const string Engine = "engine";
        var parameters = string.Join(", ", handler.Parameters.Select((p, i) => $"{p.Type} a{Number(i)}"));
        var values = string.Join(", ", handler.Parameters.Select(Given).Where(v => v is not null));
        Line();
        Open($"private sealed class {name} : {RuntimeNames.Handler}<{type}>");
        Line($"public override {type} CreateDelegate() => Invoke;");
        Line();
        Open($"private {handler.Result?.DeclaredType ?? "void"} Invoke({parameters})");
        Open($"if (base.Engine is {{ }} {Engine})");
        Line("var reports = base.Reports;");
        Open("try");
        Line(handler.Result is { } result
            ? $"return base.Run<{result.DeclaredType}, {result.Marshaler}>([{values}]);"
            : $"base.Run([{values}]);");
        Close();
        Open($"catch ({RuntimeNames.Exception} error) when (reports)");
        Line($"base.Report({Engine}, error);");
        Close();
        Close();
        if (handler.Result is not null)
        {
            Line();
            Line("return default;");
        }

        Close();
        Close();

        string? Given(HandlerParameter parameter, int index)
        {
            var argument = "a" + Number(index);
            return parameter.Role switch
            {
                HandlerRole.LeftOut => null,
                HandlerRole.Sender when model.Form == BindingForm.Module => "default", // scripts have no object for it
                HandlerRole.Sender => $"{argument} is {model.BoundType} self ? {Engine}.Binding<{model.Binding}>().ToLua(self) : default",
                _ => ToLua(parameter.Conversion!, argument, Engine),
            };
        }
    }

    /// <summary>The name of the function printed for a method, or for overloads, by its place among those of a kind.</summary>
    protected static string FunctionName(string kind, int index) => "Lua" + kind + Number(index);

    protected void Methods(EquatableArray<MethodGroup> groups, string kind)
    {
        for (var i = 0; i < groups.Count; i++)
        {
            Method(groups[i], FunctionName(kind, i));
        }
    }

    // The function of one method, or of its overloads.
    private void Method(MethodGroup group, string name)
    {
        Line();
        var method = group.Overloads[0];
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
        else if (group.Overloads.Any(m => m.Self == SelfForm.Module))
        {
            Line("var self = this;");
        }

        if (method.Event != EventForm.None)
        {
            Event(method);
        }
        else if (group.Overloads.Count == 1)
        {
            Arguments(method);
            Call(method);
        }
        else
        {
            if (group.IsCounted)
            {
                Line("var given = c.GivenCount;");
            }

            foreach (var overload in group.Overloads)
            {
                Open(group.IsCounted ? $"if ({Takes(overload)})" : "");
                if (group.IsCounted && overload.IsAlone)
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

            Line($"return c.NoOverload({Literal(method.Name)}, {Number(method.First)}, {Literal(Overloads.Describe(group.Overloads))});");
        }

        Close();
    }

    // Adds a function to an event, or removes it.
    private void Event(MethodModel method)
    {
        var handler = method.Parameters[0].Conversion;
        var types = $"<{handler.Type}, {handler.Target}>";
        var n = Number(method.First);
        if (method.Event == EventForm.Remove)
        {
            Line($"{method.Target} -= c.Unsubscribe{types}({n});");
        }
        else if (method.Self != SelfForm.Static)
        {
            Open($"{method.Target} += c.Subscribe{types}({n}, self, static (source, handler) =>");
            Line($"var self = ({model.BoundType})source;");
            Line($"{method.Target} -= ({handler.Type})handler;");
            Close(");");
        }
        else
        {
            Line($"{method.Target} += c.Subscribe{types}({n}, null, static (_, handler) => {method.Target} -= ({handler.Type})handler);");
        }

        Line("return 0;");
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
            if (argument.IsType)
            {
                Line(TypeArgument(argument, n, "") + ";");
                continue;
            }

            Line($"{Declaration(argument)} a{n} = {(argument.Nil is { } nil ? $"c[{n}].IsNil ? {nil} : " : "")}{Read(argument, n)};");
        }
    }

    // Calls an overload if the arguments convert.
    private void Try(MethodModel method)
    {
        // First those that cost least, and allocate nothing (D-091).
        var arguments = method.Arguments.Select((a, i) => (Argument: a, N: Number(i + method.First))).OrderBy(a => a.Argument.Cost).ToList();
        foreach (var (argument, n) in arguments)
        {
            if (argument.Nil is { } nil)
            {
                Line($"{(argument.IsList ? Buffer(argument) : argument.Conversion.DeclaredType)} {Converted(argument, n)} = {nil};");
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
        // The arguments, and what is done with a result once the method has returned.
        var arguments = new List<string>();
        var stored = new List<string>();
        var others = new List<string>();
        var next = method.First;
        for (var i = 0; i < method.Parameters.Count; i++)
        {
            var parameter = method.Parameters[i];
            var name = parameter.IsArgument ? "a" + Number(next++) : "o" + Number(i);
            if (parameter.IsType)
            {
                continue; // it is part of the target
            }

            arguments.Add(Pass(parameter, name));
            if (parameter.Passing == Passing.Span)
            {
                stored.Add(name + ".Store();");
            }

            if (parameter.IsResult)
            {
                others.Add(ToLua(parameter.Conversion, name));
            }
        }

        var call = method.Self switch
        {
            SelfForm.Operator => method.Parameters.Count == 1 ? $"({method.Target}a0)" : $"(a0 {method.Target} a1)",
            SelfForm.FirstArgument => $"{method.Target}({string.Join(", ", arguments.Prepend(method.SelfArgument))})",
            _ => $"{method.Target}({string.Join(", ", arguments)})",
        };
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
        Passing.Out => $"out {parameter.Conversion.DeclaredType} {name}",
        Passing.RestSpan or Passing.ReadOnlySpan => $"(global::System.ReadOnlySpan<{parameter.Conversion.DeclaredType}>){name}.Span",
        Passing.Span => name + ".Span",
        Passing.Characters => $"(global::System.ReadOnlySpan<char>){name}",
        Passing.Bytes => name + ".AsSpan()",
        _ => name,
    };

    // Argument n converted, which isn't nil if the parameter says what nil is. Or given a variable, whether it converts.
    private string Read(ParameterModel argument, string n, string? variable = null)
    {
        var conversion = argument.Conversion;
        var types = $"<{conversion.DeclaredType}, {conversion.Marshaler}>";
        var (verb, result) = variable is null ? ("", "") : ("Try", ", out " + variable);
        return argument.Passing switch
        {
            Passing.Rest => $"c.{verb}Rest{types}({n}{result})",
            Passing.RestSpan => $"c.{verb}RestSpan{types}({n}{result})",
            Passing.Span => $"c.{verb}SpanArgument{types}({n}, stored: true{result})",
            Passing.ReadOnlySpan => $"c.{verb}SpanArgument{types}({n}, stored: false{result})",
            _ => conversion.Kind switch
            {
                ConversionKind.BuiltIn => $"c.{verb}Argument<{conversion.Type}>({n}{result})",
                ConversionKind.Binding => $"{Binding(conversion)}.{verb}Argument(ref c, {n}{result})",
                _ => $"c.{verb}Argument{types}({n}{result})",
            },
        };
    }

    // Whether argument n converts. If the parameter says what nil is, its variable has that value already.
    private string TryArgument(ParameterModel argument, string n) =>
        argument.IsType ? TypeArgument(argument, n, "Is")
        : argument.Nil is null ? Read(argument, n, "var " + Converted(argument, n))
        : $"(c[{n}].IsNil || {Read(argument, n, Converted(argument, n))})";

    // Whether argument n names the type, with the verb "Is", or an error if it doesn't.
    private string TypeArgument(ParameterModel argument, string n, string verb) => argument.Conversion.Kind == ConversionKind.Binding
        ? $"{Binding(argument.Conversion)}.{verb}TypeArgument(ref c, {n})"
        : $"c.{verb}TypeArgument({n}, {Literal(argument.Conversion.Display)}u8)";

    /// <summary>A value converted for scripts. Where the engine is in a variable, as in a handler, its name is given.</summary>
    protected string ToLua(Conversion conversion, string expression, string? engine = null) => conversion.Kind switch
    {
        ConversionKind.BuiltIn => $"{RuntimeNames.Convert}<{conversion.Type}>.ToLua({engine ?? ownEngine}, {expression})",
        ConversionKind.Binding => $"{Binding(conversion, engine)}.ToLua({expression})",
        _ => $"{RuntimeNames.Marshal}.ToLua<{conversion.DeclaredType}, {conversion.Marshaler}>({engine ?? ownEngine}, {expression})",
    };

    /// <summary>The binding a type converts through, which needs no lookup if it is the one being written.</summary>
    protected string Binding(Conversion conversion, string? engine = null) =>
        conversion.Target == model.Binding && engine is null ? "base" : $"{engine ?? ownEngine}.Binding<{conversion.Target}>()";
}
