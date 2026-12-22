using System.Text;

namespace Looah.Frontend.Tests;

/// <summary>
/// Hostile source compiles or is rejected without exhausting the stack, on a thread with a 256 KB stack: long chains
/// are lists (design D2), nesting stops at PUC-Rio's syntax-level limit, and oversized functions are diagnostics
/// (the <c>syntax-errors</c> requirement "Hostile source cannot crash the host").
/// </summary>
public class HostileSourceTests
{
    private const int StackSize = 256 * 1024;
    private const int Links = 100_000;

    /// <summary>Nesting one level under the limit, which PUC-Rio accepts (the corpus covers one level over).</summary>
    private const int DeepestAccepted = 196;

    public static TheoryData<string> Cases() =>
    [
        "add-chain", "and-chain", "or-chain", "compare-chain", "concat-chain", "pow-chain", "call-chain", "field-chain",
        "index-chain", "method-chain", "string-call-chain", "statements", "assignments", "elseif-chain", "table-items",
        "named-items", "returns", "arguments", "deep-parens", "deep-functions", "deep-blocks", "deep-tables",
        "deep-calls", "deep-index", "deep-unary", "deep-if", "deep-loops", "deep-closures", "deep-mixed",
        "too-deep-parens", "too-deep-unary", "too-deep-concat", "too-deep-pow", "too-deep-functions",
        "too-long-and-chain", "too-many-returns", "too-many-loop-locals",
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
        ["too-many-loop-locals"] = "main function has more than 200 local variables",
    };

    [Theory, MemberData(nameof(Cases))]
    public void Compiles_or_rejects_on_a_small_stack(string name)
    {
        var source = Encoding.ASCII.GetBytes(Source(name));
        foreach (var build in FrontendBuilds.Names)
        {
            var frontEnd = FrontendBuilds.Get(build.Data);
            string? result = null;
            Exception? failure = null;
            var thread = new Thread(
                () =>
                {
                    try
                    {
                        result = frontEnd.Describe(source, "=hostile");
                    }
                    catch (Exception e)
                    {
                        failure = e;
                    }
                },
                StackSize);
            thread.Start();
            thread.Join();
            Assert.Null(failure);
            Assert.NotNull(result);
            if (Rejected.TryGetValue(name, out var message))
            {
                Assert.StartsWith("error: hostile:1: " + message, result, StringComparison.Ordinal);
            }
            else
            {
                Assert.False(result.StartsWith("error:", StringComparison.Ordinal), result[..Math.Min(result.Length, 200)]);
            }
        }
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
        "too-many-loop-locals" => Repeat("for i = 1, 2 do ", 65) + Repeat(" end", 65),   // four locals per loop
        "deep-closures" => Repeat("local x = 1; f(function() ", DeepestAccepted / 2) + "return x" + Repeat(" end)", DeepestAccepted / 2),
        "deep-mixed" => "x = " + Repeat("{ f(a[(- ", DeepestAccepted / 5) + "1" + Repeat(")]) }", DeepestAccepted / 5),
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
