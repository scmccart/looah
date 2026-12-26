using Looah.Frontend.Compiling;
using Looah.Frontend.Diagnostics;
using Looah.Frontend.Ir;
using Looah.Frontend.Lexing;
using Looah.Frontend.Syntax;

namespace Looah.Frontend;

/// <summary>What compiling a chunk gives: a main function, or the first error (design D6).</summary>
internal abstract record CompileResult
{
    private protected CompileResult()
    {
    }

    /// <summary>The chunk compiled.</summary>
    /// <param name="Main">The main function, which takes variable arguments.</param>
    public sealed record Compiled(Proto Main) : CompileResult;

    /// <summary>The chunk was rejected.</summary>
    /// <param name="Error">Why: the first error, as PUC-Rio would report it.</param>
    public sealed record Rejected(LuaDiagnostic Error) : CompileResult;
}

/// <summary>The front end's entry point: Lua 5.1 source bytes in, IR or a diagnostic out (pure-core R1).</summary>
internal static class LuaCompiler
{
    /// <summary>Compiles a chunk.</summary>
    /// <param name="source">The source, as bytes. Strings in it keep their bytes exactly.</param>
    /// <param name="chunkName">The chunk name, as Lua's <c>load</c> takes it: <c>=name</c>, <c>@file</c>, or source text.</param>
    /// <returns>The compiled main function, or the first error. Bad source never throws.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="chunkName"/> is null.</exception>
    /// <param name="meter">Bounds what compiling allocates; null for no bound.</param>
    public static CompileResult Compile(ReadOnlyMemory<byte> source, string chunkName, CompileMeter? meter = null)
    {
        if (chunkName is null)
        {
            throw new ArgumentNullException(nameof(chunkName));
        }

        return CompileFrom(null, source, chunkName, meter);
    }

    /// <summary>
    /// Compiles a chunk whose source <paramref name="reader"/> gives in pieces, as Lua's <c>load</c> does: it parses as it
    /// reads, and never asks for a piece after the first syntax error. The result is what <see cref="Compile"/> gives
    /// for the pieces joined, except that a byte-order mark is skipped only if the first piece holds all of it.
    /// </summary>
    /// <param name="reader">Gives the pieces.</param>
    /// <param name="chunkName">The chunk name, as <see cref="Compile"/> takes it.</param>
    /// <returns>The compiled main function, or the first error. Bad source never throws; what the reader throws passes through.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <param name="meter">Bounds what compiling allocates; null for no bound. The reader may change its limit.</param>
    public static CompileResult CompilePieces(SourceReader reader, string chunkName, CompileMeter? meter = null)
    {
        if (reader is null)
        {
            throw new ArgumentNullException(nameof(reader));
        }

        if (chunkName is null)
        {
            throw new ArgumentNullException(nameof(chunkName));
        }

        return CompileFrom(reader, default, chunkName, meter);
    }

    /// <summary>
    /// Whether the first line of <paramref name="source"/>, after a byte-order mark if there is one, is a well-formed line
    /// directive (add-luajit-3-syntax D9). A loader of files skips any other first line that starts with <c>#</c>.
    /// </summary>
    public static bool StartsWithLineDirective(ReadOnlyMemory<byte> source)
    {
        var span = source.Span;
        var start = span.StartsWith(ByteOrderMark) ? ByteOrderMark.Length : 0;
        if (span.Length <= start || span[start] != '#')
        {
            return false;
        }

        var length = span.IndexOfAny((byte)'\n', (byte)'\r');
        var lexer = new Lexer(length < 0 ? source : source.Slice(0, length), "=");
        try
        {
            lexer.Next();
            return lexer.Directives == 1;
        }
        catch (CompileError)
        {
            return false;
        }
    }

    private static ReadOnlySpan<byte> ByteOrderMark => [0xEF, 0xBB, 0xBF];

    // Compiles what reader gives, or without one source.
    private static CompileResult CompileFrom(SourceReader? reader, ReadOnlyMemory<byte> source, string chunkName, CompileMeter? meter)
    {
        try
        {
            // Inside the try: a piece lexer reads the first piece at once, which may pass the meter's limit.
            var lexer = reader is null ? new Lexer(source, chunkName) { Meter = meter } : new PieceLexer(reader, chunkName, meter);
            return new CompileResult.Compiled(CodeGenerator.Compile(Parser.ParseChunk(lexer)));
        }
        catch (CompileError e)
        {
            return new CompileResult.Rejected(e.Diagnostic);
        }
    }
}
