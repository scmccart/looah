using Looah.Frontend.Ir;

namespace Looah.Frontend.Tests;

/// <summary>
/// The code <c>goto</c> compiles to (add-luajit-extensions D2): a JMP whose A closes the upvalues of the blocks it
/// leaves, set only when a closure captured one of their locals, never on the JMP after a test; and labels that are jump
/// targets. Its rules and messages are recorded from LuaJIT in tests/conformance/luajit/goto/ and in the syntax-error
/// corpus; what the closing does at run time is luajit/goto/closures.lua.
/// </summary>
public class GotoTests
{
    [Fact]
    public void Goto_is_a_name_where_no_goto_statement_starts()
    {
        foreach (var source in new[] { "local goto = 1 return goto", "goto = 1", "goto(1)", "goto.x = 1", "local t = { goto = 1 } return t.goto", "return goto" })
        {
            Assert.IsType<CompileResult.Compiled>(LuaCompiler.Compile(Bytes(source), "=g"));
        }
    }

    [Fact]
    public void A_goto_leaving_a_block_with_a_captured_local_closes_it()
    {
        var main = Compile("local a do local x = 1 f = function() return x end goto out end ::out::");
        Assert.Equal([2], Gotos(main).Select(Instruction.GetA));   // closes from register 1, x
    }

    [Fact]
    public void A_goto_leaving_only_blocks_without_captures_closes_nothing()
    {
        var main = Compile("do local x = 1 do local y = 2 goto out end f = function() return x end end ::out::");
        Assert.Equal([1], Gotos(main).Select(Instruction.GetA));   // the outer block captured x: from register 0

        main = Compile("for i = 1, 3 do local x = i if i == 2 then goto continue end print(x) ::continue:: end");
        Assert.Equal([0], Gotos(main).Select(Instruction.GetA));
    }

    [Fact]
    public void A_backward_goto_closes_from_its_label_when_a_local_after_the_label_is_captured()
    {
        var main = Compile("local i = 0 ::top:: local x = i f = function() return x end i = i + 1 if i < 3 then goto top end");
        Assert.Equal([2], Gotos(main).Select(Instruction.GetA));   // the label stands at level 1: x is register 1

        main = Compile("local i = 0 ::top:: local x = i i = i + 1 if i < 3 then goto top end");
        Assert.Equal([0], Gotos(main).Select(Instruction.GetA));
    }

    [Fact]
    public void Only_the_gotos_JMP_closes_never_a_tests()
    {
        // The if's false exit is pending when the goto is emitted: it is patched to land on the goto's JMP, not chained.
        var main = Compile("do local x = 1 f = function() return x end if x then g() end goto out end ::out::");
        IrVerifier.AssertValid(main);
        var code = main.Code.ToArray();
        var closing = Gotos(main).Single();
        Assert.Equal(1, Instruction.GetA(closing));
        Assert.All(
            code.Where((op, pc) => Instruction.GetOp(op) == OpCode.Jmp && pc > 0 && Instruction.GetOp(code[pc - 1]) == OpCode.Test),
            jmp => Assert.Equal(0, Instruction.GetA(jmp)));
    }

    [Fact]
    public void A_break_after_a_label_closes_a_local_captured_later_in_the_source()
    {
        // What it does at run time is luajit/goto/breaks.lua. A label elsewhere, or none, leaves 5.1's code alone.
        const string loop = "local f while true do local x = 1 {0} if f then break end f = function() return x end {1} end";
        Assert.Equal(1, Closes(string.Format(null, loop, "", "")));                      // the block's own end
        Assert.Equal(1, Closes(string.Format(null, loop, "", "") + " ::later::"));
        Assert.Equal(2, Closes(string.Format(null, loop, "::top::", "goto top")));       // and the break

        static int Closes(string source) =>
            Compile(source).Code.ToArray().Count(i => Instruction.GetOp(i) == OpCode.Close);
    }

    /// <summary>
    /// Resolving labels takes work in proportion to the source: one <c>load</c> can't be interrupted (engine R4, D-076).
    /// Nothing is timed. A resolver that scans the block's gotos and labels for each label needs tens of billions of
    /// steps per case, minutes each, and shows as a test run that doesn't end.
    /// </summary>
    [Theory]
    [InlineData("labels")]
    [InlineData("gotos and labels")]
    [InlineData("sibling blocks")]
    [InlineData("backward gotos")]
    [InlineData("nested blocks")]
    public void Many_gotos_and_labels_resolve_in_near_linear_work(string name)
    {
        const int labels = 300_000;
        const int gotos = 60_000;   // two instructions each at most, within the longest jump
        var numbers = Enumerable.Range(0, labels);
        var source = name switch
        {
            "labels" => string.Concat(numbers.Select(i => $"::a{i}:: do end ")),
            "gotos and labels" => Repeat("goto a ", gotos) + string.Concat(numbers.Select(i => $"::b{i}:: do end ")) + "::a::",
            "sibling blocks" => Repeat("goto a ", gotos) + Repeat("do ::a:: end ", labels) + "::a::",
            "backward gotos" => string.Concat(numbers.Select(i => $"::a{i}:: do end ")) + Repeat("goto a7 ", gotos),
            // Each innermost block leaves the same 190 blocks, whose nesting is walked once, not once per goto.
            _ => "local x " + Repeat("do ", 190) + Repeat("do goto a end ", gotos) + Repeat("end ", 190) + "::a::",
        };
        var expected = name == "labels" ? 0 : gotos;
        Assert.Equal(expected, Compile(source).Code.ToArray().Count(i => Instruction.GetOp(i) == OpCode.Jmp));
    }

    [Fact]
    public void A_goto_closes_from_the_outermost_block_it_leaves_that_has_a_captured_local()
    {
        // The blocks stand at levels 1, 2, 3 and 4, and the captures are known only after the gotos. Both gotos leave the
        // innermost block; the second time, its way out is already known.
        const string source = "local a do local b do local c do local d do local e goto out goto mid end end {0} ::mid:: end end ::out:: a = 1";
        int[] Closing(string capture) => [.. Gotos(Compile(string.Format(null, source, capture))).Select(Instruction.GetA)];
        Assert.Equal([0, 0], Closing(""));
        Assert.Equal([2, 0], Closing("f = function() return b end"));
        Assert.Equal([3, 0], Closing("f = function() return c end"));
        Assert.Equal([2, 0], Closing("f = function() return b, c end"));
    }

    [Fact]
    public void A_label_is_a_jump_target_that_LOADNIL_does_not_merge_across()
    {
        // At a function's start registers are nil, so "local a local b" needs no LOADNIL; after a label it does.
        Assert.DoesNotContain(Compile("local a local b").Code.ToArray(), i => Instruction.GetOp(i) == OpCode.LoadNil);
        Assert.Contains(Compile("local a ::l:: local b goto l").Code.ToArray(), i => Instruction.GetOp(i) == OpCode.LoadNil);
    }

    [Fact]
    public void Each_goto_jumps_to_its_label()
    {
        var main = Compile("goto b ::a:: x = 1 ::b:: y = 2 goto a");
        var code = main.Code.ToArray();
        var targets = GotoPcs(main).Select(pc => pc + 1 + Instruction.GetSBx(code[pc])).ToArray();
        Assert.Equal(OpCode.SetGlobal, Instruction.GetOp(code[targets[0] + 1]));   // b: LOADK, SETGLOBAL y
        Assert.Equal(1, targets[1]);                                               // a: just after the first JMP
    }

    [Fact]
    public void Both_builds_compile_gotos_alike()
    {
        const string source = "for i = 1, 3 do local x = i f = function() return x end if i == 2 then goto c end ::c:: end "
            + "local n = 0 ::top:: local y = n g = function() return y end n = n + 1 if n < 3 then goto top end";
        var listings = FrontendBuilds.All.Select(b => b.Describe(source)).ToArray();
        Assert.DoesNotContain("error", listings[0], StringComparison.Ordinal);
        Assert.Equal(listings[0], listings[1]);
    }

    private static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

    private static byte[] Bytes(string source) => System.Text.Encoding.UTF8.GetBytes(source);

    private static Proto Compile(string source)
    {
        var main = Assert.IsType<CompileResult.Compiled>(LuaCompiler.Compile(Bytes(source), "=g")).Main;
        IrVerifier.AssertValid(main);
        return main;
    }

    // The scripts above have no else, while or generic for, so their only JMPs are the gotos' and those after tests.
    private static uint[] Gotos(Proto main) => GotoPcs(main).Select(pc => main.Code[pc]).ToArray();

    private static int[] GotoPcs(Proto main)
    {
        var code = main.Code.ToArray();
        return Enumerable.Range(0, code.Length)
            .Where(pc => Instruction.GetOp(code[pc]) == OpCode.Jmp
                && !(pc > 0 && Instruction.GetOp(code[pc - 1]) is OpCode.Eq or OpCode.Lt or OpCode.Le or OpCode.Test or OpCode.TestSet))
            .ToArray();
    }
}
