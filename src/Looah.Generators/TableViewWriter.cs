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
        var arguments = property.Conversion is { } conversion ? $"<{View}, {conversion.DeclaredType}, {conversion.Marshaler}>" : null;
        if (property.Get is { } get)
        {
            Line($"{get} => {(arguments is null ? "throw null!" : $"{Field}.Get{arguments}({index}, {Literal(model.Name.TrimStart('@'))})")};");
        }

        if (property.Set is { } set)
        {
            Line($"{set} => {(arguments is null ? "throw null!" : $"{Field}.Set{arguments}({index}, value)")};");
        }

        Close();
    }

    private void Marshaler()
    {
        Line("/// <summary>Converts between the view and the Lua table it is of.</summary>");
        Open($"public readonly struct {View} : {RuntimeNames.Marshaler}<{model.Type}>, {RuntimeNames.TableKeys}");
        Line("public static string Expected => \"a table\";");
        Line();
        Line($"static global::System.ReadOnlySpan<string> {RuntimeNames.TableKeys}.Keys => new string[] {{ {string.Join(", ", model.Properties.Select(p => Literal(p.Name)))} }};");
        Line();
        Line($"public static {RuntimeNames.Value} ToLua({RuntimeNames.Engine} engine, {model.Type} value) => value.{Field}.ToLua();");
        Line();
        Open($"public static bool TryFromLua(ref {RuntimeNames.Reading} reading, {RuntimeNames.Value} value, [global::System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out {model.Type} result)");
        Open($"if ({RuntimeNames.TableAccess}.TryFromLua(ref reading, value, out var table))");
        Line($"result = new {model.Type}(table);");
        Line("return true;");
        Close();
        Line();
        Line("result = default;");
        Line("return false;");
        Close();
    }
}
