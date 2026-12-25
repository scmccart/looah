namespace Looah;

/// <summary>When what a script writes reaches the file, where other handles see it: <c>file:setvbuf</c>'s modes.</summary>
internal enum IoBuffering : byte
{
    /// <summary>When the stream's buffer fills, or it is flushed or closed. How a file starts.</summary>
    Full,

    /// <summary>As each line ends.</summary>
    Line,

    /// <summary>At each write.</summary>
    None,
}

/// <summary>
/// One <c>io</c> file handle, the object inside the userdata a script holds (add-host-libraries D4). Reads go through a
/// 4 KB buffer of its own, so nothing is allocated per byte (D9); writes go straight to the stream, whose buffer is
/// flushed as <c>setvbuf</c> asks, or to the output.
/// </summary>
/// <remarks>
/// A file opened from the file system holds the stream the port gave it, which it owns. The standard output and error
/// write to an <see cref="ILuaOutput"/> (or nowhere); the standard input reads the host's stream, which the host owns.
/// </remarks>
internal sealed class IoFile : ILuaMemoryHolder
{
    /// <summary>What an open file is taken to hold: this buffer, a stream's own of the same size, and the stream.</summary>
    public const int OpenSize = (2 * BufferSize) + 512;

    /// <summary>What a handle keeps once closed, beside its userdata: this object.</summary>
    public const int ObjectSize = 96;

    /// <summary>What the handle a script holds adds; <see cref="IoState"/> counts what being open takes.</summary>
    public void MeasureMemory(LuaMemoryMeter meter) => meter.AddBytes(ObjectSize + (TemporaryPath is { } path ? Charged.TextSize(path.Length) : 0));

    /// <summary>The read buffer's size: C's <c>BUFSIZ</c>, and the most a read takes from the stream at once.</summary>
    public const int BufferSize = 4096;

    private readonly ILuaOutput? _output;
    private Stream? _stream;
    private byte[]? _buffer;
    private int _start;
    private int _end;
    private IoBuffering _buffering;

    /// <summary>A file about to be opened as <paramref name="mode"/>: <see cref="Attach"/> gives it the stream.</summary>
    public IoFile(LuaFileMode mode)
    {
        Readable = mode.CanRead;
        Writable = mode.CanWrite;
        Append = mode.Appends;
    }

    /// <summary>Gives the file the stream opened for it, which it then owns, and the path of a temporary one.</summary>
    public void Attach(Stream stream, string? temporaryPath)
    {
        _stream = stream;
        TemporaryPath = temporaryPath;
    }

    /// <summary>The standard input, reading <paramref name="input"/> (the host's), or empty without one.</summary>
    public IoFile(Stream? input)
    {
        IsStandard = true;
        _stream = input;
        Readable = true;
    }

    /// <summary>The standard output or error, writing to <paramref name="output"/>, or discarding without one.</summary>
    public IoFile(ILuaOutput? output)
    {
        IsStandard = true;
        _output = output;
        Writable = true;
    }

    /// <summary>One of the three standard files, which the host owns and a script can't close.</summary>
    public bool IsStandard { get; }

    public bool Closed { get; private set; }

    /// <summary>Whether the mode allows reading; reading otherwise fails with EBADF, as C's <c>fread</c> does.</summary>
    public bool Readable { get; }

    /// <summary>Whether the mode allows writing; writing otherwise fails with EBADF.</summary>
    public bool Writable { get; }

    /// <summary>An append mode: every write goes to the end first.</summary>
    public bool Append { get; }

    /// <summary>The <c>io.tmpfile</c> file's path, removed when it closes; else null.</summary>
    public string? TemporaryPath { get; private set; }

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

    /// <summary>
    /// Writes <paramref name="bytes"/> where <see cref="PrepareWrite"/> left the stream, and flushes what the buffering
    /// mode says must be seen now; or writes to the output, which has no buffer here.
    /// </summary>
    /// <exception cref="IOException">The stream failed to write or to flush.</exception>
    public void Write(ReadOnlySpan<byte> bytes)
    {
        if (_stream is null)
        {
            _output?.Write(bytes);
            return;
        }

        // How much of it must reach the file now: in line mode, up to the last line's end, as glibc does.
        var now = _buffering switch
        {
            IoBuffering.Full => 0,
            IoBuffering.Line => bytes.LastIndexOf((byte)'\n') + 1,
            IoBuffering.None => bytes.Length,
            _ => throw new System.Diagnostics.UnreachableException(),
        };
        if (now > 0)
        {
            _stream.Write(bytes[..now]);
            _stream.Flush();
            bytes = bytes[now..];
        }

        if (!bytes.IsEmpty)
        {
            _stream.Write(bytes);
        }
    }

    /// <summary>
    /// Sets when writes reach the file. <see cref="IoBuffering.None"/> flushes what is waiting, as glibc does; the other
    /// modes leave it. No effect on a file only read, or on a standard file, whose buffering is the host's.
    /// </summary>
    /// <exception cref="IOException">The stream failed to flush. The mode is set anyway.</exception>
    public void SetBuffering(IoBuffering buffering)
    {
        _buffering = buffering;
        if (buffering == IoBuffering.None && Writable)
        {
            Flush();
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
        if (!IsStandard)
        {
            _stream?.Flush();
        }
    }

    /// <summary>
    /// Marks the handle closed, and flushes and disposes its stream. Only a file from the file system is closed: a
    /// standard file's stream is the host's (<see cref="IoState.Close"/>). The handle is closed even if flushing throws.
    /// </summary>
    /// <exception cref="IOException">The stream failed to flush or close.</exception>
    public void Close()
    {
        System.Diagnostics.Debug.Assert(!IsStandard, "Standard files are never closed.");
        Closed = true;
        var stream = _stream;
        _stream = null;
        _buffer = null;
        _start = _end = 0;
        if (stream is null)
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
