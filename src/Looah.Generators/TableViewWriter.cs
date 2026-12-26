using System.Linq;

namespace Looah.Generators;

/// <summary>Prints the properties of a view of a table, how it is made, and its conversion.</summary>
internal sealed class TableViewWriter(TableViewModel model) : CodeWriter
{
    private const string View = RuntimeNames.NestedView;
    private const string Field = RuntimeNames.ViewField;

    protected override void Type()
    {
        Open(model.Declaration);
        Line($"private readonly {RuntimeNames.TableAccess} {Field};");
        Line();
        Line("/// <summary>Makes a view of a table.</summary>");
        Line("/// <param name=\"engine\">The engine the table belongs to.</param>");
        Line("/// <param name=\"table\">The table.</param>");
        Line($"public {model.Name}({RuntimeNames.Engine} engine, {RuntimeNames.Table} table) => {Field} = new {RuntimeNames.TableAccess}(engine, table);");
        Line();
        Line($"private {model.Name}({RuntimeNames.TableAccess} table) => {Field} = table;");
        Line();
        for (var i = 0; i < model.Properties.Count; i++)
        {
            Property(model.Properties[i], Number(i));
            Line();
        }

        Marshaler();
    }

    private void Property(ViewProperty property, string index)
    {
        Open(property.Declaration);
        if (property.Get is { } get)
        {
            Line($"{get} => {Body("Get", Literal(model.Name.TrimStart('@')))};");
        }

        if (property.Set is { } set)
        {
            Line($"{set} => {Body("Set", "value")};");
        }

        Close();

        string Body(string method, string argument) => property.Conversion is { } conversion
            ? $"{Field}.{method}<{View}, {conversion.DeclaredType}, {conversion.Marshaler}>({index}, {argument})"
            : "throw null!";
    }

    private void Marshaler()
    {
        Line("/// <summary>Converts between the view and the Lua table it is of.</summary>");
        OpenMarshaler("public readonly", View, model.Type, "a table", model.Properties.Select(p => p.Name));
        Line($"public static {RuntimeNames.Value} ToLua({RuntimeNames.Engine} engine, {model.Type} value) => value.{Field}.ToLua(engine);");
        Line();
        OpenTryFromLua(model.Type);
        Open($"if ({RuntimeNames.TableAccess}.TryFromLua<{model.Type}>(ref reading, value, out var table))");
        Line($"result = new {model.Type}(table);");
        Line("return true;");
        Close();
        Line();
        Line("result = default;");
        Line("return false;");
        Close();
    }
}
