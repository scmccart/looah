using MiniVm.Frontend;

namespace MiniVm.Tests;

public class ParserTests
{
    [Theory]
    [MemberData(nameof(Corpus.All), MemberType = typeof(Corpus))]
    public void Every_corpus_script_parses(string relative)
    {
        var block = Parser.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "corpus", relative)));
        Assert.NotEmpty(block.Stats);
    }

    [Theory]
    [InlineData("local x = = 1", 1, 11)]
    [InlineData("print('a')\nif x then\n  y = 1\n", 4, 1)]
    [InlineData("local t = {1, 2\nprint(t)", 2, 1)]
    [InlineData("x = 'unterminated", 1, 5)]
    public void Malformed_script_reports_its_position(string source, int line, int column)
    {
        var ex = Assert.Throws<LuaSyntaxException>(() => Parser.Parse(source));
        Assert.Equal(line, ex.Line);
        Assert.Equal(column, ex.Column);
        Assert.StartsWith($"{line}:{column}:", ex.Message);
    }

    [Fact]
    public void Method_call_parses_as_a_call_with_a_method_name()
    {
        var call = ((CallStat)Parser.Parse("obj:method(1, 2)").Stats[0]).Call;
        Assert.Equal("method", call.Method);
        Assert.Equal("obj", Assert.IsType<NameExpr>(call.Function).Name);
        Assert.Equal(2, call.Args.Count);
    }

    [Fact]
    public void Generic_for_parses_names_and_expressions()
    {
        var f = Assert.IsType<ForInStat>(Parser.Parse("for k, v in pairs(t) do end").Stats[0]);
        Assert.Equal(["k", "v"], f.Names);
        Assert.Single(f.Exprs);
    }

    [Fact]
    public void Precedence_follows_Lua_5_1()
    {
        var b = Parser.Parse("x = 1 + 2 * 3 ^ 2 ^ 1 .. 'a' .. 'b'");
        var e = ((AssignStat)b.Stats[0]).Values[0];
        // .. is lowest here and right-associative: (1 + 2*3^(2^1)) .. ('a' .. 'b')
        var cat = Assert.IsType<BinaryExpr>(e);
        Assert.Equal(Tok.DotDot, cat.Op);
        Assert.Equal(Tok.DotDot, Assert.IsType<BinaryExpr>(cat.Right).Op);
        var sum = Assert.IsType<BinaryExpr>(cat.Left);
        Assert.Equal(Tok.Plus, sum.Op);
        var pow = Assert.IsType<BinaryExpr>(Assert.IsType<BinaryExpr>(sum.Right).Right);
        Assert.Equal(Tok.Caret, pow.Op);
        Assert.Equal(Tok.Caret, Assert.IsType<BinaryExpr>(pow.Right).Op);
    }
}
