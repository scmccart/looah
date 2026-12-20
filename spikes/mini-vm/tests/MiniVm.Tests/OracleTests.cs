using MoonSharp.Interpreter;

namespace MiniVm.Tests;

/// <summary>
/// The conformance corpus's expected output must agree with an independent Lua (MoonSharp),
/// so the expectations aren't just a recording of mini-vm's own behaviour. Scripts that start
/// with "-- oracle: skip" have hand-checked expectations, with the reason in that comment.
/// Set MINIVM_BLESS=1 to (re)write missing expected files from MoonSharp.
/// </summary>
public class OracleTests
{
    [Theory]
    [MemberData(nameof(Corpus.Conformance), MemberType = typeof(Corpus))]
    public void Expected_output_matches_MoonSharp(string name)
    {
        var source = Corpus.Read("conformance", name);
        if (source.StartsWith("-- oracle: skip", StringComparison.Ordinal)) return;
        var sb = new System.Text.StringBuilder();
        var script = new Script(CoreModules.Preset_SoftSandbox);
        script.Options.DebugPrint = s => sb.Append(s).Append('\n');
        script.DoString(source);
        var oracle = sb.ToString();

        var expectedPath = Path.Combine(Corpus.SourceDir("conformance"), name + ".expected");
        if (Environment.GetEnvironmentVariable("MINIVM_BLESS") == "1" && !File.Exists(expectedPath))
            File.WriteAllText(expectedPath, oracle);

        Assert.Equal(Corpus.Expected(name), oracle);
    }
}
