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

        Constructor(name);
        Line();
        Line($"public static {name} Create({RuntimeNames.Engine} engine) => new {name}(engine);");
        Properties();
        for (var i = 0; i < model.Methods.Count; i++)
        {
            Method(model.Methods[i], "LuaMethod" + Number(i));
        }

        for (var i = 0; i < model.Metamethods.Count; i++)
        {
            Method(model.Metamethods[i], "LuaMetamethod" + Number(i));
        }
    }

    private void Constructor(string name)
    {
        Line($"private {name}({RuntimeNames.Engine} engine)");
        Line($"    : base(engine, {Literal(model.LuaName)}{(model.Identity ? "" : ", identity: false")}{(model.Extends is null ? "" : $", extends: engine.Binding<{model.Extends}>()")})");
        Open();
        for (var i = 0; i < model.Properties.Count; i++)
        {
            var property = model.Properties[i];
            Line($"base.DefineProperty({Literal(property.Name)}, {Number(i)}{(property.Get is null ? ", canRead: false" : "")}{(property.Set is null ? "" : ", canWrite: true")});");
        }

        for (var i = 0; i < model.Methods.Count; i++)
        {
            Line($"base.DefineMethod({Literal(model.Methods[i].Name)}, LuaMethod{Number(i)});");
        }

        for (var i = 0; i < model.Metamethods.Count; i++)
        {
            Line($"base.DefineMetamethod({Literal(model.Metamethods[i].Name)}, LuaMetamethod{Number(i)});");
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

    private void Method(MethodModel method, string name)
    {
        Line();
        if (method.Self == SelfForm.Context)
        {
            Line($"private int {name}(ref {RuntimeNames.CallContext} c) => {method.Target}(ref c);");
            return;
        }

        Open($"private int {name}(ref {RuntimeNames.CallContext} c)");
        var first = method.Self is SelfForm.Instance or SelfForm.FirstArgument ? 1 : 0;
        if (first > 0)
        {
            Line("var self = base.Self(ref c);");
        }

        for (var i = 0; i < method.Parameters.Count; i++)
        {
            var parameter = method.Parameters[i];
            Line($"{parameter.DeclaredType} a{Number(i + first)} = {Argument(parameter, Number(i + first))};");
        }

        var arguments = Enumerable.Range(first, method.Parameters.Count).Select(i => "a" + Number(i));
        var call = method.Self switch
        {
            SelfForm.Operator => method.Parameters.Count == 1 ? $"({method.Target}a0)" : $"(a0 {method.Target} a1)",
            SelfForm.FirstArgument => $"{method.Target}({string.Join(", ", arguments.Prepend("self"))})",
            _ => $"{method.Target}({string.Join(", ", arguments)})",
        };
        if (method.Result is null)
        {
            Line(call + ";");
            Line("return 0;");
        }
        else
        {
            Line($"return c.Return({ToLua(method.Result, call)});");
        }

        Close();
    }

    // The converted argument n.
    private string Argument(Conversion conversion, string n) => conversion.Kind switch
    {
        ConversionKind.BuiltIn => OrNull(conversion, $"c[{n}]", $"c.Argument<{conversion.Type}>({n})"),
        ConversionKind.Binding => OrNull(conversion, $"c[{n}]", $"{Binding(conversion)}.Argument(ref c, {n})"),
        _ => $"c.Argument<{conversion.DeclaredType}, {conversion.Marshaler}>({n})",
    };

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
