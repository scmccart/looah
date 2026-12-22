using System.Globalization;

namespace Looah.StdLib.Tests;

/// <summary>
/// <c>string.format</c>'s %e, %f and %g against PUC-Rio 5.1.5 on glibc (add-string-library D7, task 4.2), recorded by
/// tools/record-format-fixtures.sh into Fixtures/Format, and <c>%.14g</c> against <c>tostring</c> over the same values.
/// </summary>
/// <remarks>
/// The design asks for a million doubles at every precision 0-99; recording that is hundreds of megabytes of text. The
/// corpus is instead about 12,800 doubles: boundaries, ties, every power of two and ten (with the tens' neighbours) and
/// 8,000 pseudo-random doubles. Each has a digest of its outputs at every precision (or a spread of 27 for the powers),
/// about 2.9 million conversions in all; a few values have their full text, so a failure shows what differs.
/// </remarks>
public sealed class FormatPropertyTests
{
    private const long Modulus = 2147483647;

    private static readonly int[] Spread = [0, 1, 2, 3, 4, 5, 6, 7, 9, 10, 13, 14, 15, 16, 17, 18, 20, 25, 30, 40, 50, 60, 70, 80, 90, 98, 99];

    private static readonly int[] Every = [.. Enumerable.Range(0, 100)];

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "Format", name);

    private static double Parse(string text) => double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);

    private sealed class Formatter
    {
        private readonly LuaEngine _engine;
        private readonly LuaValue _format;
        private readonly LuaString[,] _specs = new LuaString[3, 100];

        public Formatter()
        {
            _engine = new LuaEngine();
            _engine.Open(LuaLibraries.String);
            var table = _engine.Globals[_engine.CreateString("string")].AsTable();
            _format = table[_engine.CreateString("format")];
            for (var c = 0; c < 3; c++)
            {
                for (var p = 0; p < 100; p++)
                {
                    _specs[c, p] = _engine.CreateString($"%.{p}{"efg"[c]}");
                }
            }
        }

        public LuaString Format(int conversion, int precision, double value) =>
            _engine.Call(_format, _specs[conversion, precision], value).AsString();

        public LuaString Format(string spec, double value) =>
            _engine.Call(_format, _engine.CreateString(spec), value).AsString();
    }

    [Fact]
    public void Every_recorded_digest_matches_PUC_Rio()
    {
        var formatter = new Formatter();
        var failures = new List<string>();
        var count = 0;
        foreach (var line in File.ReadLines(Fixture("FormatDigests.txt")))
        {
            var fields = line.Split('\t');
            var value = Parse(fields[0]);
            var precisions = fields[1] == "all" ? Every : Spread;
            count++;
            for (var c = 0; c < 3; c++)
            {
                long h = 0;
                foreach (var p in precisions)
                {
                    foreach (var b in formatter.Format(c, p, value).AsSpan())
                    {
                        h = ((h * 31) + b) % Modulus;
                    }

                    h = ((h * 31) + 10) % Modulus;
                }

                if (h != long.Parse(fields[2 + c], CultureInfo.InvariantCulture))
                {
                    failures.Add($"{fields[0]} %{"efg"[c]}: {FirstOutputs(formatter, c, value)}");
                }
            }
        }

        Assert.True(count >= 12_000, $"only {count} recorded values");
        Assert.True(failures.Count == 0, $"{failures.Count} digests differ:\n" + string.Join('\n', failures.Take(30)));
    }

    // What looah prints at a few precisions, to compare by hand with lua5.1.
    private static string FirstOutputs(Formatter formatter, int conversion, double value) =>
        string.Join(" ", new[] { 0, 1, 6, 17, 30 }.Select(p => formatter.Format(conversion, p, value).ToString()));

    [Fact]
    public void Every_recorded_text_matches_PUC_Rio()
    {
        var formatter = new Formatter();
        var failures = new List<string>();
        var count = 0;
        foreach (var line in File.ReadLines(Fixture("FormatText.txt")))
        {
            var fields = line.Split('\t');
            count++;
            var actual = formatter.Format(fields[1], Parse(fields[0])).ToString();
            if (actual != fields[2])
            {
                failures.Add($"{fields[0]} {fields[1]}: {actual}, expected {fields[2]}");
            }
        }

        Assert.True(count >= 5_000, $"only {count} recorded outputs");
        Assert.True(failures.Count == 0, string.Join('\n', failures.Take(30)));
    }

    [Fact]
    public void Format_14g_agrees_with_tostring()
    {
        var formatter = new Formatter();
        var engine = new LuaEngine();
        engine.Open(LuaLibraries.Safe);
        var tostring = engine.Globals[engine.CreateString("tostring")];
        var values = File.ReadLines(Fixture("FormatDigests.txt")).Select(line => Parse(line[..line.IndexOf('\t')]))
            .Concat([double.PositiveInfinity, double.NegativeInfinity, double.NaN, -double.NaN]);
        var failures = new List<string>();
        foreach (var value in values)
        {
            var formatted = formatter.Format("%.14g", value).ToString();
            var text = engine.Call(tostring, value).AsString().ToString();
            if (formatted != text)
            {
                failures.Add($"{value.ToString("R", CultureInfo.InvariantCulture)}: format {formatted}, tostring {text}");
            }
        }

        Assert.True(failures.Count == 0, string.Join('\n', failures.Take(30)));
    }

    [Fact]
    public void The_corpus_has_ties_and_subnormals()
    {
        var values = File.ReadLines(Fixture("FormatDigests.txt")).Select(line => Parse(line[..line.IndexOf('\t')])).ToHashSet();
        Assert.Contains(2.5, values);
        Assert.Contains(1e15 + 0.5, values);
        Assert.Contains(double.Epsilon, values);
        Assert.Contains(values, double.IsSubnormal);
    }
}
