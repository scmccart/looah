namespace Looah;

/// <summary>
/// Sends <c>print</c>'s output to a stream, as bytes, flushing after each line. For console hosts
/// and tools, pass <c>Console.OpenStandardOutput()</c>; a game or plugin host usually routes output to its own log
/// with an <see cref="ILuaOutput"/> of its own instead.
/// </summary>
public sealed class LuaStreamOutput : ILuaOutput
{
    private readonly Stream _stream;

    /// <summary>Writes to <paramref name="stream"/>, which the caller owns.</summary>
    public LuaStreamOutput(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        _stream = stream;
    }

    /// <inheritdoc/>
    public void Write(ReadOnlySpan<byte> text)
    {
        _stream.Write(text);
        _stream.Flush();
    }
}
