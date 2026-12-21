using System.Runtime.CompilerServices;

namespace MiniVm.Tables.Tests;

internal static class Support
{
    public static readonly TableLayout[] Layouts = [TableLayout.Dictionary, TableLayout.Node, TableLayout.Open, TableLayout.Shaped];

    public static TheoryData<TableLayout> AllLayouts() => new(Layouts);

    public static string Dir(string sub) => Path.Combine(AppContext.BaseDirectory, "corpus", sub);

    public static string SourceDir(string sub, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "corpus", sub));

    public static string Read(string sub, string name) => File.ReadAllText(Path.Combine(Dir(sub), name + ".lua"));

    public static string? Expected(string sub, string name)
    {
        var p = Path.Combine(Dir(sub), name + ".expected");
        return File.Exists(p) ? File.ReadAllText(p).ReplaceLineEndings("\n") : null;
    }

    /// <summary>Runs a script; output is what it printed, then "error: msg" if it raised.</summary>
    public static string Run(TableLayout layout, string source, bool specialize = true)
    {
        var w = new StringWriter { NewLine = "\n" };
        var e = new LuaEngine(Variant.SwitchPacked, w, layout: layout, specializeTables: specialize);
        try
        {
            e.Run(source);
        }
        catch (LuaException ex)
        {
            w.Write("error: " + ex.Message + "\n");
        }

        return w.ToString();
    }

    public static string MoonSharp(string source)
    {
        var sb = new System.Text.StringBuilder();
        var script = new global::MoonSharp.Interpreter.Script(global::MoonSharp.Interpreter.CoreModules.Preset_SoftSandbox);
        script.Options.DebugPrint = s => sb.Append(s).Append('\n');
        script.DoString(source);
        return sb.ToString();
    }

    public static void FullCollect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}
