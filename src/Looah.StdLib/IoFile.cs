namespace Looah;

/// <summary>What kind of file a handle is: one the script opened, or one of the three standard files.</summary>
internal enum IoFileKind
{
    Regular,
    StandardInput,
    StandardOutput,
    StandardError,
}

/// <summary>
/// One <c>io</c> file handle, the object inside the userdata a script holds (add-host-libraries D4). Reads go through a
/// 4 KB buffer of its own, so nothing is allocated per byte (D9); writes go straight to the stream or the output.
/// </summary>
/// <remarks>
/// A file opened from the file system holds the stream the port gave it, which it owns. The standard output and error
/// write to an <see cref="ILuaOutput"/> (or nowhere); the standard input reads the host's stream, which the host owns.
/// </remarks>
internal sealed class IoFile
{
    /// <summary>The read buffer's size: C's <c>BUFSIZ</c>, and the most a read takes from the stream at once.</summary>
    public const int BufferSize = 4096;

    private readonly ILuaOutput? _output;
    private Stream? _stream;
    private byte[]? _buffer;
    private int _start;
    private int _end;

    /// <summary>A file opened from the file system, which takes <paramref name="stream"/>.</summary>
    public IoFile(Stream stream, bool readable, bool writable, bool append, string? temporaryPath)
    {
        Kind = IoFileKind.Regular;
        _stream = stream;
        Readable = readable;
        Writable = writable;
        Append = append;
        TemporaryPath = temporaryPath;
    }

    /// <summary>The standard input, reading <paramref name="input"/> (the host's), or empty without one.</summary>
    public IoFile(Stream? input)
    {
        Kind = IoFileKind.StandardInput;
        _stream = input;
        Readable = true;
    }

    /// <summary>The standard output or error, writing to <paramref name="output"/>, or discarding without one.</summary>
    public IoFile(IoFileKind kind, ILuaOutput? output)
    {
        Kind = kind;
        _output = output;
        Writable = true;
    }

    public IoFileKind Kind { get; }

    public bool IsStandard => Kind != IoFileKind.Regular;

    public bool Closed { get; private set; }

    /// <summary>Whether the mode allows reading; reading otherwise fails with EBADF, as C's <c>fread</c> does.</summary>
    public bool Readable { get; }

    /// <summary>Whether the mode allows writing; writing otherwise fails with EBADF.</summary>
    public bool Writable { get; }

    /// <summary>An append mode: every write goes to the end first.</summary>
    public bool Append { get; }

    /// <summary>The <c>io.tmpfile</c> file's path, removed when it closes; else null.</summary>
    public string? TemporaryPath { get; }

    /// <summary>This handle's slot in the engine's list of open files, or -1 if it isn't there.</summary>
    public int Slot { get; set; } = -1;

    /// <summary>Whether the stream can seek: false for the standard output and error, and maybe the standard input.</summary>
    public bool CanSeek => _stream is { CanSeek: true };

    /// <summary>The unread bytes in the buffer; empty when it needs <see cref="Fill"/>.</summary>
    public ReadOnlySpan<byte> Buffered => _buffer.AsSpan(_start, _end - _start);

    /// <summary>Takes <paramref name="count"/> bytes from the front of <see cref="Buffered"/>.</summary>
    public void Consume(int count) => _start += count;

    /// <summary>The next byte without taking it, or -1 at the end of the file.</summary>
    public int Peek()
    {
        if (_start == _end && !Fill())
        {
            return -1;
        }

        return _buffer![_start];
    }

    /// <summary>Refills the empty buffer from the stream; false at the end of the file.</summary>
    /// <exception cref="IOException">The stream failed.</exception>
    public bool Fill()
    {
        if (_start < _end)
        {
            return true;
        }

        if (_stream is null)
        {
            return false;
        }

        _buffer ??= new byte[BufferSize];
        _start = 0;
        _end = _stream.Read(_buffer, 0, BufferSize);
        return _end > 0;
    }

    /// <summary>
    /// Gets the stream ready to write at the script's position: unread buffered bytes are given back, and in an append
    /// mode the position moves to the end. Returns where the write will start, or -1 if the stream can't seek.
    /// </summary>
    public long PrepareWrite()
    {
        var stream = _stream!;
        if (!stream.CanSeek)
        {
            return -1;
        }

        DropBuffer(stream);
        return Append ? stream.Seek(0, SeekOrigin.End) : stream.Position;
    }

    /// <summary>The file's length, for a seekable stream.</summary>
    public long Length => _stream!.Length;

    /// <summary>Writes <paramref name="bytes"/> where <see cref="PrepareWrite"/> left the stream, or to the output.</summary>
    public void Write(ReadOnlySpan<byte> bytes)
    {
        if (_stream is not null)
        {
            _stream.Write(bytes);
        }
        else
        {
            _output?.Write(bytes);
        }
    }

    /// <summary>The script's position: the stream's, less what the buffer holds unread.</summary>
    public long Position => _stream!.Position - (_end - _start);

    /// <summary>Moves to <paramref name="position"/> from the start, dropping the buffer.</summary>
    public void Seek(long position)
    {
        _start = _end = 0;
        _stream!.Seek(position, SeekOrigin.Begin);
    }

    public void Flush()
    {
        if (Kind == IoFileKind.Regular)
        {
            _stream?.Flush();
        }
    }

    /// <summary>
    /// Marks the handle closed and, for a file from the file system, flushes and disposes its stream. The handle is
    /// closed even if flushing throws.
    /// </summary>
    /// <exception cref="IOException">The stream failed to flush or close.</exception>
    public void Close()
    {
        Closed = true;
        var stream = _stream;
        _stream = null;
        _buffer = null;
        _start = _end = 0;
        if (Kind != IoFileKind.Regular || stream is null)
        {
            return;
        }

        try
        {
            stream.Flush();
        }
        finally
        {
            stream.Dispose();
        }
    }

    // Gives back the bytes read ahead, so the stream's position is the script's again.
    private void DropBuffer(Stream stream)
    {
        var unread = _end - _start;
        _start = _end = 0;
        if (unread > 0)
        {
            stream.Seek(-unread, SeekOrigin.Current);
        }
    }
}
