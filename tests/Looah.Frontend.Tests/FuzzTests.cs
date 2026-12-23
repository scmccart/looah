using System.Text;

namespace Looah.Frontend.Tests;

/// <summary>
/// Random bytes, and truncated and mutated corpus scripts, from a fixed seed: every input gives a result without an
/// exception, and every compiled prototype passes the IR verifier (types-and-errors R3, design D3).
/// </summary>
public class FuzzTests
{
    private const int Inputs = 100_000;

    // Fragments that steer mutations towards interesting syntax rather than only lexical errors.
    private static readonly string[] Fragments =
    [
        " ", "\n", "(", ")", "{", "}", "[", "]", "[[", "]]", "[==[", "--", "--[[", "'", "\"", "\\", "...", "..", ".", ":", ",",
        ";", "=", "==", "~=", "<", "<=", "+", "-", "*", "/", "%", "^", "#", "and", "or", "not", "nil", "true", "false",
        "local", "function", "end", "return", "break", "do", "while", "repeat", "until", "if", "then", "elseif", "else",
        "for", "in", "x", "f", "self", "0", "1e308", "0x", "1.5", "\0", "\r", "\u00ff",

        // LuaJIT's additions (add-luajit-extensions D2, D3).
        "goto", "goto l", "::", "::l::", " goto x ::x:: ", "\\x4", "\\z", "\\u{", "\\u{20AC}", "0x1p-", "0x.8", "0b1",
        "\u00ef\u00bb\u00bf", "\u00c3\u00a9",
    ];

    [Fact]
    public void Arbitrary_input_gives_a_result_and_valid_IR()
    {
        var corpus = Directory.GetFiles(Fixtures.Path("Listings"), "*.lua")
            .Concat(Directory.GetFiles(Fixtures.Path("SyntaxErrors"), "*.lua"))
            .Order(StringComparer.Ordinal)
            .Select(File.ReadAllBytes)
            .Where(bytes => bytes.Length < 20_000)
            .ToArray();
        var random = new Random(20261221);
        var compiled = 0;
        for (var i = 0; i < Inputs; i++)
        {
            var input = (i % 4) switch
            {
                0 => RandomBytes(random),
                1 => Truncate(random, corpus[random.Next(corpus.Length)]),
                _ => Mutate(random, corpus[random.Next(corpus.Length)]),
            };
            CompileResult result;
            try
            {
                result = LuaCompiler.Compile(input, "=fuzz");
            }
            catch (Exception e)
            {
                Assert.Fail($"input {i} threw {e.GetType().Name}: {e.Message}\n{Convert.ToBase64String(input)}");
                return;
            }

            if (result is CompileResult.Compiled c)
            {
                compiled++;
                var errors = IrVerifier.Verify(c.Main);
                if (errors.Count > 0)
                {
                    Assert.Fail($"input {i}: {string.Join("; ", errors)}\n{Convert.ToBase64String(input)}");
                }
            }
            else
            {
                Assert.IsType<CompileResult.Rejected>(result);
            }
        }

        Assert.True(compiled > Inputs / 20, $"only {compiled} inputs compiled; the fuzzer is not reaching the compiler");
    }

    [Fact]
    public void Both_builds_agree_on_mutated_scripts()
    {
        var corpus = Directory.GetFiles(Fixtures.Path("Listings"), "*.lua").Order(StringComparer.Ordinal).Select(File.ReadAllBytes).ToArray();
        var net10 = FrontendBuilds.Get(FrontendBuilds.Net10);
        var netStandard = FrontendBuilds.Get(FrontendBuilds.NetStandard);
        var random = new Random(51);
        for (var i = 0; i < 2_000; i++)
        {
            var input = Mutate(random, corpus[random.Next(corpus.Length)]);
            Assert.Equal(net10.Describe(input, "=fuzz"), netStandard.Describe(input, "=fuzz"));
        }
    }

    private static byte[] RandomBytes(Random random)
    {
        var bytes = new byte[random.Next(0, 64)];
        random.NextBytes(bytes);
        return bytes;
    }

    private static byte[] Truncate(Random random, byte[] script) => script[..random.Next(script.Length + 1)];

    private static byte[] Mutate(Random random, byte[] script)
    {
        var bytes = new List<byte>(script);
        for (var edits = random.Next(1, 4); edits > 0; edits--)
        {
            var at = random.Next(bytes.Count + 1);
            switch (random.Next(4))
            {
                case 0 when bytes.Count > 0 && at < bytes.Count:
                    bytes.RemoveRange(at, Math.Min(random.Next(1, 8), bytes.Count - at));
                    break;
                case 1 when at < bytes.Count:
                    bytes[at] = (byte)random.Next(256);
                    break;
                default:
                    bytes.InsertRange(at, Encoding.Latin1.GetBytes(Fragments[random.Next(Fragments.Length)]));
                    break;
            }
        }

        return [.. bytes];
    }
}
