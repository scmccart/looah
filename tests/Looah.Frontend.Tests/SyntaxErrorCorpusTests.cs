using System.Text;
using Looah.Frontend.Diagnostics;

namespace Looah.Frontend.Tests;

/// <summary>
/// Each broken script under Fixtures/SyntaxErrors is rejected with exactly the message PUC-Rio 5.1.5 gives, byte for
/// byte, recorded by tools/record-frontend-fixtures.sh (testing R1, types-and-errors R4), or LuaJIT 2.1 gives where
/// the entry is about one of its extensions.
/// </summary>
public class SyntaxErrorCorpusTests
{
    public static TheoryData<string, string> Scripts()
    {
        var data = new TheoryData<string, string>();
        foreach (var file in Directory.GetFiles(Fixtures.Path("SyntaxErrors"), "*.lua").Order(StringComparer.Ordinal))
        {
            data.Add(Path.GetFileName(file), FrontendBuilds.Net10);
            data.Add(Path.GetFileName(file), FrontendBuilds.NetStandard);
        }

        return data;
    }

    [Fact]
    public void The_corpus_has_at_least_60_scripts() =>
        Assert.True(Directory.GetFiles(Fixtures.Path("SyntaxErrors"), "*.lua").Length >= 60);

    [Theory, MemberData(nameof(Scripts))]
    public void Message_matches_PUC_Rio(string script, string build)
    {
        var path = Path.Combine(Fixtures.Path("SyntaxErrors"), script);
        // A .luajit is recorded by tools/record-luajit.sh --syntax-errors.
        var expected = Recording.Read(path);
        Assert.Null(expected.Problem);
        var actual = FrontendBuilds.Get(build).RenderError(File.ReadAllBytes(path), "=input");
        Assert.NotNull(actual);
        Assert.Equal(Latin1(expected.Output), Latin1(actual));
    }

    [Fact]
    public void Every_script_has_one_recording()
    {
        foreach (var file in Directory.GetFiles(Fixtures.Path("SyntaxErrors"), "*.lua"))
        {
            Assert.True(
                File.Exists(Path.ChangeExtension(file, ".puc")) ^ File.Exists(Path.ChangeExtension(file, ".luajit")),
                Path.GetFileName(file) + " needs exactly one of .puc and .luajit");
        }
    }

    private static string Latin1(byte[] bytes) => Encoding.Latin1.GetString(bytes);
}
