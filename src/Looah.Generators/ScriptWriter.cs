using System;

namespace Looah.Generators;

/// <summary>Prints the parts of a class marked <c>[LuaScripts]</c>: one with the set, and one for each script.</summary>
internal sealed class ScriptWriter : CodeWriter
{
    private readonly ScriptSetModel _set;
    private readonly Action<ScriptWriter> _body;

    private ScriptWriter(ScriptSetModel set, Action<ScriptWriter> body)
    {
        _set = set;
        _body = body;
    }

    public static string Write(ScriptSet set) => new ScriptWriter(set.Model, writer => writer.All(set)).File(set.Model.Namespace, set.Model.Containers);

    public static string Write(ScriptEntry entry) =>
        new ScriptWriter(entry.Set, writer => writer.Script(entry)).File(
            entry.Set.Namespace, entry.Set.Containers, entry.Script.Functions.Count > 0 ? FunctionWriter.Usings : Array.Empty<string>());

    protected override void Type()
    {
        Open(_set.Declaration);
        _body(this);
    }

    private void All(ScriptSet set)
    {
        // As a literal, which has escapes for what would end the comment's line.
        Line($"/// <summary>The scripts of the folder <c>{Literal(set.Model.Folder).Replace("&", "&amp;").Replace("<", "&lt;")}</c>, by module name.</summary>");
        Line($"public static {RuntimeNames.ScriptSet} {RuntimeNames.AllScripts} {{ get; }} = new {RuntimeNames.ScriptSet}(new {RuntimeNames.Script}[]");
        Open();
        foreach (var script in set.Scripts)
        {
            Line($"new {RuntimeNames.Script}({Literal(script.Module)}, {Literal(script.ChunkName)}, new {script.Class}()),");
        }

        Close(");");
    }

    private void Script(ScriptEntry entry)
    {
        var script = entry.Script;
        Open($"private sealed class {entry.Class} : {RuntimeNames.CompiledScript}");
        Line($"public override global::System.ReadOnlySpan<byte> Source => {script.Source};");
        if (script.Functions.Count == 0)
        {
            return;
        }

        Line();
        Line($"public override ulong Fingerprint => 0x{script.Fingerprint:X16}UL;");
        Line();
        Open($"public override void Bind({RuntimeNames.CompiledFunctions} functions)");
        foreach (var function in script.Functions)
        {
            var index = Number(function.Index);
            Line($"functions.Add({index}, new Code(functions, {index}, {Number(function.Sites)}).F{index}, new byte[] {{ {function.Entries} }});");
        }

        Close();
        Line();
        Open($"private sealed class Code : {RuntimeNames.CompiledData}");
        Open($"public Code({RuntimeNames.CompiledFunctions} functions, int index, int sites) : base(functions, index, sites)");
        Close();
        foreach (var function in script.Functions)
        {
            Line();
            Lines(function.Code);
        }
    }
}
