using System.Linq;

namespace Looah.Generators;

/// <summary>Prints the binding of a class.</summary>
/// <remarks>
/// What the runtime's base class gives is written <c>base.X</c>: a <c>[LuaBinding]</c> class has members of the host's, which
/// can have the same names.
/// </remarks>
internal sealed class BindingWriter(BindingModel model) : MemberWriter(model, "base.Engine")
{
    private readonly BindingModel _model = model;

    protected override void Type()
    {
        var isObject = _model.Form == BindingForm.Object;
        var name = isObject ? RuntimeNames.NestedBinding : _model.Declaration.Substring(_model.Declaration.LastIndexOf(' ') + 1);
        var bases = $"{RuntimeNames.ObjectBinding}<{_model.BoundType}>, {RuntimeNames.BindingInterface}<{name}>";
        if (isObject)
        {
            Open($"{_model.Declaration} : {RuntimeNames.ObjectInterface}");
            Line($"{RuntimeNames.ObjectBinding} {RuntimeNames.ObjectInterface}.GetLuaBinding({RuntimeNames.Engine} engine) => engine.Binding<{name}>();");
            Line();
            Line("/// <summary>How scripts see the class.</summary>");
            Open($"public {(_model.Extends is null ? "" : "new ")}sealed class {name} : {bases}");
        }
        else
        {
            Open($"{_model.Declaration} : {bases}");
        }

        Constructor(name);
        Line();
        Line($"public static {name} Create({RuntimeNames.Engine} engine) => new {name}(engine);");
        Properties(_model.OfObjects.Properties, "Property", _model.BoundType + " self, ", "self, ");
        Properties(_model.OfClass.Properties, "StaticProperty", "", "");
        Methods(_model.OfObjects.Methods, "Method");
        Methods(_model.OfClass.Methods, "StaticMethod");
        Methods(_model.Metamethods, "Metamethod");
        Handlers();
    }

    private void Constructor(string name)
    {
        Line($"private {name}({RuntimeNames.Engine} engine)");
        Line($"    : base(engine, {Literal(_model.LuaName)}{(_model.Identity ? "" : ", identity: false")}{(_model.Extends is null ? "" : $", extends: engine.Binding<{_model.Extends}>()")})");
        Open();
        DefineProperties(_model.OfObjects.Properties, "Property");
        DefineMethods(_model.OfObjects.Methods, "Method");
        DefineProperties(_model.OfClass.Properties, "StaticProperty");
        DefineMethods(_model.OfClass.Methods, "StaticMethod");
        DefineMethods(_model.Metamethods, "Metamethod");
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
            Line($"base.Define{kind}({Literal(methods[i].Name)}, {FunctionName(kind, i)});");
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

    // The value a script assigns.
    private string Assigned(Conversion conversion) => conversion.Kind switch
    {
        ConversionKind.BuiltIn => OrNull(conversion, "value.Value", $"value.Convert<{conversion.Type}>()"),
        ConversionKind.Binding => OrNull(conversion, "value.Value", $"{Binding(conversion)}.Assigned(value)"),
        _ => $"value.Convert<{conversion.DeclaredType}, {conversion.Marshaler}>()",
    };

    private static string OrNull(Conversion conversion, string source, string convert) =>
        conversion.Null == NullForm.None ? convert : $"{source}.IsNil ? null : {convert}";
}
