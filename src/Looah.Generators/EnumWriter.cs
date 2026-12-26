namespace Looah.Generators;

/// <summary>Prints the class that makes an enum's table.</summary>
internal sealed class EnumWriter(EnumModel model) : CodeWriter
{
    protected override void Type()
    {
        if (model.Containers.Count > 0)
        {
            Line("#pragma warning disable CS0108 // a base class can have an enum of the same name");
        }

        Line("/// <summary>Gives the enum to scripts.</summary>");
        Open(model.Declaration);
        Line("/// <summary>A new table of the enum's names and values, which are numbers.</summary>");
        Open($"public static {RuntimeNames.Table} CreateTable({RuntimeNames.Engine} engine)");
        Line("var table = engine.CreateTable();");
        foreach (var value in model.Values)
        {
            // By number, as a value can be one that is an error to use.
            Line($"table[engine.CreateString({Literal(value.Name)})] = {RuntimeNames.Convert}<{model.Type}>.ToLua(engine, ({model.Type})({value.Number}));");
        }

        Line("return table;");
        Close();
    }
}
