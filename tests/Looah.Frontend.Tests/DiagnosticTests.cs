using System.Text;
using Looah.Frontend.Diagnostics;

namespace Looah.Frontend.Tests;

/// <summary>Diagnostics carry data, render PUC-Rio's text, and shorten chunk names as PUC-Rio does (design D6).</summary>
public class DiagnosticTests
{
    public static TheoryData<int> ChunkNameCases()
    {
        var data = new TheoryData<int>();
        for (var i = 0; i < ChunkNames().Count; i++)
        {
            data.Add(i);
        }

        return data;
    }

    [Theory, MemberData(nameof(ChunkNameCases))]
    public void Chunk_names_are_shortened_as_PUC_Rio_does(int index)
    {
        var (name, expected) = ChunkNames()[index];
        var rejected = Assert.IsType<CompileResult.Rejected>(LuaCompiler.Compile("x = = 1"u8.ToArray(), name));
        Assert.Equal(Encoding.Latin1.GetString(expected), Encoding.Latin1.GetString(rejected.Error.Render()));
    }

    [Fact]
    public void A_diagnostic_has_a_kind_position_and_token()
    {
        var source = "x = 1\n--[[ a\nlong\ncomment ]] y = [[\nlong\nstring]]   )\n"u8.ToArray();
        var rejected = Assert.IsType<CompileResult.Rejected>(LuaCompiler.Compile(source, "=c"));
        var error = Assert.IsType<LuaDiagnostic.Fixed>(rejected.Error);
        Assert.Equal(LuaDiagnosticKind.UnexpectedSymbol, error.Kind);
        Assert.Equal(6, error.Line);
        Assert.Equal(12, error.Column);
        Assert.Equal(")"u8.ToArray(), error.Near);
        Assert.Equal("c:6: unexpected symbol near ')'", error.Message);
    }

    [Fact]
    public void An_unclosed_block_names_its_opener()
    {
        var rejected = Assert.IsType<CompileResult.Rejected>(LuaCompiler.Compile("x = 1\n\nif x then\n  y = 2\n"u8.ToArray(), "=c"));
        var error = Assert.IsType<LuaDiagnostic.ExpectedToClose>(rejected.Error);
        Assert.Equal(("end", "if", 3, 5), (error.Token, error.Opener, error.OpenLine, error.Line));
        Assert.Equal("c:5: 'end' expected (to close 'if' at line 3) near '<eof>'", error.Message);
    }

    [Fact]
    public void A_limit_names_the_function_and_no_token()
    {
        var source = "local function f()\n" + string.Concat(Enumerable.Range(0, 201).Select(i => $"local a{i}\n")) + "end";
        var rejected = Assert.IsType<CompileResult.Rejected>(LuaCompiler.Compile(Encoding.ASCII.GetBytes(source), "=c"));
        var error = Assert.IsType<LuaDiagnostic.LimitExceeded>(rejected.Error);
        Assert.Equal((1, 200, "local variables"), (error.FunctionLine, error.Max, error.What));
        Assert.Null(error.Near);
        Assert.Equal("c:203: function at line 1 has more than 200 local variables", error.Message);
    }

    [Fact]
    public void Fixed_text_kinds_refuse_kinds_with_data() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new LuaDiagnostic.Fixed(LuaDiagnosticKind.Expected, "=c", 1, 1, null));

    [Fact]
    public void A_null_chunk_name_is_misuse() =>
        Assert.Throws<ArgumentNullException>(() => LuaCompiler.Compile(ReadOnlyMemory<byte>.Empty, null!));

    private static List<(string Name, byte[] Message)> ChunkNames()
    {
        var names = File.ReadAllLines(Path.Combine(Fixtures.Path(""), "ChunkNames.txt")).Where(l => !l.StartsWith('#')).ToList();
        var messages = File.ReadAllLines(Path.Combine(Fixtures.Path(""), "ChunkNames.puc"));
        Assert.Equal(names.Count, messages.Length);
        return [.. names.Zip(messages, (n, m) => (Encoding.UTF8.GetString(Convert.FromHexString(n)), Convert.FromHexString(m)))];
    }
}
