namespace Looah.Generators;

/// <summary>Prints the part of a <c>[LuaModule]</c> class that makes it a library.</summary>
internal sealed class ModuleWriter(BindingModel model) : MemberWriter(model, "c.Engine")
{
    private readonly BindingModel _model = model;

    protected override void Type()
    {
        var (values, functions) = _model.OfClass;
        Open($"{_model.Declaration} : {RuntimeNames.Library}");
        Line("/// <inheritdoc/>");
        Line($"public override string Name => {Literal(_model.LuaName)};");
        Line();
        Line("/// <inheritdoc/>");
        Open($"public override void Install({RuntimeNames.Engine} engine)");
        Line($"var table = {(_model.IsGlobal ? "engine.Globals" : $"engine.CreateTable(0, {Number(values.Count + functions.Count)})")};");
        for (var i = 0; i < functions.Count; i++)
        {
            var name = Literal(functions[i].Name);
            Line($"table[engine.CreateString({name})] = engine.CreateFunction({name}, {FunctionName(Kind, i)});");
        }

        foreach (var value in values)
        {
            Line($"table[engine.CreateString({Literal(value.Name)})] = {ToLua(value.Conversion, value.Get!, "engine")};");
        }

        if (!_model.IsGlobal)
        {
            Line($"engine.Globals[engine.CreateString({Literal(_model.LuaName)})] = table;");
        }

        Line($"{RuntimeNames.InstallHook}(engine, table);");
        Close();
        Line();
        Line("/// <summary>Adds to the module what isn't generated, once the rest is in its table.</summary>");
        Line($"partial void {RuntimeNames.InstallHook}({RuntimeNames.Engine} engine, {RuntimeNames.Table} table);");
        Methods(functions, Kind);
        Handlers();
    }

    private const string Kind = "Function";
}
