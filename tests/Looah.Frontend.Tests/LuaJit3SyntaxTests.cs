using System.Text;
using Looah.Frontend.Diagnostics;
using Looah.Frontend.Ir;

namespace Looah.Frontend.Tests;

/// <summary>
/// What the recorded scripts in tests/conformance/luajit/syntax/ can't show of LuaJIT 3's syntax (add-luajit-3-syntax):
/// the code it compiles to, that both builds agree, and what a diagnostic says besides its message.
/// </summary>
public class LuaJit3SyntaxTests
{
    [Fact]
    public void Constant_bit_operations_fold_to_what_the_operations_give()
    {
        double[] numbers =
        [
            0, 1, 5, 31, 32, 33, 0.5, 1.5, 2.5, 0.49999, 255, 1e300, 1e15, 2147483647, 2147483647.5, 2147483648, 4294967295,
            4294967296, 4294967297, 9007199254740994, 1125899906842624,
        ];
        (string Op, Func<double, double, double> Run)[] operators =
        [
            ("&", LuaArithmetic.BAnd), ("|", LuaArithmetic.BOr), ("~", LuaArithmetic.BXor),
            ("<<", LuaArithmetic.Shl), (">>", LuaArithmetic.Shr), ("~>>", LuaArithmetic.Sar),
        ];
        var all = new StringBuilder();
        foreach (var a in numbers)
        {
            foreach (var b in numbers)
            {
                var (left, right) = (Literal(a), Literal(b));
                foreach (var (op, run) in operators)
                {
                    AssertFolds($"{left} {op} {right}", run(a, b));
                    AssertFolds($"(-{left}) {op} {right}", run(-a, b));
                }
            }

            AssertFolds("~" + Literal(a), LuaArithmetic.BNot(a));
        }

        var listings = FrontendBuilds.All.Select(b => b.Describe(all.ToString())).ToArray();
        Assert.DoesNotContain("error: ", listings[0], StringComparison.Ordinal);
        Assert.Equal(listings[0], listings[1]);

        static string Literal(double value) => value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

        void AssertFolds(string expression, double expected)
        {
            all.Append("x = ").Append(expression).Append('\n');
            var main = Compile("return " + expression);
            Assert.Equal([OpCode.LoadK, OpCode.Return, OpCode.Return], main.Code.ToArray().Select(Instruction.GetOp));
            Assert.Equal(expected, Assert.IsType<LuaConstant.Number>(Assert.Single(main.Constants.ToArray())).Value);
        }
    }

    [Fact]
    public void Both_builds_compile_the_recorded_scripts_alike()
    {
        foreach (var file in Directory.GetFiles(Fixtures.Path("Syntax"), "*.lua"))
        {
            var source = File.ReadAllBytes(file);
            var listings = FrontendBuilds.All.Select(b => b.Describe(source, "=s")).ToArray();
            Assert.DoesNotContain("error: ", listings[0], StringComparison.Ordinal);
            Assert.Equal(listings[0], listings[1]);
            IrVerifier.AssertValid(Compile(Encoding.Latin1.GetString(source)));
        }
    }

    [Fact]
    public void Continue_leaves_a_loops_breaks_as_they_were()
    {
        // A label makes breaks close captured locals too (D-076); continue is a hidden one that must not.
        const string loop = "local f while true do local x = 1 {0} if f then break end f = function() return x end end";
        Assert.Equal(1, Closes(""));
        Assert.Equal(1, Closes("if g then continue end"));
        Assert.Equal(2, Closes("::top:: if g then continue end"));

        static int Closes(string before) => Compile(string.Format(null, loop, before)).Code.ToArray().Count(i => Instruction.GetOp(i) == OpCode.Close);
    }

    [Fact]
    public void A_continue_closes_captured_locals_with_its_jump()
    {
        const string source = "while a do local x = 1 f = function() return x end if x then continue end g() end";
        var jumps = Compile(source).Code.ToArray().Where(i => Instruction.GetOp(i) == OpCode.Jmp).Select(Instruction.GetA);
        Assert.Equal(1, jumps.Max());
    }

    // The word is read ahead, over a line break, and 5.1's code has the lines it had.
    [Theory]
    [InlineData("const")]
    [InlineData("continue")]
    public void A_name_that_may_start_a_statement_keeps_its_lines(string word)
    {
        const string source = "WORD\n=\n1\nWORD\n.x\n=\n2\nWORD(\n3)\nWORD\n'a'\n";
        foreach (var build in FrontendBuilds.All)
        {
            var other = build.Describe(source.Replace("WORD", "a_name", StringComparison.Ordinal));
            Assert.DoesNotContain("error: ", other, StringComparison.Ordinal);
            Assert.Equal(other.Replace("a_name", word, StringComparison.Ordinal), build.Describe(source.Replace("WORD", word, StringComparison.Ordinal)));

            // LuaJIT gives this error too, but not for its own two words; looah keeps 5.1's rule for every name.
            Assert.Equal("error: input:2: ambiguous syntax (function call x new statement) near '('", build.Describe(word + "\n(3)"));
        }
    }

    [Fact]
    public void A_diagnostic_has_the_directives_line_and_the_real_one()
    {
        var error = Reject("x = 1\n\n# 100 \"other.lua\"\ny = 2\nz = = 3");
        Assert.Equal((101, 5), (error.Line, error.PhysicalLine));
        Assert.Equal("other.lua:101: unexpected symbol near '='", error.Message);

        error = Reject("x = 1\n\nz = = 3");
        Assert.Equal((3, 3), (error.Line, error.PhysicalLine));

        error = Reject("x = 1\n# 2 x");
        Assert.Equal((LuaDiagnosticKind.MalformedLineDirective, 2, 2), (error.Kind, error.Line, error.PhysicalLine));
    }

    [Fact]
    public void A_limit_of_a_chunk_with_directives_has_no_physical_line()
    {
        var tooMany = "return " + string.Join(", ", Enumerable.Repeat("a", 300));
        Assert.Equal(1, Reject(tooMany).PhysicalLine);
        var error = Reject("# 7\n" + tooMany);
        Assert.Equal((7, 0), (error.Line, error.PhysicalLine));
    }

    [Theory]
    [InlineData("# 1\n", true)]
    [InlineData("# 1", true)]
    [InlineData("#1 \"a.lua\"\r\nx", true)]
    [InlineData("\u00ef\u00bb\u00bf# 1\n", true)]
    [InlineData("#!/usr/bin/lua\n", false)]
    [InlineData("# a comment\n", false)]
    [InlineData("# 2024 My script\n", false)]
    [InlineData("# 1 \"a\n", false)]
    [InlineData("#t\n", false)]
    [InlineData(" # 1\n", false)]
    [InlineData("x\n# 1\n", false)]
    [InlineData("#", false)]
    [InlineData("", false)]
    public void A_directive_on_the_first_line_is_recognised(string source, bool expected) =>
        Assert.Equal(expected, LuaCompiler.StartsWithLineDirective(Encoding.Latin1.GetBytes(source)));

    private static LuaDiagnostic Reject(string source) =>
        Assert.IsType<CompileResult.Rejected>(LuaCompiler.Compile(Encoding.Latin1.GetBytes(source), "=input")).Error;

    private static Proto Compile(string source)
    {
        var result = LuaCompiler.Compile(Encoding.Latin1.GetBytes(source), "=input");
        return result is CompileResult.Rejected r ? throw new InvalidOperationException(r.Error.Message) : ((CompileResult.Compiled)result).Main;
    }
}
