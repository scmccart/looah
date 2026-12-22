namespace Looah.Frontend.Tests;

/// <summary>
/// The local, upvalue, assignment, register, constant and jump limits, with PUC-Rio 5.1.5's messages. Each source is
/// generated here exactly as tools/record-limits.lua generates it, and the expected text is what PUC-Rio's
/// <c>loadstring(source, "=limit")</c> returned (testing R1). Nesting levels are in the syntax-error corpus.
/// </summary>
public class LimitTests
{
    public static TheoryData<string, string> Cases() => new()
    {
        { "main-locals", "limit:201: main function has more than 200 local variables" },
        { "function-locals", "limit:203: function at line 1 has more than 200 local variables" },
        { "upvalues", "limit:62: function at line 62 has more than 60 upvalues" },
        { "upvalues-ok", "ok" },
        { "assign-vars", "limit:1: main function has more than 197 variables in assignment" },
        { "assign-vars-ok", "ok" },
        { "registers", "limit:1: function or expression too complex near '250'" },
        { "registers-locals", "limit:200: function or expression too complex near '51'" },
        { "constants", "constant table overflow" },
        { "jumps", "limit:3: control structure too long near 'end'" },
        { "jumps-then-syntax", "limit:3: control structure too long near 'end'" },
        { "constants-then-syntax", "constant table overflow" },
    };

    /// <summary>
    /// What looah gives where it deviates from PUC-Rio (decision D-047): register and jump limits are found by the code
    /// generator after parsing, so their message has the right text but no <c>near</c>, gives the line where the
    /// construct's last token ended, and loses to a syntax error later in the source.
    /// </summary>
    private static readonly Dictionary<string, string> Deviations = new()
    {
        ["registers"] = "limit:1: function or expression too complex",
        ["registers-locals"] = "limit:200: function or expression too complex",
        ["jumps"] = "limit:2: control structure too long",
        ["jumps-then-syntax"] = "limit:4: unexpected symbol near '='",
        ["constants-then-syntax"] = "limit:2: unexpected symbol near '='",
    };

    [Theory, MemberData(nameof(Cases))]
    public void Limits_match_PUC_Rio(string name, string expected)
    {
        if (Deviations.TryGetValue(name, out var deviation))
        {
            // The same limit worded the same, only without the parser's position.
            if (!name.EndsWith("-then-syntax", StringComparison.Ordinal))
            {
                Assert.StartsWith(Body(deviation), Body(expected), StringComparison.Ordinal);
            }

            expected = deviation;
        }

        foreach (var build in FrontendBuilds.Names)
        {
            var actual = FrontendBuilds.Get(build.Data).Describe(Source(name), "=limit");
            Assert.Equal(expected == "ok" ? "ok" : "error: " + expected, actual.StartsWith("error: ", StringComparison.Ordinal) ? actual : "ok");
        }
    }

    internal static string Source(string name) => name switch
    {
        "main-locals" => Seq("local a{0}", 201, "\n"),
        "function-locals" => "local function f()\n" + Seq("local a{0}", 201, "\n") + "\nend",
        "upvalues" => Seq("local a{0}", 61, "\n") + "\nfunction f() return " + Seq("a{0}", 61, ", ") + " end",
        "upvalues-ok" => Seq("local a{0}", 60, "\n") + "\nfunction f() return " + Seq("a{0}", 60, ", ") + " end",
        "assign-vars" => Seq("a{0}", 199, ", ") + " = 1",
        "assign-vars-ok" => Seq("a{0}", 197, ", ") + " = 1",
        "registers" => "f(" + Seq("{0}", 300, ", ") + ")",
        "registers-locals" => Seq("local a{0} = 1", 199, "\n") + "\nf(" + Seq("{0}", 60, ", ") + ")",
        "constants" => "local t = {" + Seq("{0}", 262200, ",") + "}",
        "jumps" => "while x do\n" + string.Concat(Enumerable.Repeat("x=1 ", 70000)) + "\nend",
        "jumps-then-syntax" => Source("jumps") + "\nx = = 1",
        "constants-then-syntax" => Source("constants") + "\nx = = 1",
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };

    private static string Body(string message) => message[(message.IndexOf(": ", StringComparison.Ordinal) + 2)..];

    private static string Seq(string format, int count, string separator) =>
        string.Join(separator, Enumerable.Range(1, count).Select(i => string.Format(System.Globalization.CultureInfo.InvariantCulture, format, i)));
}
