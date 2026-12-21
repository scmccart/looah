using System.Runtime.CompilerServices;

namespace MiniVm.Tests;

internal static class Corpus
{
    public static string Dir(string sub) => Path.Combine(AppContext.BaseDirectory, "corpus", sub);

    /// <summary>The corpus in the source tree (for blessing expected files).</summary>
    public static string SourceDir(string sub, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "corpus", sub));

    public static TheoryData<string> Conformance() => Names("conformance");

    public static TheoryData<string> All()
    {
        var d = new TheoryData<string>();
        foreach (var f in Directory.GetFiles(Dir("conformance"), "*.lua").Concat(Directory.GetFiles(Dir("bench"), "*.lua")).Order())
            d.Add(Path.GetRelativePath(Path.Combine(AppContext.BaseDirectory, "corpus"), f).Replace('\\', '/'));
        return d;
    }

    private static TheoryData<string> Names(string sub)
    {
        var d = new TheoryData<string>();
        foreach (var f in Directory.GetFiles(Dir(sub), "*.lua").Order()) d.Add(Path.GetFileNameWithoutExtension(f));
        return d;
    }

    public static string Read(string sub, string name) => File.ReadAllText(Path.Combine(Dir(sub), name + ".lua"));

    public static string Expected(string name) =>
        File.ReadAllText(Path.Combine(Dir("conformance"), name + ".expected")).ReplaceLineEndings("\n");

    /// <summary>PUC-Rio Lua 5.1.5's recorded output for a corpus script (see tools/puc-lua.ps1).</summary>
    public static string Puc(string sub, string name) =>
        File.ReadAllText(Path.Combine(Dir(sub), name + ".puc")).ReplaceLineEndings("\n");

    /// <summary>LuaJIT 2.1's recorded output for a corpus script (see tools/luajit.ps1).</summary>
    public static string LuaJit(string sub, string name) =>
        File.ReadAllText(Path.Combine(Dir(sub), name + ".luajit")).ReplaceLineEndings("\n");

    /// <summary>Every corpus script with both a PUC-Rio and a LuaJIT fixture, as (folder, name).</summary>
    public static TheoryData<string, string> BothOracles()
    {
        var d = new TheoryData<string, string>();
        foreach (var f in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "corpus"), "*.luajit", SearchOption.AllDirectories).Order())
            if (File.Exists(Path.ChangeExtension(f, ".puc")))
                d.Add(Path.GetFileName(Path.GetDirectoryName(f)!), Path.GetFileNameWithoutExtension(f));
        return d;
    }

    /// <summary>Runs a script on a variant; output is what it printed, then "error: msg" if it raised.</summary>
    public static string Run(Variant v, string source)
    {
        var w = new StringWriter { NewLine = "\n" };
        var e = new LuaEngine(v, w);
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
}
