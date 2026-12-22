using System.Text;
using BenchmarkDotNet.Attributes;
using Looah.Frontend;
using Looah.Frontend.Lexing;

namespace Looah.Benchmarks;

/// <summary>
/// The front end on the spike's bench scripts: looah's byte lexer and full compile against the spike's span lexer and
/// compiler (D-037). "all" is the scripts concatenated four times, about 20 KB, for a script of realistic size.
/// </summary>
[MemoryDiagnoser]
public class FrontEndBenchmarks
{
    private static readonly string[] Names = ["closures", "fib", "loops", "nbody", "spectral", "strings", "tailcalls"];

    private byte[] _bytes = [];
    private string _text = "";

    [Params("fib", "nbody", "strings", "all")]
    public string Script { get; set; } = "";

    [GlobalSetup]
    public void Setup()
    {
        _text = Script == "all"
            ? string.Concat(Enumerable.Repeat(string.Join("\n", Names.Select(Read)), 4))
            : Read(Script);
        _bytes = Encoding.UTF8.GetBytes(_text);
    }

    [Benchmark(Baseline = true)]
    [BenchmarkCategory("lex")]
    public int SpikeLex()
    {
        var lexer = new MiniVm.Frontend.Lexer(_text);
        var count = 0;
        for (lexer.Next(); lexer.Token != MiniVm.Frontend.Tok.Eof; lexer.Next())
        {
            count++;
        }

        return count;
    }

    [Benchmark]
    [BenchmarkCategory("lex")]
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
    [BenchmarkCategory("compile")]
    public object SpikeCompile() => MiniVm.Frontend.Compiler.Compile(_text);

    [Benchmark]
    [BenchmarkCategory("compile")]
    public object LooahCompile() => LuaCompiler.Compile(_bytes, "=bench");

    private static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Scripts", name + ".lua"));
}
