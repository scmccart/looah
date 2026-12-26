using System.Text;
using Looah.Frontend.Diagnostics;
using Looah.Frontend.Lexing;

namespace Looah.Frontend.Tests;

/// <summary>
/// The byte lexer: literals keep their bytes, escapes and line endings follow Lua 5.1, and every token knows where it
/// is (design D1, the <c>lua-syntax</c> literal scenarios and the <c>syntax-errors</c> position scenarios). Error
/// wording is covered against PUC-Rio's own text by <see cref="SyntaxErrorCorpusTests"/>.
/// </summary>
public class LexerTests
{
    [Fact]
    public void UTF8_text_in_a_literal_is_kept_as_bytes() =>
        Assert.Equal(new byte[] { 0xC3, 0xA9 }, Single("'\u00e9'"u8.ToArray()).Value);

    [Fact]
    public void Invalid_UTF8_in_a_literal_is_kept_as_bytes() =>
        Assert.Equal(new byte[] { 0xFF }, Single([(byte)'"', 0xFF, (byte)'"']).Value);

    [Fact]
    public void Bytes_128_to_255_are_name_characters()
    {
        // As in LuaJIT (add-luajit-extensions D3): the lua-syntax "Non-ASCII byte in a name" scenario.
        var tokens = All("caf\u00e9 \u00e9t\u00e9 x\u00e91"u8.ToArray());
        Assert.Equal(["caf\u00e9", "\u00e9t\u00e9", "x\u00e91"], tokens.Where(t => t.Kind == TokenKind.Name).Select(t => t.Name));
        Assert.Equal(4, tokens.Count);
        var compiled = Assert.IsType<CompileResult.Compiled>(LuaCompiler.Compile("local caf\u00e9 = 1 return caf\u00e9"u8.ToArray(), "=x"));
        Assert.Equal("caf\u00e9"u8.ToArray(), ByteText.NameBytes(compiled.Main.Locals[0].Name));
    }

    [Theory]
    [InlineData(new byte[] { 0xFF })]
    [InlineData(new byte[] { 0xC3 })]
    [InlineData(new byte[] { 0xE2, 0x82 })]
    [InlineData(new byte[] { 0xED, 0xA0, 0x80 })]           // an encoded surrogate
    [InlineData(new byte[] { 0xC0, 0x80 })]                 // overlong
    [InlineData(new byte[] { 0xF4, 0x90, 0x80, 0x80 })]     // above U+10FFFF
    [InlineData(new byte[] { 0xF0, 0x9F, 0x98, 0x80, 0x80 })]
    [InlineData(new byte[] { 0x61, 0xF0, 0x90, 0x82, 0x80, 0xDC })]
    public void A_name_keeps_its_bytes_whether_or_not_they_are_UTF8(byte[] name)
    {
        var token = Single(name);
        Assert.Equal(TokenKind.Name, token.Kind);
        Assert.Equal(name, ByteText.NameBytes(token.Name!));

        // Distinct byte sequences stay distinct names, and a global's constant has the exact bytes.
        var other = (byte[])name.Clone();
        other[^1] ^= 1;
        Assert.NotEqual(token.Name, Single(other).Name);
        var main = Assert.IsType<CompileResult.Compiled>(LuaCompiler.Compile((byte[])[.. "return "u8, .. name], "=x")).Main;
        Assert.Equal(name, Assert.IsType<Ir.LuaConstant.String>(main.Constants[0]).Bytes);
    }

    [Fact]
    public void A_message_quotes_a_name_byte_for_byte()
    {
        var rejected = Assert.IsType<CompileResult.Rejected>(LuaCompiler.Compile((byte[])[.. "return x "u8, 0xFF], "=x"));
        Assert.Equal("x:1: '<eof>' expected near '\u00ff'", Encoding.Latin1.GetString(rejected.Error.Render()));
    }

    [Fact]
    public void A_byte_order_mark_before_the_chunk_is_skipped()
    {
        var tokens = All([0xEF, 0xBB, 0xBF, (byte)'x']);
        Assert.Equal([TokenKind.Name, TokenKind.Eof], tokens.Select(t => t.Kind));
        Assert.Equal((1, 1), (tokens[0].Line, tokens[0].Column));

        // Only at the start: elsewhere its bytes are a name.
        Assert.Equal([TokenKind.Name, TokenKind.Name, TokenKind.Eof], All([(byte)'x', (byte)' ', 0xEF, 0xBB, 0xBF]).Select(t => t.Kind));
        Assert.Equal([TokenKind.Name, TokenKind.Eof], All([0xEF, 0xBB, (byte)'x']).Select(t => t.Kind));
    }

    [Theory]
    [InlineData(@"'\x41\x7a'", "Az")]
    [InlineData(@"'\x00\xff\xFF'", "\0\u00ff\u00ff")]
    [InlineData("'a\\z \n\r\n \t\v\fb'", "ab")]
    [InlineData(@"'a\zb'", "ab")]
    [InlineData(@"'\u{48}\u{20AC}'", "H\u00e2\u0082\u00ac")]
    [InlineData(@"'\u{0}\u{7f}\u{80}'", "\0\u007f\u00c2\u0080")]
    [InlineData(@"'\u{10FFFF}'", "\u00f4\u008f\u00bf\u00bf")]
    [InlineData(@"'\u{0000000041}'", "A")]
    public void LuaJIT_escapes(string literal, string expected) =>
        Assert.Equal(Encoding.Latin1.GetBytes(expected), Single(Encoding.Latin1.GetBytes(literal)).Value);

    [Fact]
    public void The_white_space_z_skips_counts_lines()
    {
        var tokens = All("'a\\z\n\n  b' x"u8.ToArray());
        Assert.Equal(3, tokens[1].Line);
    }

    [Theory]
    [InlineData(@"x = 'ab\x4'", "'ab")]
    [InlineData(@"x = 'ab\xg'", "'ab")]
    [InlineData(@"x = '\x", "'")]
    [InlineData(@"x = 'a\u{110000}'", "'a")]
    [InlineData(@"x = 'a\u{d800}'", "'a")]
    [InlineData(@"x = 'a\u48'", "'a")]
    [InlineData(@"x = 'a\u{}'", "'a")]
    [InlineData(@"x = 'a\u{48'", "'a")]
    public void Malformed_LuaJIT_escapes(string source, string near)
    {
        var error = LexError(Encoding.Latin1.GetBytes(source));
        Assert.Equal(LuaDiagnosticKind.InvalidEscapeSequence, Assert.IsType<LuaDiagnostic.Fixed>(error).Kind);
        Assert.Equal(Encoding.Latin1.GetBytes(near), error.Near);
    }

    [Fact]
    public void Decimal_and_unknown_escapes() =>
        Assert.Equal("aA\0q"u8.ToArray(), Single(@"'a\65\0\q'"u8.ToArray()).Value);

    [Theory]
    [InlineData(@"'\a\b\f\n\r\t\v\\\""\''", "\a\b\f\n\r\t\v\\\"'")]
    [InlineData(@"'\0651'", "A1")]
    [InlineData(@"'\255'", "\u00ff")]
    [InlineData("'a\\\nb'", "a\nb")]
    [InlineData("'a\\\r\nb'", "a\nb")]
    [InlineData("'a\\\rb'", "a\nb")]
    public void Escapes(string literal, string expected) =>
        Assert.Equal(Encoding.Latin1.GetBytes(expected), Single(Encoding.Latin1.GetBytes(literal)).Value);

    [Theory]
    [InlineData("[[\nabc]]", "abc")]
    [InlineData("[[\r\nabc]]", "abc")]
    [InlineData("[==[\na]]b]=]c]==]", "a]]b]=]c")]
    [InlineData("[[a\r\nb\n\rc\rd\ne]]", "a\nb\nc\nd\ne")]
    [InlineData(@"[[\n\65]]", @"\n\65")]
    [InlineData("[[a\n\nb]]", "a\n\nb")]
    public void Long_strings(string literal, string expected)
    {
        var token = Single(Encoding.Latin1.GetBytes(literal));
        Assert.Equal(TokenKind.String, token.Kind);
        Assert.Equal(Encoding.Latin1.GetBytes(expected), token.Value);
    }

    [Theory]
    [InlineData("3", 3)]
    [InlineData("3.0", 3)]
    [InlineData("3.1416", 3.1416)]
    [InlineData("314.16e-2", 3.1416)]
    [InlineData("0.31416E1", 3.1416)]
    [InlineData("0xff", 255)]
    [InlineData("0x56", 86)]
    [InlineData(".5", 0.5)]
    [InlineData("1e+2", 100)]
    public void Numbers(string text, double expected)
    {
        var token = Single(Encoding.ASCII.GetBytes(text));
        Assert.Equal(TokenKind.Number, token.Kind);
        Assert.Equal(expected, token.Number);
    }

    [Theory]
    [InlineData("3x")]
    [InlineData("1.2.3")]
    [InlineData("0xg")]
    [InlineData("1e")]
    [InlineData("3..2")]
    public void Malformed_numbers(string text)
    {
        var error = LexError(Encoding.ASCII.GetBytes(text));
        Assert.Equal(LuaDiagnosticKind.MalformedNumber, Assert.IsType<LuaDiagnostic.Fixed>(error).Kind);
        Assert.Equal(Encoding.ASCII.GetBytes(text), error.Near);
    }

    [Fact]
    public void Keywords_and_names()
    {
        var kinds = All("and break do else elseif end false for function if in local nil not or repeat return then true until while _x x1 And"u8.ToArray());
        Assert.Equal(
            [
                TokenKind.And, TokenKind.Break, TokenKind.Do, TokenKind.Else, TokenKind.ElseIf, TokenKind.End, TokenKind.False,
                TokenKind.For, TokenKind.Function, TokenKind.If, TokenKind.In, TokenKind.Local, TokenKind.Nil, TokenKind.Not,
                TokenKind.Or, TokenKind.Repeat, TokenKind.Return, TokenKind.Then, TokenKind.True, TokenKind.Until,
                TokenKind.While, TokenKind.Name, TokenKind.Name, TokenKind.Name, TokenKind.Eof,
            ],
            kinds.Select(t => t.Kind));
        Assert.Equal(["_x", "x1", "And"], kinds.Where(t => t.Kind == TokenKind.Name).Select(t => t.Name));
    }

    [Fact]
    public void Names_are_interned()
    {
        var tokens = All("abc abc"u8.ToArray());
        Assert.Same(tokens[0].Name, tokens[1].Name);
    }

    [Fact]
    public void Operators()
    {
        var kinds = All("+ - * / % ^ # == ~= <= >= < > = ( ) { } [ ] ; : , . .. ... ` $"u8.ToArray()).Select(t => t.Kind);
        Assert.Equal(
            [
                TokenKind.Plus, TokenKind.Minus, TokenKind.Star, TokenKind.Slash, TokenKind.Percent, TokenKind.Caret,
                TokenKind.Hash, TokenKind.Eq, TokenKind.Ne, TokenKind.Le, TokenKind.Ge, TokenKind.Lt, TokenKind.Gt,
                TokenKind.Assign, TokenKind.LParen, TokenKind.RParen, TokenKind.LBrace, TokenKind.RBrace,
                TokenKind.LBracket, TokenKind.RBracket, TokenKind.Semicolon, TokenKind.Colon, TokenKind.Comma,
                TokenKind.Dot, TokenKind.Concat, TokenKind.Dots, TokenKind.Other, TokenKind.Other, TokenKind.Eof,
            ],
            kinds);
    }

    // LuaJIT 3's operators (add-luajit-3-syntax D2): the longest one that fits, even '?.' before a digit.
    [Fact]
    public void Luajit_3_operators()
    {
        Assert.Equal(
            [
                TokenKind.Bang, TokenKind.BangNe, TokenKind.Ampersand, TokenKind.AndAnd, TokenKind.Pipe, TokenKind.PipePipe,
                TokenKind.Tilde, TokenKind.ShiftLeft, TokenKind.ShiftRight, TokenKind.ShiftRightSigned, TokenKind.Question,
                TokenKind.SafeDot, TokenKind.Coalesce, TokenKind.Arrow, TokenKind.Eof,
            ],
            Kinds("! != & && | || ~ << >> ~>> ? ?. ?? ->"));
        Assert.Equal([TokenKind.Name, TokenKind.SafeDot, TokenKind.Number, TokenKind.Eof], Kinds("a?.5"));
        Assert.Equal([TokenKind.Name, TokenKind.SafeDot, TokenKind.Name, TokenKind.Eof], Kinds("a?.b"));
        Assert.Equal([TokenKind.Tilde, TokenKind.Assign, TokenKind.Ne, TokenKind.Eof], Kinds("~ = ~="));
        Assert.Equal([TokenKind.Name, TokenKind.Eof], Kinds("a--> a comment"));
        Assert.Equal([TokenKind.Minus, TokenKind.Gt, TokenKind.Arrow, TokenKind.Gt, TokenKind.Eof], Kinds("- > ->>"));
        Assert.Equal([TokenKind.Coalesce, TokenKind.SafeDot, TokenKind.AndAnd, TokenKind.Ampersand, TokenKind.Eof], Kinds("???.&&&"));

        static IEnumerable<TokenKind> Kinds(string source) => All(Encoding.ASCII.GetBytes(source)).Select(t => t.Kind);
    }

    [Fact]
    public void Comments_are_skipped()
    {
        var tokens = All("a -- line\nb --[[ long\n]] c --[==[\n]] ]==] d --[ not long\ne"u8.ToArray());
        Assert.Equal(["a", "b", "c", "d", "e"], tokens.Where(t => t.Kind == TokenKind.Name).Select(t => t.Name));
        Assert.Equal([1, 2, 3, 4, 5], tokens.Where(t => t.Kind == TokenKind.Name).Select(t => t.Line));
    }

    [Fact]
    public void A_first_line_starting_with_hash_is_not_skipped_by_the_compiler() =>
        // As in PUC-Rio, skipping "#!" belongs to file loading (luaL_loadfile), not to compiling a string.
        Assert.Equal("error: input:1: unexpected symbol near '#'", FrontendBuilds.Direct.Describe("#!/usr/bin/lua\nx = 1"));

    [Fact]
    public void Positions_count_lines_and_columns_in_bytes()
    {
        // Line endings: LF, CR LF, LF CR and CR each count once.
        var tokens = All("a\nb\r\nc\n\rd\re  \t f\n  [[\n\n]] g \u00e9"u8.ToArray());
        Assert.Equal(
            [(1, 1), (2, 1), (3, 1), (4, 1), (5, 1), (5, 6), (6, 3), (8, 4), (8, 6), (8, 8)],   // é is one name of two bytes
            tokens.Select(t => (t.Line, t.Column)));
    }

    [Fact]
    public void A_token_after_a_long_comment_or_string_has_its_own_position()
    {
        var tokens = All("x = 1\n--[[ a\nlong\ncomment ]] y = [[\nlong\nstring]]   )\n"u8.ToArray());
        var paren = tokens.Single(t => t.Kind == TokenKind.RParen);
        Assert.Equal((6, 12), (paren.Line, paren.Column));
        var y = tokens.Single(t => t.Name == "y");
        Assert.Equal((4, 12), (y.Line, y.Column));
    }

    [Theory]
    // Tokens as PUC-Rio 5.1.5 reports them (checked with lua5.1).
    [InlineData("'abc", "UnfinishedString", 1, "<eof>")]
    [InlineData("x = 'a\nb'", "UnfinishedString", 1, "'a")]
    [InlineData("\n\n[[abc", "UnfinishedLongString", 3, "<eof>")]
    [InlineData("--[[abc\n", "UnfinishedLongComment", 2, "<eof>")]
    [InlineData("'\\300'", "EscapeSequenceTooLarge", 1, "'")]
    [InlineData("[=x", "InvalidLongStringDelimiter", 1, "[=")]
    public void Lexical_errors_carry_kind_line_and_token(string source, string kind, int line, string near)
    {
        var error = Assert.IsType<LuaDiagnostic.Fixed>(LexError(Encoding.Latin1.GetBytes(source)));
        Assert.Equal((Enum.Parse<LuaDiagnosticKind>(kind), line), (error.Kind, error.Line));
        Assert.Equal(Encoding.Latin1.GetBytes(near), error.Near);
    }

    // Messages recorded from PUC-Rio 5.1.5's loadstring(source, "=c"): a string is quoted with its delimiters around
    // its decoded value.
    [Theory]
    [InlineData("x = 1 \"a\\tb\"", "c:1: unexpected symbol near '\"a\tb\"'")]
    [InlineData("x = 1 [==[\nab]==]", "c:2: unexpected symbol near '[==[ab]==]'")]
    [InlineData("x = 1 [[q]]", "c:1: unexpected symbol near '[[q]]'")]
    [InlineData("x = 1 'z'", "c:1: unexpected symbol near ''z''")]
    public void A_string_is_quoted_as_PUC_Rio_buffered_it(string source, string expected)
    {
        foreach (var build in FrontendBuilds.All)
        {
            Assert.Equal("error: " + expected, build.Describe(source, "=c"));
        }
    }

    [Fact]
    public void Lookahead_does_not_move()
    {
        var lexer = new Lexer("a b c"u8.ToArray(), "=x");
        lexer.Next();
        Assert.Equal("b", lexer.Lookahead().Name);
        Assert.Equal("a", lexer.Current.Name);
        lexer.Next();
        Assert.Equal("b", lexer.Current.Name);
        lexer.Next();
        Assert.Equal("c", lexer.Current.Name);
    }

    [Fact]
    public void LastLine_is_where_the_previous_token_ended()
    {
        var lexer = new Lexer("a [[\n\n]]\n\nb"u8.ToArray(), "=x");
        lexer.Next();
        lexer.Next();   // the long string, ending on line 3
        lexer.Next();   // b, on line 5
        Assert.Equal((5, 3), (lexer.Current.Line, lexer.LastLine));
    }

    private static Token Single(byte[] source)
    {
        var tokens = All(source);
        Assert.Equal(2, tokens.Count);
        Assert.Equal(TokenKind.Eof, tokens[1].Kind);
        return tokens[0];
    }

    private static List<Token> All(byte[] source)
    {
        var lexer = new Lexer(source, "=x");
        var tokens = new List<Token>();
        do
        {
            lexer.Next();
            tokens.Add(lexer.Current);
        }
        while (lexer.Current.Kind != TokenKind.Eof);

        return tokens;
    }

    private static LuaDiagnostic LexError(byte[] source) =>
        Assert.Throws<CompileError>(() => All(source)).Diagnostic;
}
