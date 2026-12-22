using System.Diagnostics.CodeAnalysis;

namespace Looah;

/// <summary>
/// Reading and compiling a Lua file as PUC-Rio 5.1.5's <c>luaL_loadfile</c> does, for <c>loadfile</c> and
/// <c>dofile</c> and for <c>require</c>'s Lua loader (add-debug-and-package-libraries D2, D4): one capped read, the
/// <c>#</c> first-line skip and the binary check, so the two can't drift apart.
/// </summary>
internal static class ChunkFiles
{
    /// <summary>The message for a source longer than <see cref="LuaEngineOptions.MaxStringLength"/>, as <c>load</c>'s (D-066).</summary>
    public const string TooBig = "memory allocation error: block too big";

    /// <summary>LuaJIT 2.1's message for a chunk its load mode refuses (add-luajit-extensions D4).</summary>
    public const string WrongMode = "attempt to load chunk with wrong mode";

    /// <summary>
    /// Reads <paramref name="stream"/> to its end, but no more than <paramref name="limit"/> + 1 bytes: enough for the
    /// caller to refuse a source over the limit, never the whole of a huge file. A failure to read throws.
    /// </summary>
    public static ReadOnlyMemory<byte> ReadCapped(Stream stream, int limit)
    {
        var stop = (int)Math.Min((long)Math.Max(limit, 0) + 1, Array.MaxLength);
        var buffer = new MemoryStream();
        var chunk = new byte[Math.Min(16 * 1024, stop)];
        int read;
        while (buffer.Length < stop && (read = stream.Read(chunk, 0, (int)Math.Min(chunk.Length, stop - buffer.Length))) > 0)
        {
            buffer.Write(chunk, 0, read);
        }

        return buffer.GetBuffer().AsMemory(0, (int)buffer.Length);
    }

    /// <summary>
    /// Compiles a file's <paramref name="source"/>. A first line starting with <c>#</c> (a Unix <c>#!</c> line) is
    /// skipped, but its newline kept, so line numbers stay right. When <paramref name="fromFile"/> (not standard
    /// input), a byte 1B after that line starts the chunk, so it is refused as binary, as <c>load</c> refuses it
    /// (D-062).
    /// </summary>
    public static LuaLoadResult Load(LuaEngine engine, ReadOnlyMemory<byte> source, string chunkName, bool fromFile) =>
        engine.Load(SkipHeader(source, fromFile), chunkName);

    /// <summary>
    /// <see cref="Load(LuaEngine, ReadOnlyMemory{byte}, string, bool)"/> with LuaJIT 2.1's <c>loadfile</c> mode and
    /// environment (add-luajit-extensions D4): null, or the message for a chunk the mode refuses.
    /// </summary>
    public static string? Load(
        LuaEngine engine, ReadOnlyMemory<byte> source, string chunkName, bool fromFile, string? mode, LuaTable? environment, out LuaLoadResult? result)
    {
        source = SkipHeader(source, fromFile);
        var refused = RefusedByMode(mode, source.Span, chunkName);
        result = refused is null ? engine.Load(source, chunkName, environment) : null;
        return refused;
    }

    private static ReadOnlyMemory<byte> SkipHeader(ReadOnlyMemory<byte> source, bool fromFile)
    {
        // A byte-order mark may come before the '#' line, as LuaJIT reads files (add-luajit-extensions D3); the
        // compiler skips one that starts a chunk.
        if (source.Span is [0xEF, 0xBB, 0xBF, (byte)'#', ..])
        {
            source = source[3..];
        }

        var span = source.Span;
        if (!span.IsEmpty && span[0] == (byte)'#')
        {
            var newline = span.IndexOf((byte)'\n');
            source = newline < 0 ? default
                : fromFile && newline + 1 < span.Length && span[newline + 1] == 0x1B ? source[(newline + 1)..]
                : source[newline..];
        }

        return source;
    }

    /// <summary>
    /// LuaJIT 2.1's mode check (add-luajit-extensions D4) of a chunk starting with <paramref name="start"/>: null if
    /// the chunk may load, else the message. A chunk starting with byte 1B is binary, anything else text. With no mode
    /// (the default, <c>"bt"</c>) a binary chunk is left to the engine, which refuses it with D-062's message. A mode
    /// given without the chunk's letter gives LuaJIT's "wrong mode"; one that allows binary gives LuaJIT's message for
    /// bytecode it can't load, since looah loads none.
    /// </summary>
    public static string? RefusedByMode(string? mode, ReadOnlySpan<byte> start, string chunkName)
    {
        if (mode is null)
        {
            return null;
        }

        var binary = !start.IsEmpty && start[0] == 0x1B;
        if (!mode.Contains(binary ? 'b' : 't', StringComparison.Ordinal))
        {
            return WrongMode;
        }

        if (!binary)
        {
            return null;
        }

        // LuaJIT names the chunk without its '=' or '@', and a chunk named after its own bytes "(binary)".
        var name = chunkName.Length > 0 && chunkName[0] is '=' or '@' ? chunkName[1..]
            : chunkName.Length > 0 && chunkName[0] == '\x1B' ? "(binary)"
            : chunkName;
        return name + ": cannot load incompatible bytecode";
    }

    /// <summary>The function <paramref name="result"/> loaded, or false and the compiler's message.</summary>
    public static bool TryFunction(LuaLoadResult result, [NotNullWhen(true)] out LuaFunction? function, [NotNullWhen(false)] out string? message)
    {
        switch (result)
        {
            case LuaLoadResult.Loaded loaded:
                function = loaded.Function;
                message = null;
                return true;
            case LuaLoadResult.Rejected rejected:
                function = null;
                message = rejected.Message;
                return false;
            default:
                throw new System.Diagnostics.UnreachableException();
        }
    }

    /// <summary>What <c>load</c>, <c>loadstring</c> and <c>loadfile</c> return: the function, or nil and the message.</summary>
    public static int Return(ref LuaCallContext c, LuaLoadResult result) =>
        TryFunction(result, out var function, out var message)
            ? c.Return(function)
            : c.Return(LuaValue.Nil, c.Engine.CreateString(message));
}
