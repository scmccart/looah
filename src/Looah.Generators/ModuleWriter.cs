namespace Looah.Generators;

/// <summary>Prints the part of a <c>[LuaModule]</c> class that makes it a library.</summary>
internal sealed class ModuleWriter(BindingModel model) : MemberWriter(model, "c.Engine")
{
    private const string Kind = "Function";

    protected override void Type()
    {
        var (values, functions) = Model.OfClass;
        Open($"{Model.Declaration} : {RuntimeNames.Library}");
        Line("/// <inheritdoc/>");
        Line($"public override string Name => {Literal(Model.LuaName)};");
        Line();
        Line("/// <inheritdoc/>");
        Open($"public override void Install({RuntimeNames.Engine} engine)");
        Line($"var table = {(Model.IsGlobal ? "engine.Globals" : $"engine.CreateTable(0, {Number(values.Count + functions.Count)})")};");
        for (var i = 0; i < functions.Count; i++)
        {
            SetField("table", functions[i].Name, $"engine.CreateFunction({Literal(functions[i].Name)}, {FunctionName(Kind, i)})");
        }

        foreach (var value in values)
        {
            SetField("table", value.Name, ToLua(value.Conversion, value.Get!, "engine"));
        }

        if (!Model.IsGlobal)
        {
            SetField("engine.Globals", Model.LuaName, "table");
        }

        Line($"{RuntimeNames.InstallHook}(engine, table);");
        Close();
        Line();
        Line("/// <summary>Adds to the module what isn't generated, once the rest is in its table.</summary>");
        Line($"partial void {RuntimeNames.InstallHook}({RuntimeNames.Engine} engine, {RuntimeNames.Table} table);");
        Methods(functions, Kind);
        Handlers();
    }
}
