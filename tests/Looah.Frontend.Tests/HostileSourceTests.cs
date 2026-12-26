using System.Text;

namespace Looah.Frontend.Tests;

/// <summary>
/// Hostile source compiles or is rejected without exhausting the stack, on threads of 256 KB and 128 KB: long chains
/// are lists (design D2), nesting stops at PUC-Rio's syntax-level limit or when the stack runs low (D-067), and
/// oversized functions are diagnostics (the <c>syntax-errors</c> requirement "Hostile source cannot crash the host").
/// </summary>
public class HostileSourceTests
{
    private const int SmallStack = 256 * 1024;

    /// <summary>The default for a new .NET thread on Windows; Linux and macOS give more.</summary>
    private const int UsualStack = 1024 * 1024;

    /// <summary>Smaller than the stack .NET keeps in reserve on 64-bit (D-067).</summary>
    private const int TinyStack = 128 * 1024;

    private const int Links = 100_000;

    /// <summary>Nesting one level under the limit, which PUC-Rio accepts (the corpus covers one level over).</summary>
    private const int DeepestAccepted = 196;

    public static TheoryData<string> Cases() =>
    [
        "add-chain", "and-chain", "or-chain", "compare-chain", "concat-chain", "pow-chain", "call-chain", "field-chain",
        "index-chain", "method-chain", "string-call-chain", "statements", "assignments", "elseif-chain", "table-items",
        "named-items", "returns", "arguments", "deep-parens", "deep-functions", "deep-blocks", "deep-tables",
        "deep-calls", "deep-index", "deep-unary", "deep-if", "deep-loops", "deep-repeat", "deep-local-functions",
        "deep-closures", "deep-mixed",
        "too-deep-parens", "too-deep-unary", "too-deep-concat", "too-deep-pow", "too-deep-functions",
        "too-long-and-chain", "too-many-returns", "too-many-loop-locals",

        // LuaJIT 3's syntax (add-luajit-3-syntax D12).
        "safe-chain", "coalesce-chain", "bor-chain", "continues", "constants", "directives", "semicolons",
        "deep-conditional", "deep-conditional-middle", "deep-short-functions", "too-long-safe-chain", "too-deep-conditional",
        "too-deep-conditional-middle", "too-deep-short-functions", "too-deep-bnot",
    ];

    /// <summary>The cases PUC-Rio 5.1.5 rejects too, with the text its message starts with after the position.</summary>
    private static readonly Dictionary<string, string> Rejected = new()
    {
        ["too-deep-parens"] = "chunk has too many syntax levels",
        ["too-deep-unary"] = "chunk has too many syntax levels",
        ["too-deep-concat"] = "chunk has too many syntax levels",
        ["too-deep-pow"] = "chunk has too many syntax levels",
        ["too-deep-functions"] = "chunk has too many syntax levels",
        ["too-long-and-chain"] = "control structure too long",
        ["too-many-returns"] = "function or expression too complex",
        ["too-long-safe-chain"] = "control structure too long",
        ["too-deep-conditional"] = "chunk has too many syntax levels",
        ["too-deep-conditional-middle"] = "chunk has too many syntax levels",
        ["too-deep-short-functions"] = "chunk has too many syntax levels",
        ["too-deep-bnot"] = "chunk has too many syntax levels",
        ["too-many-loop-locals"] = "main function has more than 200 local variables",
    };

    /// <summary>
    /// On a small stack every case compiles or is rejected. The deepest nesting PUC-Rio accepts may run out of stack
    /// first, and is then rejected as too many syntax levels instead of crashing (D-067).
    /// </summary>
    [Theory, MemberData(nameof(Cases))]
    public void Compiles_or_rejects_on_a_small_stack(string name)
    {
        foreach (var frontEnd in FrontendBuilds.All)
        {
            // The long chains are loops, so only nesting is worth the slow second run on the tiny stack.
            foreach (var stackSize in name.Contains("deep-") ? (int[])[SmallStack, TinyStack] : [SmallStack])
            {
                var message = Compile(frontEnd, Encoding.ASCII.GetBytes(Source(name)), stackSize);
                if (message is null)
                {
                    Assert.False(Rejected.ContainsKey(name), "compiled, but PUC-Rio rejects it");
                }
                else if (!message.StartsWith("hostile:1: chunk has too many syntax levels", StringComparison.Ordinal))
                {
                    Assert.True(Rejected.TryGetValue(name, out var expected), message);
                    Assert.StartsWith("hostile:1: " + expected, message, StringComparison.Ordinal);
                }
            }
        }
    }

    /// <summary>A thread smaller than .NET's reserve still compiles shallow code (D-067).</summary>
    [Fact]
    public void Shallow_code_compiles_on_a_tiny_stack()
    {
        var source = "local t = { f(1), g { h(2) } }\nfor i = 1, 3 do if t[i] then return (t[i] + 1) * 2 end end\n"u8.ToArray();
        foreach (var frontEnd in FrontendBuilds.All)
        {
            var message = Compile(frontEnd, source, TinyStack);
            Assert.True(message is null, message);
        }
    }

    /// <summary>On a thread of the usual size, what PUC-Rio accepts compiles and what it rejects is rejected.</summary>
    [Theory, MemberData(nameof(Cases))]
    public void Matches_PUC_Rio_on_a_usual_stack(string name)
    {
        foreach (var frontEnd in FrontendBuilds.All)
        {
            var message = Compile(frontEnd, Encoding.ASCII.GetBytes(Source(name)), UsualStack);
            if (Rejected.TryGetValue(name, out var expected))
            {
                Assert.NotNull(message);
                Assert.StartsWith("hostile:1: " + expected, message, StringComparison.Ordinal);
            }
            else
            {
                Assert.True(message is null, message);
            }
        }
    }

    private static string? Compile(FrontendBuild frontEnd, byte[] source, int stackSize)
    {
        var error = TestThread.Run(() => frontEnd.RenderError(source, "=hostile"), stackSize);
        return error is null ? null : Encoding.Latin1.GetString(error);
    }

    [Theory, MemberData(nameof(Cases))]
    public void Every_compiled_prototype_verifies(string name)
    {
        if (LuaCompiler.Compile(Encoding.ASCII.GetBytes(Source(name)), "=hostile") is CompileResult.Compiled compiled)
        {
            IrVerifier.AssertValid(compiled.Main);
        }
    }

    private static string Source(string name) => name switch
    {
        "add-chain" => "x = " + Join("a", " + ", Links),
        // Each 'and' or 'or' joins a jump list by walking it, as PUC-Rio does, so long ones are quadratic in both.
        "and-chain" => "x = " + Join("a", " and ", 30_000),
        "or-chain" => "x = " + Join("a", " or ", 30_000),
        "too-long-and-chain" => "x = " + Join("a", " and ", 50_000),
        "compare-chain" => "x = " + Join("a", " < ", Links),
        "concat-chain" => "x = " + Join("a", " .. ", DeepestAccepted - 1),
        "pow-chain" => "x = " + Join("a", " ^ ", DeepestAccepted - 1),
        "call-chain" => "f" + Repeat("()", Links),
        "field-chain" => "x = a" + Repeat(".b", Links),
        "index-chain" => "x = a" + Repeat("[1]", Links),
        "method-chain" => "a" + Repeat(":m()", Links),
        "string-call-chain" => "f" + Repeat("'s'", Links),
        "statements" => Repeat("f()\n", Links),
        "assignments" => Repeat("x = 1\n", Links),
        "elseif-chain" => "if a then " + Repeat("elseif a then ", 10_000) + "end",
        "table-items" => "x = {" + Join("a", ", ", Links) + "}",
        "named-items" => "x = {" + string.Join(", ", Enumerable.Range(0, Links).Select(i => $"k{i} = 1")) + "}",
        "returns" => "return " + Join("a", ", ", 240),
        "too-many-returns" => "return " + Join("a", ", ", Links),
        "arguments" => "f(" + Join("1", ", ", 240) + ")",
        "deep-parens" => "x = " + Repeat("(", DeepestAccepted) + "a" + Repeat(")", DeepestAccepted),
        "deep-functions" => Repeat("x = function() ", DeepestAccepted / 2) + Repeat(" end", DeepestAccepted / 2),
        "deep-blocks" => Repeat("do ", DeepestAccepted) + Repeat(" end", DeepestAccepted),
        "deep-tables" => "x = " + Repeat("{", DeepestAccepted) + Repeat("}", DeepestAccepted),
        "deep-calls" => "x = " + Repeat("f(", DeepestAccepted) + Repeat(")", DeepestAccepted),
        "deep-index" => "x = " + Repeat("a[", DeepestAccepted) + "1" + Repeat("]", DeepestAccepted),
        "deep-unary" => "x = " + Repeat("- ", DeepestAccepted) + "a",
        "deep-if" => Repeat("if a then ", DeepestAccepted) + Repeat(" end", DeepestAccepted),
        "deep-loops" => Repeat("while a do repeat ", DeepestAccepted / 2) + Repeat(" until a end", DeepestAccepted / 2),
        "deep-repeat" => Repeat("repeat ", DeepestAccepted) + Repeat(" until a", DeepestAccepted),
        "deep-local-functions" => Repeat("local function f() ", DeepestAccepted / 2) + Repeat(" end", DeepestAccepted / 2),
        "too-many-loop-locals" => Repeat("for i = 1, 2 do ", 65) + Repeat(" end", 65),   // four locals per loop
        "deep-closures" => Repeat("local x = 1; f(function() ", DeepestAccepted / 2) + "return x" + Repeat(" end)", DeepestAccepted / 2),
        "deep-mixed" => "x = " + Repeat("{ f(a[(- ", DeepestAccepted / 5) + "1" + Repeat(")]) }", DeepestAccepted / 5),
        "safe-chain" => "x = a" + Repeat("?.b", 40_000),
        "too-long-safe-chain" => "x = a" + Repeat("?.b", Links),
        "coalesce-chain" => "x = " + Join("a", " ?? ", Links),
        "bor-chain" => "x = " + Join("a", " | ", Links),
        "continues" => "while a do " + Repeat("if a then continue end ", 10_000) + "end",
        // Each function's parameter is looked up among the constants in scope.
        "constants" => string.Concat(Enumerable.Range(0, 190).Select(i => $"const c{i} = 1 ")) + Repeat("f(x -> x) ", 50_000),
        "directives" => Repeat("\n# 1 \"n\"", Links) + "\nx = 1",
        "semicolons" => Repeat(";", Links),
        "deep-conditional" => "x = " + Repeat("a ? b : ", DeepestAccepted) + "c",
        "deep-conditional-middle" => "x = " + Repeat("a ? (", DeepestAccepted / 2) + "b" + Repeat(") : c", DeepestAccepted / 2),
        "deep-short-functions" => "x = " + Repeat("a -> ", DeepestAccepted / 2) + "a",
        "too-deep-conditional" => "x = " + Repeat("a ? b : ", Links) + "c",
        "too-deep-conditional-middle" => "x = " + Repeat("a ? (", Links),
        "too-deep-short-functions" => "x = " + Repeat("a -> ", Links) + "a",
        "too-deep-bnot" => "x = " + Repeat("~", Links) + "a",
        "too-deep-parens" => "x = " + Repeat("(", Links) + "a" + Repeat(")", Links),
        "too-deep-unary" => "x = " + Repeat("not ", Links) + "a",
        "too-deep-concat" => "x = " + Join("a", " .. ", Links),
        "too-deep-pow" => "x = " + Join("a", " ^ ", Links),
        "too-deep-functions" => Repeat("function f() ", Links),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };

    private static string Repeat(string text, int count) => new StringBuilder(text.Length * count).Insert(0, text, count).ToString();

    private static string Join(string item, string separator, int count) => string.Join(separator, Enumerable.Repeat(item, count));
}
