using System.Text;
using BenchmarkDotNet.Attributes;
using Looah.Frontend;
using Looah.Frontend.Lexing;

namespace Looah.Benchmarks;

/// <summary>
/// The front end on the bench scripts: the lexer alone, and the whole compile. "all" is the scripts concatenated four times,
/// about 20 KB, for a script of realistic size.
/// </summary>
[MemoryDiagnoser]
public class FrontEndBenchmarks
{
    private static readonly string[] Names = ["closures", "fib", "loops", "nbody", "spectral", "strings", "tailcalls"];

    private byte[] _bytes = [];

    [Params("fib", "nbody", "strings", "all")]
    public string Script { get; set; } = "";

    [GlobalSetup]
    public void Setup() => _bytes = Encoding.UTF8.GetBytes(
        Script == "all" ? string.Concat(Enumerable.Repeat(string.Join("\n", Names.Select(Read)), 4)) : Read(Script));

    [Benchmark]
    public int LooahLex()
    {
        var lexer = new Lexer(_bytes, "=bench");
        var count = 0;
        for (lexer.Next(); lexer.Current.Kind != TokenKind.Eof; lexer.Next())
        {
            count++;
        }

        return count;
    }

    [Benchmark]
    public object LooahCompile() => LuaCompiler.Compile(_bytes, "=bench");

    private static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Scripts", name + ".lua"));
}
