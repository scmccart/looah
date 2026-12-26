using System.Collections.Generic;
using System.Linq;

namespace Looah.Generators;

/// <summary>Prints the conversion of a type to and from a table. It is nested in the type, so it can use private members.</summary>
internal sealed class ShapeWriter(ShapeModel model) : CodeWriter
{
    private const string Shape = RuntimeNames.NestedShape;

    // The values read are m0, m1 and so on, by the member's index, which is also that of its key.
    private readonly List<(ShapeMember Member, string Index)> _members = model.Members.Select((m, i) => (m, Number(i))).ToList();

    protected override void Type()
    {
        Open(model.Declaration);
        Line("/// <summary>Converts the type to and from a Lua table.</summary>");
        Open($"public {(model.HidesBase ? "new " : "")}readonly struct {Shape} : {RuntimeNames.Marshaler}<{model.Type}>, {RuntimeNames.TableKeys}");
        Line($"public static string Expected => {Literal("a " + model.Name)};");
        Line();
        Line($"static global::System.ReadOnlySpan<string> {RuntimeNames.TableKeys}.Keys => new string[] {{ {string.Join(", ", model.Members.Select(m => Literal(m.Name)))} }};");
        Line();
        Write();
        Line();
        Read();
    }

    private void Write()
    {
        var signature = $"public static {RuntimeNames.Value} ToLua({RuntimeNames.Engine} engine, {model.Type} value)";
        if (model.IsRefused)
        {
            Line(signature + " => default;");
            return;
        }

        Open(signature);
        Line($"var keys = engine.TableKeys<{Shape}>();");
        Line($"var table = {RuntimeNames.Marshal}.CreateTable(engine, 0, {Number(_members.Count)});");
        if (model.Extra is { } extra)
        {
            Line($"{RuntimeNames.Marshal}.AddOthers(table, value.{extra});");
        }

        foreach (var (member, i) in _members)
        {
            Line($"table.RawSet(keys[{i}], {RuntimeNames.Marshal}.ToLua<{member.Conversion.DeclaredType}, {member.Conversion.Marshaler}>(engine, value.{member.Member}));");
        }

        Line($"return new {RuntimeNames.Value}(table);");
        Close();
    }

    private void Read()
    {
        Line($"public static bool TryFromLua(ref {RuntimeNames.Reading} reading, {RuntimeNames.Value} value, [global::System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out {model.Type} result)");
        Open();
        Line("result = default;");
        if (model.IsRefused)
        {
            Line("return false;");
            Close();
            return;
        }

        Require($"reading.TryEnter(value, out {RuntimeNames.Table}? table)");
        Line($"var keys = reading.Engine.TableKeys<{Shape}>();");
        foreach (var (member, i) in _members.Where(m => m.Member.Role != ShapeRole.None))
        {
            Require($"reading.Read<{member.Read.DeclaredType}, {member.Read.Marshaler}>(table, keys[{i}], out var m{i})");
        }

        if (model.RefusesOthers || model.Extra is not null)
        {
            Require(model.RefusesOthers ? "reading.RefuseOthers(table, keys)" : $"reading.TakeOthers(table, keys, out {RuntimeNames.Table}? others)");
        }

        Line("reading.Leave();");
        var initialized = model.Initialized.Select(m => $"{m.Member} = {Text(m.Value)}").ToList();
        Line($"result = new {model.Type}({string.Join(", ", model.Arguments.Select(Text))}){(initialized.Count == 0 ? "" : $" {{ {string.Join(", ", initialized)} }}")};");
        foreach (var (member, i) in _members.Where(m => m.Member.Role == ShapeRole.Assigned))
        {
            Open($"if (m{i} is {{ }} v{i})");
            Line(member.Init is { } init ? $"Set{i}({(init.IsStruct ? "ref " : "")}result, v{i});" : $"result.{member.Member} = v{i};");
            Close();
            Line();
        }

        if (model.Extra is { } extra)
        {
            Line($"result.{extra} = others;");
        }

        Line("return true;");
        Close();
        foreach (var (member, i) in _members)
        {
            if (member is { Role: ShapeRole.Assigned, Init: { } init })
            {
                Line();
                Line($"[global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Method, Name = {Literal(init.Method)})]");
                Line($"private static extern void Set{i}({(init.IsStruct ? "ref " : "")}{init.Owner} self, {member.Conversion.DeclaredType} value);");
            }
        }
    }

    private void Require(string call)
    {
        Open($"if (!{call})");
        Line("return false;");
        Close();
        Line();
    }

    private static string Text(ShapeArgument value) => value switch
    {
        { Member: null } => value.Fallback ?? "default",
        { Fallback: null } => "m" + Number(value.Member.Value),
        _ => $"m{Number(value.Member.Value)} ?? {value.Fallback}",
    };
}
