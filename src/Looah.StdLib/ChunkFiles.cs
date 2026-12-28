using System.Diagnostics.CodeAnalysis;
using Looah.Interop;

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
    /// caller to refuse a source over the limit, never the whole of a huge file. A failure to read throws, and so does
    /// "not enough memory" from <paramref name="engine"/>, which is charged for the buffer.
    /// </summary>
    public static ReadOnlyMemory<byte> ReadCapped(Stream stream, int limit, LuaEngine? engine)
    {
        var stop = (int)Math.Min((long)Math.Max(limit, 0) + 1, Array.MaxLength);
        var size = Math.Min(16 * 1024, stop);
        if (stream.CanSeek && stream.Length - stream.Position is > 0 and var left)
        {
            size = (int)Math.Min(left + 1, stop);   // one more byte, so the end is seen without growing
        }

        engine?.ChargeMemory(size);
        var buffer = new byte[size];
        var length = 0;
        while (length < stop)
        {
            if (length == buffer.Length)
            {
                size = (int)Math.Min(2L * buffer.Length, stop);
                engine?.ChargeMemory((long)buffer.Length + size);   // both are alive while one is copied
#pragma warning disable RS0030 // charged on the line above, where there is an engine (engine R4)
                Array.Resize(ref buffer, size);
#pragma warning restore RS0030
            }

            var read = stream.Read(buffer, length, buffer.Length - length);
            if (read <= 0)
            {
                break;
            }

            length += read;
        }

        return buffer.AsMemory(0, length);
    }

    /// <summary>
    /// Compiles a file's <paramref name="source"/>. A first line starting with <c>#</c> (a Unix <c>#!</c> line) is
    /// skipped, but its newline kept, so line numbers stay right; a line directive stays. When
    /// <paramref name="fromFile"/> (not standard input), a byte 1B after that line starts the chunk, so it is refused as
    /// binary, as <c>load</c> refuses it (D-062). The chunk's environment is that of the thread running
    /// <paramref name="c"/>.
    /// </summary>
    public static LuaLoadResult Load(ref LuaCallContext c, ReadOnlyMemory<byte> source, string chunkName, bool fromFile) =>
        c.Engine.Load(SkipHeader(source, fromFile), chunkName, c.ThreadEnvironment);

    /// <summary>
    /// What <c>load</c>, <c>loadstring</c> and <c>loadfile</c> do with the chunk they read, as LuaJIT 2.1's
    /// (add-luajit-extensions D4): the mode check, then the function, or nil and the message.
    /// </summary>
    public static int LoadAndReturn(
        ref LuaCallContext c, ReadOnlyMemory<byte> source, string chunkName, LuaString? mode, LuaTable? environment)
    {
        return RefusedByMode(c.Engine, mode, source.Span, chunkName) is { } refusal
            ? c.Return(LuaValue.Nil, c.Engine.CreateString(refusal))
            : ReturnLoaded(ref c, c.Engine.Load(source, chunkName, environment ?? c.ThreadEnvironment));
    }

    // The function, or nil and the message.
    private static int ReturnLoaded(ref LuaCallContext c, LuaLoadResult result) =>
        TryFunction(result, out var function, out var message)
            ? c.Return(function)
            : c.Return(LuaValue.Nil, c.Engine.CreateString(message));

    /// <summary>
    /// As <see cref="LoadAndReturn"/>, for a chunk <c>load</c>'s reader function gives: compiled as it is read, so no
    /// piece is asked for after the first syntax error. The mode is checked on the first byte, before the rest is read.
    /// </summary>
    /// <exception cref="LuaException">The reader function failed, or gave something <paramref name="reader"/> refuses.</exception>
    public static int LoadPiecesAndReturn(
        ref LuaCallContext c, ChunkReader reader, string chunkName, LuaString? mode, LuaTable? environment)
    {
        var start = reader.Start();
        if (!ModeAllows(mode, start))
        {
            return c.Return(LuaValue.Nil, c.Engine.CreateString(WrongMode));
        }

        if (IsBinary(start))
        {
            reader.ReadBinaryHeader();
            return LoadAndReturn(ref c, new byte[] { 0x1B }, chunkName, mode, environment); // refused by its first byte
        }

        return ReturnLoaded(ref c, c.Engine.Load(reader.Next, chunkName, environment ?? c.ThreadEnvironment));
    }

    /// <summary>A load function's mode argument (luaL_optstring), or null for none given.</summary>
    public static LuaString? OptionalMode(ref LuaCallContext c, int index) => c[index].IsNil ? null : c.CheckString(index);

    /// <summary>
    /// The environment a load function gives the chunk: the table at <paramref name="index"/>, or null (the running
    /// thread's) for anything else, which LuaJIT ignores.
    /// </summary>
    public static LuaTable? OptionalEnvironment(ref LuaCallContext c, int index) =>
        c[index].TryGetTable(out var environment) ? environment : null;

    /// <summary>The <paramref name="source"/> without its first line, if that is a <c>#</c> line, as <see cref="Load"/> says.</summary>
    public static ReadOnlyMemory<byte> SkipHeader(ReadOnlyMemory<byte> source, bool fromFile)
    {
        // A byte-order mark may come before the '#' line, as LuaJIT reads files (add-luajit-extensions D3); the
        // compiler skips one that starts a chunk.
        if (source.Span is [0xEF, 0xBB, 0xBF, (byte)'#', ..])
        {
            source = source[3..];
        }

        var span = source.Span;
        if (!span.IsEmpty && span[0] == (byte)'#' && !ILuaLibrarySupport.StartsWithLineDirective(source))
        {
            var newline = span.IndexOf((byte)'\n');
            source = newline < 0 ? default
                : fromFile && newline + 1 < span.Length && span[newline + 1] == 0x1B ? source[(newline + 1)..]
                : source[newline..];
        }

        return source;
    }

    /// <summary>
    /// Whether <paramref name="mode"/> has the letter for a chunk starting with <paramref name="start"/>: <c>b</c> for a
    /// binary one, which starts with byte 1B, and <c>t</c> for any other. No mode is the default, <c>"bt"</c>.
    /// </summary>
    public static bool ModeAllows(LuaString? mode, ReadOnlySpan<byte> start) =>
        mode is null || mode.AsSpan().Contains(IsBinary(start) ? (byte)'b' : (byte)'t');

    private static bool IsBinary(ReadOnlySpan<byte> start) => !start.IsEmpty && start[0] == 0x1B;

    // LuaJIT 2.1's mode check (add-luajit-extensions D4): null if the chunk may load, else the message. With no mode a
    // binary chunk is left to the engine, which refuses it with D-062's message. A mode given without the chunk's letter
    // gives LuaJIT's "wrong mode"; one that allows binary gives LuaJIT's message for bytecode it can't load, since looah
    // loads none.
    private static string? RefusedByMode(LuaEngine engine, LuaString? mode, ReadOnlySpan<byte> start, string chunkName)
    {
        if (!ModeAllows(mode, start))
        {
            return WrongMode;
        }

        if (mode is null || !IsBinary(start))
        {
            return null;
        }

        // LuaJIT names the chunk without its '=' or '@', and a chunk named after its own bytes "(binary)".
        Charged.ChargeText(engine, chunkName.Length);
        Charged.ChargeText(engine, chunkName.Length);   // the name, and the message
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
}
