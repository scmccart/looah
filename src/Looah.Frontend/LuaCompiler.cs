using Looah.Frontend.Compiling;
using Looah.Frontend.Diagnostics;
using Looah.Frontend.Ir;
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
    public static CompileResult Compile(ReadOnlyMemory<byte> source, string chunkName)
    {
        if (chunkName is null)
        {
            throw new ArgumentNullException(nameof(chunkName));
        }

        try
        {
            var tree = Parser.ParseChunk(source, chunkName);
            return new CompileResult.Compiled(CodeGenerator.Compile(tree, chunkName));
        }
        catch (CompileError e)
        {
            return new CompileResult.Rejected(e.Diagnostic);
        }
    }
}
