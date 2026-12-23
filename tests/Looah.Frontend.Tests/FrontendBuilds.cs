using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using Looah.Frontend;
using Looah.Frontend.Ir;

namespace Looah.Frontend.Tests;

/// <summary>Reads a whole span as a number, as <see cref="LuaNumber.TryParse"/> does.</summary>
public delegate bool NumberParser(ReadOnlySpan<byte> text, out double value);

/// <summary>Formats a number as <see cref="LuaNumber.Format"/> does.</summary>
public delegate int NumberFormatter(double value, Span<byte> destination);

/// <summary>Gives a source in pieces, as <see cref="Lexing.SourceReader"/> does.</summary>
public delegate ReadOnlySpan<byte> PieceReader();

/// <summary>
/// One build of the front end, seen through what both builds can answer: a compiled chunk's listing or its error
/// message, and number parsing (pure-core R4: the builds must agree).
/// </summary>
public sealed class FrontendBuild
{
    private readonly Func<byte[], string, string> _describe;
    private readonly Func<byte[], string, byte[]?> _renderError;
    private readonly Func<PieceReader, string, string> _describePieces;

    internal FrontendBuild(
        string name,
        Func<byte[], string, string> describe,
        Func<PieceReader, string, string> describePieces,
        Func<byte[], string, byte[]?> renderError,
        NumberParser parser,
        NumberParser textParser,
        NumberFormatter formatter)
    {
        Name = name;
        _describe = describe;
        _describePieces = describePieces;
        _renderError = renderError;
        TryParseNumber = parser;
        TryParseText = textParser;
        Format = formatter;
    }

    public string Name { get; }

    public NumberParser TryParseNumber { get; }

    /// <summary><see cref="LuaNumber.TryParseText"/>: Lua's <c>tonumber</c>.</summary>
    public NumberParser TryParseText { get; }

    /// <summary><see cref="LuaNumber.Format"/>: Lua's <c>tostring</c> of a number.</summary>
    public NumberFormatter Format { get; }

    /// <summary>The listing of the compiled chunk, or <c>error: </c> and the message.</summary>
    public string Describe(byte[] source, string chunkName) => _describe(source, chunkName);

    /// <summary>As <see cref="Describe(byte[], string)"/>, for a source read in pieces.</summary>
    public string DescribePieces(PieceReader reader, string chunkName) => _describePieces(reader, chunkName);

    /// <summary>The message's exact bytes if the chunk is rejected, or null if it compiles (no listing is made).</summary>
    public byte[]? RenderError(byte[] source, string chunkName) => _renderError(source, chunkName);

    public string Describe(string source, string chunkName = "=input") => Describe(Encoding.UTF8.GetBytes(source), chunkName);

    public override string ToString() => Name;
}

/// <summary>The two builds of the front end the tests run against.</summary>
public static class FrontendBuilds
{
    public const string Net10 = "net10.0";
    public const string NetStandard = "netstandard2.0";

    private static readonly Lazy<FrontendBuild> NetStandardBuild = new(LoadNetStandard);

    public static TheoryData<string> Names => [Net10, NetStandard];

    /// <summary>Both builds, for a test that checks the same thing in each.</summary>
    public static FrontendBuild[] All => [Direct, NetStandardBuild.Value];

    public static FrontendBuild Get(string name) => name switch
    {
        Net10 => Direct,
        NetStandard => NetStandardBuild.Value,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };

    public static FrontendBuild Direct { get; } = new(
        Net10,
        DescribeDirect,
        (reader, chunkName) => Describe(LuaCompiler.CompilePieces(reader.Invoke, chunkName)),
        (source, chunkName) => LuaCompiler.Compile(source, chunkName) is CompileResult.Rejected r ? r.Error.Render() : null,
        LuaNumber.TryParse,
        LuaNumber.TryParseText,
        LuaNumber.Format);

    internal static string DescribeDirect(byte[] source, string chunkName) => Describe(LuaCompiler.Compile(source, chunkName));

    private static string Describe(CompileResult result) => result switch
    {
        CompileResult.Compiled c => ProtoListing.Format(c.Main),
        CompileResult.Rejected r => "error: " + r.Error.Message,
        _ => throw new InvalidOperationException(),
    };

    private static FrontendBuild LoadNetStandard()
    {
        var path = Path.Combine(AppContext.BaseDirectory, NetStandard, "Looah.Frontend.dll");
        var context = new AssemblyLoadContext("Looah.Frontend netstandard2.0");
        var assembly = context.LoadFromAssemblyPath(path);
        var compile = Method(assembly, "Looah.Frontend.LuaCompiler", "Compile");
        var compilePieces = Method(assembly, "Looah.Frontend.LuaCompiler", "CompilePieces");
        var readerType = compilePieces.GetParameters()[0].ParameterType; // this build's own SourceReader
        var format = Method(assembly, "Looah.Frontend.Ir.ProtoListing", "Format");
        var parse = Method(assembly, "Looah.Frontend.LuaNumber", "TryParse").CreateDelegate<NumberParser>();
        var parseText = Method(assembly, "Looah.Frontend.LuaNumber", "TryParseText").CreateDelegate<NumberParser>();
        var formatNumber = Method(assembly, "Looah.Frontend.LuaNumber", "Format").CreateDelegate<NumberFormatter>();
        string Describe(byte[] source, string chunkName) =>
            DescribeResult(compile.Invoke(null, [new ReadOnlyMemory<byte>(source), chunkName, null])!);

        string DescribePieces(PieceReader reader, string chunkName) =>
            DescribeResult(compilePieces.Invoke(null, [Delegate.CreateDelegate(readerType, reader.Target, reader.Method), chunkName, null])!);

        string DescribeResult(object result)
        {
            var type = result.GetType();
            return type.Name switch
            {
                "Compiled" => (string)format.Invoke(null, [type.GetProperty("Main")!.GetValue(result)])!,
                "Rejected" => "error: " + (string)FindProperty(type.GetProperty("Error")!.GetValue(result)!, "Message"),
                _ => throw new InvalidOperationException(type.Name),
            };
        }

        byte[]? RenderError(byte[] source, string chunkName)
        {
            var result = compile.Invoke(null, [new ReadOnlyMemory<byte>(source), chunkName, null])!;
            if (result.GetType().Name != "Rejected")
            {
                return null;
            }

            var error = result.GetType().GetProperty("Error")!.GetValue(result)!;
            return (byte[])error.GetType().GetMethod("Render", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(error, null)!;
        }

        return new FrontendBuild(NetStandard, Describe, DescribePieces, RenderError, parse, parseText, formatNumber);
    }

    private static MethodInfo Method(Assembly assembly, string type, string name) =>
        assembly.GetType(type, throwOnError: true)!.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!;

    private static object FindProperty(object instance, string name) =>
        instance.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(instance)!;
}
