namespace Looah.Frontend.Lexing;

/// <summary>
/// Gives the next piece of a source's bytes, or nothing at its end, after which it isn't called again. The front end
/// copies the piece before it asks for another, so the caller may reuse the memory.
/// </summary>
internal delegate ReadOnlySpan<byte> SourceReader();

/// <summary>
/// A lexer that asks for its source a piece at a time, and only for as much as the token it is reading needs, plus the
/// byte after it, as PUC-Rio's <c>ZIO</c> does. So the parser stops the reader at the first syntax error.
/// </summary>
/// <remarks>
/// The pieces are gathered into one buffer, so offsets into the source stay valid. What the reader throws passes through
/// the front end untouched.
/// </remarks>
internal sealed class PieceLexer : Lexer
{
    private const int MaxArrayLength = 0x7FFFFFC7;   // Array.MaxLength, which netstandard2.0 lacks

    private readonly SourceReader _reader;
    private bool _ended;

    /// <summary>
    /// Reads the first piece, which alone is checked for a byte-order mark, as LuaJIT does. It takes the meter here
    /// because that piece is counted like the others.
    /// </summary>
    /// <exception cref="Diagnostics.CompileError">The first piece passes the meter's limit.</exception>
    public PieceLexer(SourceReader reader, string chunkName, CompileMeter? meter)
        : base(ReadOnlyMemory<byte>.Empty, chunkName)
    {
        _reader = reader;
        Meter = meter;
        Refill();
        Begin();
        Refill();   // the first piece may have been a byte-order mark and no more
    }

    protected override bool ReadMore(ref byte[] source, ref int end)
    {
        if (_ended)
        {
            return false;
        }

        var piece = _reader();
        if (piece.IsEmpty)
        {
            _ended = true;
            return false;
        }

        var length = (long)end + piece.Length;
        if (length > source.Length)
        {
            // Doubling, so gathering many small pieces costs linear time. A length no array can have throws here.
            var size = checked((int)Math.Max(length, Math.Min(Math.Max(2L * source.Length, 256), MaxArrayLength)));
            Hold(size);   // and so what is gathered counts too, however few tokens it holds
            Array.Resize(ref source, size);
        }

        piece.CopyTo(source.AsSpan(end));
        end += piece.Length;
        return true;
    }
}
