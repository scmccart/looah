using Looah.Frontend.Lexing;

namespace Looah;

/// <summary>
/// Gives the next piece of a chunk's source to <see cref="LuaEngine.Load(LuaSourceReader, string, LuaTable?)"/>, or an
/// empty span at its end, after which it isn't called again.
/// </summary>
/// <remarks>The engine copies each piece before it asks for the next, so a reader may fill the same buffer every time.</remarks>
public delegate ReadOnlySpan<byte> LuaSourceReader();

/// <summary>A <see cref="LuaSourceReader"/> as the front end's <see cref="SourceReader"/>, ending at once if it gives precompiled code.</summary>
internal sealed class SourceText(LuaSourceReader reader)
{
    private bool _started;

    /// <summary>Whether the source starts with byte 1B, as precompiled code does; the front end then saw no source at all.</summary>
    public bool IsBinary { get; private set; }

    /// <summary>The next piece, for the front end.</summary>
    public ReadOnlySpan<byte> Next()
    {
        var piece = reader();
        if (!_started)
        {
            _started = true;
            IsBinary = !piece.IsEmpty && piece[0] == 0x1B;
        }

        return IsBinary ? default : piece;
    }
}
