namespace Looah.Runtime.Tests.Interpreter;

/// <summary>
/// Runs the interpreter fixtures and compares what they print with PUC-Rio Lua 5.1.5's output, recorded next to each
/// script as <c>.puc</c> (testing R1).
/// </summary>
public sealed class FixtureTests
{
    public static TheoryData<string> Scripts() => ["execution", "calls", "metatables", "errors", "tracebacks"];

    [Theory]
    [MemberData(nameof(Scripts))]
    public void Output_matches_PUC_Rio(string name)
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Interpreter");
        var expected = File.ReadAllText(Path.Combine(directory, name + ".puc"));
        var actual = TestLua.RunScript(Path.Combine(directory, name + ".lua"));
        AssertSameLines(expected, actual);
    }

    internal static void AssertSameLines(string expected, string actual)
    {
        var e = Lines(expected);
        var a = Lines(actual);
        var mismatches = new List<string>();
        for (var i = 0; i < Math.Max(e.Length, a.Length); i++)
        {
            var el = i < e.Length ? e[i] : "<missing>";
            var al = i < a.Length ? a[i] : "<missing>";
            if (el != al)
            {
                mismatches.Add($"line {i + 1}:\n  expected: {el}\n  actual:   {al}");
            }
        }

        Assert.True(mismatches.Count == 0, string.Join("\n", mismatches.Take(30)));
    }

    private static string[] Lines(string text) => text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
}
