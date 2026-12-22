namespace Looah;

/// <summary>
/// Sends <c>print</c>'s output to the process's standard output, as bytes (add-base-library D4). For console hosts and
/// tools; a game or plugin host usually routes output to its own log instead.
/// </summary>
public sealed class ConsoleOutput : ILuaOutput
{
    private readonly Stream _stream;

    /// <summary>Writes to standard output.</summary>
    public ConsoleOutput()
        : this(Console.OpenStandardOutput())
    {
    }

    /// <summary>Writes to <paramref name="stream"/>.</summary>
    public ConsoleOutput(Stream stream)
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
