using System.Text;

namespace Looah.Conformance.Tests;

/// <summary>
/// Which recording a script is checked against (add-luajit-extensions D1): its .luajit, without the header line, when it
/// has one, else its .puc. The fixtures under Fixtures/Expected are recorded by both recorders.
/// </summary>
public sealed class ExpectedOutputTests
{
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "Expected", name);

    [Fact]
    public void A_script_with_only_a_puc_is_checked_against_it()
    {
        var recording = Recording.Read(Fixture("puc-only.lua"));
        Assert.Null(recording.Problem);
        Assert.Equal("lua5.1", recording.Interpreter.Name);
        Assert.Equal(File.ReadAllBytes(Fixture("puc-only.puc")), recording.Output);
        Assert.Null(Check(Fixture("puc-only.lua")));
    }

    [Fact]
    public void A_luajit_recording_is_preferred_and_its_header_dropped()
    {
        var recording = Recording.Read(Fixture("both.lua"));
        Assert.Null(recording.Problem);
        Assert.Equal("luajit", recording.Interpreter.Name);
        var recorded = File.ReadAllBytes(Fixture("both.luajit"));
        Assert.StartsWith("-- " + Recording.LuaJitVersion + "\n", Encoding.ASCII.GetString(recorded));
        Assert.Equal(recorded[(Recording.LuaJitVersion.Length + 4)..], recording.Output);
        Assert.StartsWith("luajit: both.lua:4: uncaught", Encoding.ASCII.GetString(recording.Output).Split('\n')[1]);
        Assert.Null(Check(Fixture("both.lua")));
        // The same run reported as lua5.1 matches the .puc, so the two recordings differ only where they should.
        Assert.Null(Conformance.Difference(
            File.ReadAllBytes(Fixture("both.puc")),
            Conformance.Run(Tier.All[0], ConformanceScript.Open(Fixture("both.lua")), ReferenceInterpreter.PucRio)));
    }

    [Fact]
    public void A_mismatching_luajit_recording_fails()
    {
        WithCopy(recorded => recorded.Replace("recorded from both", "recorded from neither"), script =>
        {
            var difference = Check(script);
            Assert.NotNull(difference);
            Assert.Contains("line 1:", difference);
        });
    }

    [Fact]
    public void A_luajit_recording_from_another_build_fails()
    {
        WithCopy(recorded => recorded.Replace(Recording.LuaJitVersion, "LuaJIT 2.1.1761786044"), script =>
        {
            Assert.Contains("LuaJIT 2.1.1761786044", Recording.Read(script).Problem);
            Assert.Contains("re-record it with tools/record-luajit.sh", Check(script));
        });
        WithCopy(recorded => recorded[(recorded.IndexOf('\n') + 1)..], script => Assert.NotNull(Check(script)));
    }

    private static string? Check(string script) => Conformance.Check(Tier.All[0], ConformanceScript.Open(script));

    // Runs body on a copy of both.lua in a new directory, beside its .luajit changed by edit, and no .puc.
    private static void WithCopy(Func<string, string> edit, Action<string> body)
    {
        var directory = Directory.CreateTempSubdirectory("looah-expected-");
        try
        {
            var script = Path.Combine(directory.FullName, "both.lua");
            File.Copy(Fixture("both.lua"), script);
            var luajit = edit(Encoding.Latin1.GetString(File.ReadAllBytes(Fixture("both.luajit"))));
            File.WriteAllBytes(Path.ChangeExtension(script, ".luajit"), Encoding.Latin1.GetBytes(luajit));
            body(script);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
