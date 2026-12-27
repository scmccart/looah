extern alias generators;
using System.Globalization;
using generators::Looah.Generators;
using IR = generators::Looah.Frontend.Ir;
using LuaCompiler = generators::Looah.Frontend.LuaCompiler;
using CompileResult = generators::Looah.Frontend.CompileResult;

namespace Looah.Generators.Tests;

/// <summary>Scripts made, compiled to C# and loaded inside a test.</summary>
internal static class BuiltScripts
{
    /// <summary>
    /// A set of scripts of any bytes. It skips the generator's reading of files, which takes only UTF-8, and writes the
    /// bytes as an array instead.
    /// </summary>
    public static LuaScriptSet Build(IEnumerable<(string Name, byte[] Source)> scripts)
    {
        var set = new ScriptSetModel("global::Built", "", default, "partial class Built", "", new SourcePlace("", default, default));
        var entries = scripts.Select((s, i) =>
        {
            var literal = $"new byte[] {{ {string.Join(", ", s.Source.Select(b => b.ToString(CultureInfo.InvariantCulture)))} }}";
            var script = ScriptReader.WriteFunctions(s.Name, literal, Compile(s.Source), out _, TestContext.Current.CancellationToken);
            return new ScriptEntry(set, "Script_" + i.ToString(CultureInfo.InvariantCulture), s.Name, "@" + s.Name, script);
        }).ToArray();
        var generation = new Generation(
            [ScriptWriter.Write(new ScriptSet(set, entries.ToEquatable(), default)), "public static partial class Built { }", .. entries.Select(ScriptWriter.Write)]);
        Assert.Empty(generation.CompilerDiagnostics);
        return (LuaScriptSet)generation.Load().GetType("Built")!.GetProperty("All")!.GetValue(null)!;
    }

    /// <summary>What a chunk compiles to.</summary>
    public static IR.Proto Compile(byte[] source) => ((CompileResult.Compiled)LuaCompiler.Compile(source, "=built")).Main;
}
