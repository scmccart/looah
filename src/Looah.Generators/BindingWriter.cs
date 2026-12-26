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
    // The events, as the code names them.
    private readonly List<string> _events = EventMethods(model).Select(m => m.Target).Distinct().ToList();

    private static IEnumerable<MethodModel> EventMethods(BindingModel model) =>
        model.OfObjects.Methods.Concat(model.OfClass.Methods).SelectMany(g => g.Overloads).Where(m => m.Event != EventForm.None);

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

        Constructor(name);
        Line();
        Line($"public static {name} Create({RuntimeNames.Engine} engine) => new {name}(engine);");
        Properties(model.OfObjects.Properties, "Property", model.BoundType + " self, ", "self, ");
        Properties(model.OfClass.Properties, "StaticProperty", "", "");
        Methods(model.OfObjects.Methods, "Method");
        Methods(model.OfClass.Methods, "StaticMethod");
        Methods(model.Metamethods, "Metamethod");
        for (var i = 0; i < _events.Count; i++)
        {
            Remover(EventMethods(model).First(m => m.Target == _events[i]), i);
        }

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
        Open("try");
        Line(handler.Result is { } result
            ? $"return base.Run<{result.DeclaredType}, {result.Marshaler}>([{values}]);"
            : $"base.Run([{values}]);");
        Close();
        Open($"catch ({RuntimeNames.Exception} error) when ({Engine}.Options.HandlerError is not null)");
        Line($"{Engine}.Options.HandlerError(error);");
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
                HandlerRole.Sender => $"{argument} is {model.BoundType} self ? {Engine}.Binding<{model.Binding}>().ToLua(self) : default",
                _ => ToLua(parameter.Conversion!, argument, Engine),
            };
        }
    }

    private void Constructor(string name)
    {
        Line($"private {name}({RuntimeNames.Engine} engine)");
        Line($"    : base(engine, {Literal(model.LuaName)}{(model.Identity ? "" : ", identity: false")}{(model.Extends is null ? "" : $", extends: engine.Binding<{model.Extends}>()")})");
        Open();
        DefineProperties(model.OfObjects.Properties, "Property");
        DefineMethods(model.OfObjects.Methods, "Method");
        DefineProperties(model.OfClass.Properties, "StaticProperty");
        DefineMethods(model.OfClass.Methods, "StaticMethod");
        DefineMethods(model.Metamethods, "Metamethod");
        Close();
    }

    private void DefineProperties(EquatableArray<PropertyModel> properties, string kind)
    {
        for (var i = 0; i < properties.Count; i++)
        {
            var property = properties[i];
            Line($"base.Define{kind}({Literal(property.Name)}, {Number(i)}{(property.Get is null ? ", canRead: false" : "")}{(property.Set is null ? "" : ", canWrite: true")});");
        }
    }

    private void DefineMethods(EquatableArray<MethodGroup> methods, string kind)
    {
        for (var i = 0; i < methods.Count; i++)
        {
            Line($"base.Define{kind}({Literal(methods[i].Name)}, Lua{kind}{Number(i)});");
        }
    }

    // The accessors of the objects' properties, which are given one, or of the class object's.
    private void Properties(EquatableArray<PropertyModel> properties, string kind, string parameter, string argument)
    {
        if (properties.Any(p => p.Get is not null))
        {
            Line();
            Line($"protected override {RuntimeNames.Value} Get{kind}({parameter}int id) => id switch");
            Open();
            for (var i = 0; i < properties.Count; i++)
            {
                if (properties[i].Get is { } get)
                {
                    Line($"{Number(i)} => {ToLua(properties[i].Conversion, get)},");
                }
            }

            Line($"_ => base.Get{kind}({argument}id),");
            Close(";");
        }

        if (properties.Any(p => p.Set is not null))
        {
            Line();
            Open($"protected override void Set{kind}({parameter}int id, {RuntimeNames.Assignment} value)");
            Open("switch (id)");
            for (var i = 0; i < properties.Count; i++)
            {
                if (properties[i].Set is { } set)
                {
                    Open($"case {Number(i)}:");
                    Line(set.Before + Assigned(properties[i].Conversion) + set.After + ";");
                    Line("break;");
                    Close();
                }
            }

            Open("default:");
            Line($"base.Set{kind}({argument}id, value);");
            Line("break;");
            Close();
            Close();
            Close();
        }
    }

    private void Methods(EquatableArray<MethodGroup> groups, string kind)
    {
        for (var i = 0; i < groups.Count; i++)
        {
            Method(groups[i], $"Lua{kind}{Number(i)}");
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
        var arguments = $"({n}, {(method.First > 0 ? "self" : "null")}, {Remover(_events.IndexOf(method.Target))})";
        Line(method.Event == EventForm.Add
            ? $"{method.Target} += c.Subscribe{types}{arguments};"
            : $"{method.Target} -= c.Unsubscribe{types}{arguments};");
        Line("return 0;");
    }

    // What takes a delegate off an event, for a script or when the engine is disposed.
    private void Remover(MethodModel method, int index)
    {
        Line();
        Open($"private static void {Remover(index)}(object? source, global::System.Delegate handler)");
        if (method.First > 0)
        {
            Line($"var self = ({model.BoundType})source!;");
        }

        Line($"{method.Target} -= ({method.Parameters[0].Conversion.Type})handler;");
        Close();
    }

    private static string Remover(int index) => "LuaRemove" + Number(index);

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

    // The value a script assigns.
    private string Assigned(Conversion conversion) => conversion.Kind switch
    {
        ConversionKind.BuiltIn => OrNull(conversion, "value.Value", $"value.Convert<{conversion.Type}>()"),
        ConversionKind.Binding => OrNull(conversion, "value.Value", $"{Binding(conversion)}.Assigned(value)"),
        _ => $"value.Convert<{conversion.DeclaredType}, {conversion.Marshaler}>()",
    };

    private static string OrNull(Conversion conversion, string source, string convert) =>
        conversion.Null == NullForm.None ? convert : $"{source}.IsNil ? null : {convert}";

    // In the binding, or in a handler, which has the engine in a variable.
    private string ToLua(Conversion conversion, string expression, string? engine = null) => conversion.Kind switch
    {
        ConversionKind.BuiltIn => $"{RuntimeNames.Convert}<{conversion.Type}>.ToLua({engine ?? "base.Engine"}, {expression})",
        ConversionKind.Binding => $"{Binding(conversion, engine)}.ToLua({expression})",
        _ => $"{RuntimeNames.Marshal}.ToLua<{conversion.DeclaredType}, {conversion.Marshaler}>({engine ?? "base.Engine"}, {expression})",
    };

    // The binding a type converts through, which needs no lookup if it is the one being written.
    private string Binding(Conversion conversion, string? engine = null) =>
        conversion.Target == model.Binding && engine is null ? "base" : $"{engine ?? "base.Engine"}.Binding<{conversion.Target}>()";
}
