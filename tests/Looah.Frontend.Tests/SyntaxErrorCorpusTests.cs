using System.Text;
using Looah.Frontend.Diagnostics;

namespace Looah.Frontend.Tests;

/// <summary>
/// Each broken script under Fixtures/SyntaxErrors is rejected with exactly the message PUC-Rio 5.1.5 gives, byte for
/// byte, recorded by tools/record-frontend-fixtures.sh (testing R1, types-and-errors R4).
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
        var expected = File.ReadAllBytes(Path.ChangeExtension(path, ".puc"));
        if (build == FrontendBuilds.Net10)
        {
            var result = LuaCompiler.Compile(File.ReadAllBytes(path), "=input");
            var rejected = Assert.IsType<CompileResult.Rejected>(result);
            Assert.Equal(Latin1(expected), Latin1(rejected.Error.Render()));
        }
        else
        {
            // The other build is seen through .NET strings, which decode the message as UTF-8.
            var described = FrontendBuilds.Get(build).Describe(File.ReadAllBytes(path), "=input");
            Assert.Equal("error: " + Encoding.UTF8.GetString(expected), described);
        }
    }

    private static string Latin1(byte[] bytes) => Encoding.Latin1.GetString(bytes);
}
