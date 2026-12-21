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

    /// <summary>C# modelling spike: the paths the span lexer changed, which the string lexer must agree on too.</summary>
    [Theory]
    [InlineData("--[[ one\ntwo\nthree ]] local x = = 1", 3, 20)]
    [InlineData("-- trailing comment, no newline", 0, 0)]
    [InlineData("x = 1 -- comment\n-- another\ny = = 2", 3, 5)]
    [InlineData("x = 'a\\nb' y = = 1", 1, 16)]
    public void Comments_and_strings_keep_positions(string source, int line, int column)
    {
        if (line == 0)
        {
            Parser.Parse(source);
            return;
        }

        var ex = Assert.Throws<LuaSyntaxException>(() => Parser.Parse(source));
        Assert.Equal((line, column), (ex.Line, ex.Column));
    }

    [Theory]
    [InlineData("x = 1 2", "unexpected symbol near '2'")]
    [InlineData("x = 1 ..", "unexpected symbol near '<eof>'")]
    [InlineData("local = 1", "<name> expected near '='")]
    [InlineData("x = ends", "")]
    [InlineData("x = nil_ y = whiles", "")]
    public void Messages_quote_the_token_and_keywords_need_whole_words(string source, string message)
    {
        if (message.Length == 0)
        {
            Parser.Parse(source);
            return;
        }

        Assert.EndsWith(message, Assert.Throws<LuaSyntaxException>(() => Parser.Parse(source)).Message);
    }

    [Fact]
    public void Constants_and_names_lex_as_before()
    {
        // Escapes, both quotes, hex and exponents, and enough distinct names to grow the span lexer's name table.
        var names = string.Join("\n", Enumerable.Range(0, 300).Select(i => $"v{i} = {i}"));
        var w = new StringWriter { NewLine = "\n" };
        new MiniVm.LuaEngine(MiniVm.Variant.SwitchPacked, w).Run(names + "\nprint('a\\tb\\65\\\\', \"q'\", 'x\"y', 0xff, 1.5e2, .5, v299, v0, v150)");
        Assert.Equal("a\tbA\\\tq'\tx\"y\t255\t150\t0.5\t299\t0\t150\n", w.ToString());
    }
}
