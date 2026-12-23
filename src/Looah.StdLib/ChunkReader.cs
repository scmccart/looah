namespace Looah;

/// <summary>
/// The reader function a script gives <c>load</c>, as the engine's <see cref="LuaSourceReader"/>: each piece is a nested
/// call to it, made while the chunk is being compiled, as <c>lua_load</c>'s are. What it gives is checked here, and
/// capped at <see cref="LuaEngineOptions.MaxStringLength"/> like any string (D-066).
/// </summary>
internal sealed class ChunkReader(LuaEngine engine, LuaFunction function)
{
    // lua_load reads this much of a binary chunk, its header, before it can refuse it (LUAC_HEADERSIZE).
    private const int BinaryHeader = 12;

    private LuaString? _start;
    private long _length;

    /// <summary>Whether reading stopped because the pieces pass the string limit, rather than for an error of the reader's.</summary>
    public bool TooBig { get; private set; }

    /// <summary>Whether reading stopped at a piece that isn't a string.</summary>
    public bool NotAString { get; private set; }

    /// <summary>The first piece, before anything is compiled; <see cref="Next"/> gives it again.</summary>
    public ReadOnlySpan<byte> Start()
    {
        _start = Read();

        // lua_load looks at the first byte and, finding none, lets the lexer ask again: a second call after an empty
        // first piece, whose piece then starts the chunk.
        return _start is null ? default : _start.AsSpan();
    }

    /// <summary>The next piece, empty at the end of the source.</summary>
    public ReadOnlySpan<byte> Next()
    {
        var piece = _start ?? Read();
        _start = null;
        return piece is null ? default : piece.AsSpan();
    }

    /// <summary>Reads as far into a binary chunk as <c>lua_load</c> and LuaJIT do before they refuse it.</summary>
    public void ReadBinaryHeader()
    {
        while (_length < BinaryHeader && Read() is not null)
        {
        }
    }

    // One call of the reader: its piece, or null for nil or "", which end the source.
    private LuaString? Read()
    {
        var piece = engine.Call(function);
        if (piece.IsNil)
        {
            return null;
        }

        // lua_load's reader takes what lua_tostring does, so a number is its text.
        if (!piece.IsString && !piece.IsNumber)
        {
            NotAString = true;
            throw new LuaException("reader function must return a string");
        }

        var text = engine.ToText(piece);
        _length += text.Length;
        if (_length > engine.Options.MaxStringLength)
        {
            TooBig = true;
            throw new LuaException(ChunkFiles.TooBig);
        }

        return text.Length == 0 ? null : text;
    }
}
