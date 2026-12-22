using System.Text;

namespace Looah;

/// <summary>
/// The io library's state for one engine (add-host-libraries D4, D6): the handles' shared metatable, the default input
/// and output, the files still open, the bytes written against the quota, and scratch space for reads. The engine owns
/// it (<see cref="LuaEngine.Own"/>), and disposing it flushes and closes every file still open. Nothing is static
/// (engine R9).
/// </summary>
internal sealed class IoState : IDisposable
{
    private const int InitialScratch = 4096;
    private const int ShrinkAbove = 1 << 20;

    private readonly List<IoFile> _open = [];

    /// <summary>Whether the engine has disposed this state; it then opens nothing more (D6).</summary>
    public bool Disposed { get; private set; }

    public IoState(LuaEngine engine, ILuaFileSystem files, LuaIoOptions options)
    {
        Engine = engine;
        Files = files;
        Options = options;
        Metatable = engine.CreateTable(0, 10);
        FileName = engine.CreateString("file");
        ClosedFileName = engine.CreateString("closed file");
        ClosedText = engine.CreateString("file (closed)");
        CannotCloseStandard = engine.CreateString("cannot close standard file");
        Stdin = Wrap(new IoFile(options.Input));
        Stdout = Wrap(new IoFile(IoFileKind.StandardOutput, engine.Options.Output));
        Stderr = Wrap(new IoFile(IoFileKind.StandardError, options.ErrorOutput));
        DefaultInput = Stdin;
        DefaultOutput = Stdout;
    }

    public LuaEngine Engine { get; }

    public ILuaFileSystem Files { get; }

    public LuaIoOptions Options { get; }

    /// <summary>Every handle's metatable, as 5.1's <c>FILE*</c> metatable: its own <c>__index</c>.</summary>
    public LuaTable Metatable { get; }

    public LuaString FileName { get; }

    public LuaString ClosedFileName { get; }

    public LuaString ClosedText { get; }

    public LuaString CannotCloseStandard { get; }

    public LuaUserdata Stdin { get; }

    public LuaUserdata Stdout { get; }

    public LuaUserdata Stderr { get; }

    public LuaUserdata DefaultInput { get; set; }

    public LuaUserdata DefaultOutput { get; set; }

    /// <summary>The bytes written to the file system so far, holes included, against <see cref="LuaIoOptions.MaxBytesWritten"/>.</summary>
    public long Written { get; set; }

    /// <summary>How many files the script has open now, standard files aside.</summary>
    public int OpenCount => _open.Count;

    /// <summary>The scratch buffer for reads longer than what one buffer holds. Index it afresh after <see cref="Grow"/>.</summary>
    public byte[] Scratch { get; private set; } = new byte[InitialScratch];

    /// <summary>The file inside <paramref name="value"/> if it is one of this engine's handles, else null.</summary>
    public IoFile? AsFile(LuaValue value) =>
        value.TryGetUserdata(out var userdata) && ReferenceEquals(userdata.Metatable, Metatable) ? userdata.Value as IoFile : null;

    /// <summary>
    /// Opens <paramref name="path"/> as the script wrote it: through the path policy first, then the open-file limit,
    /// then the port. On success <paramref name="handle"/> is the new handle, counted as open.
    /// </summary>
    public LuaIoResult Open(ReadOnlySpan<byte> path, IoMode mode, out LuaUserdata? handle)
    {
        handle = null;
        if (!LuaPath.TryNormalize(path, out var normalized))
        {
            return LuaPath.Refused;
        }

        if (Disposed)
        {
            return LuaIoResult.Failure(LuaIoResult.BadFile); // the engine is disposed: nothing would close the file
        }

        if (_open.Count >= Options.MaxOpenFiles)
        {
            return LuaIoResult.Failure(LuaIoResult.TooManyOpenFiles);
        }

        if (mode.Exclusive && mode.Mode is not (LuaFileMode.Read or LuaFileMode.ReadUpdate))
        {
            // glibc's "x": O_EXCL, so an existing file is refused. The port has no such mode, so look first.
            var probe = OpenPort(normalized, LuaFileMode.Read, out var existing);
            existing?.Dispose();
            if (probe.Succeeded)
            {
                return LuaIoResult.Failure(LuaIoResult.Exists);
            }
        }

        var result = OpenPort(normalized, mode.Mode, out var stream);
        if (!result.Succeeded)
        {
            return result;
        }

        if (mode.Mode == LuaFileMode.AppendUpdate && stream!.CanSeek)
        {
            // glibc reads an "a+" file from its start; every write still goes to the end.
            try
            {
                stream.Seek(0, SeekOrigin.Begin);
            }
            catch (IOException e)
            {
                stream.Dispose();
                return FromException(e);
            }
        }

        handle = Register(new IoFile(stream!, mode.Readable, mode.Writable, mode.Append, temporaryPath: null));
        return LuaIoResult.Success;
    }

    /// <summary><c>io.tmpfile</c>: a new temporary file, open as <c>w+</c>, removed when it closes.</summary>
    public LuaIoResult OpenTemporary(out LuaUserdata? handle)
    {
        handle = null;
        if (Disposed)
        {
            return LuaIoResult.Failure(LuaIoResult.BadFile);
        }

        if (_open.Count >= Options.MaxOpenFiles)
        {
            return LuaIoResult.Failure(LuaIoResult.TooManyOpenFiles);
        }

        var created = Files.CreateTemporary(out var path);
        if (!created.Succeeded)
        {
            return created;
        }

        var result = OpenPort(path, LuaFileMode.WriteUpdate, out var stream);
        if (!result.Succeeded)
        {
            Files.Remove(path);
            return result;
        }

        handle = Register(new IoFile(stream!, readable: true, writable: true, append: false, path));
        return LuaIoResult.Success;
    }

    /// <summary>
    /// Closes <paramref name="file"/>, which must be a regular file that is open: flushes it, disposes its stream,
    /// removes a temporary file, and forgets it, so a closed handle isn't kept alive here.
    /// </summary>
    /// <exception cref="IOException">The stream failed while flushing or closing; the handle is closed anyway.</exception>
    public void Close(IoFile file)
    {
        if (file.Slot >= 0)
        {
            // Swap with the last, so closing is O(1) and the list never holds a closed handle.
            var last = _open[^1];
            _open[file.Slot] = last;
            last.Slot = file.Slot;
            _open.RemoveAt(_open.Count - 1);
            file.Slot = -1;
        }

        try
        {
            file.Close();
        }
        finally
        {
            if (file.TemporaryPath is { } path)
            {
                Files.Remove(path);
            }
        }
    }

    /// <summary>
    /// Makes room in <see cref="Scratch"/> for <paramref name="needed"/> bytes, refusing ("string length overflow") a
    /// result longer than the engine's string limit before the buffer grows past it.
    /// </summary>
    public void Grow(long needed)
    {
        if (needed > Engine.Options.MaxStringLength)
        {
            throw new LuaException("string length overflow");
        }

        if (needed > Scratch.Length)
        {
            var grown = new byte[Math.Max(needed, Math.Min((long)Scratch.Length * 2, Array.MaxLength))];
            Scratch.CopyTo(grown, 0);
            Scratch = grown;
        }
    }

    /// <summary>A large read doesn't pin its buffer for the engine's life.</summary>
    public void ReleaseScratch()
    {
        if (Scratch.Length > ShrinkAbove)
        {
            Scratch = new byte[InitialScratch];
        }
    }

    /// <summary>"path: message", with the path's bytes as the script wrote them.</summary>
    public LuaString PathMessage(ReadOnlySpan<byte> path, string message)
    {
        var length = path.Length + 2 + Encoding.UTF8.GetByteCount(message);
        Grow(length);
        var bytes = Scratch.AsSpan(0, length);
        path.CopyTo(bytes);
        bytes[path.Length] = (byte)':';
        bytes[path.Length + 1] = (byte)' ';
        Encoding.UTF8.GetBytes(message, bytes[(path.Length + 2)..]);
        return Engine.CreateString(bytes);
    }

    /// <summary>The result for a stream's <see cref="IOException"/>: its POSIX code if it carries one, else EIO.</summary>
    public static LuaIoResult FromException(IOException e) =>
        LuaIoResult.Failure(e.HResult is >= 1 and <= 133 ? e.HResult : LuaIoResult.IoError);

    /// <summary>Flushes and closes every file still open, then forgets them (D6); the first failure is rethrown at the end.</summary>
    public void Dispose()
    {
        Disposed = true;
        Exception? first = null;
        while (_open.Count > 0)
        {
            try
            {
                Close(_open[^1]);
            }
            catch (Exception e)
            {
                first ??= e;
            }
        }

        if (first is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(first);
        }
    }

    // The port's Open, with an IOException it throws taken as its result.
    private LuaIoResult OpenPort(string path, LuaFileMode mode, out Stream? stream)
    {
        LuaIoResult result;
        try
        {
            result = Files.Open(path, mode, out stream);
        }
        catch (IOException e)
        {
            stream = null;
            return FromException(e);
        }

        if (!result.Succeeded)
        {
            stream?.Dispose();
            stream = null;
        }
        else if (stream is null)
        {
            throw new InvalidOperationException("The file system reported success without a stream.");
        }

        return result;
    }

    private LuaUserdata Register(IoFile file)
    {
        file.Slot = _open.Count;
        _open.Add(file);
        return Wrap(file);
    }

    private LuaUserdata Wrap(IoFile file) => new(file) { Metatable = Metatable };
}

/// <summary>A C <c>fopen</c> mode as glibc reads it (add-host-libraries D4).</summary>
internal readonly record struct IoMode(LuaFileMode Mode, bool Exclusive)
{
    public bool Readable => Mode is not (LuaFileMode.Write or LuaFileMode.Append);

    public bool Writable => Mode is not LuaFileMode.Read;

    public bool Append => Mode is LuaFileMode.Append or LuaFileMode.AppendUpdate;

    /// <summary>
    /// Reads <paramref name="text"/> as glibc's <c>fopen</c> does, which is what PUC-Rio 5.1.5 does on Linux (it passes
    /// the mode through unchecked): up to the first NUL, the first character is <c>r</c>, <c>w</c> or <c>a</c>; of the
    /// next six, <c>+</c> asks for update and <c>x</c> for exclusive creation, a comma ends the scan, and any other
    /// character (<c>b</c>, <c>t</c>, ...) is ignored. Otherwise the mode is invalid (EINVAL).
    /// </summary>
    public static bool TryParse(ReadOnlySpan<byte> text, out IoMode mode)
    {
        mode = default;
        var nul = text.IndexOf((byte)0);
        if (nul >= 0)
        {
            text = text[..nul];
        }

        if (text.IsEmpty || text[0] is not ((byte)'r' or (byte)'w' or (byte)'a'))
        {
            return false;
        }

        var update = false;
        var exclusive = false;
        for (var i = 1; i < Math.Min(text.Length, 7) && text[i] != (byte)','; i++)
        {
            update |= text[i] == (byte)'+';
            exclusive |= text[i] == (byte)'x';
        }

        var kind = (text[0], update) switch
        {
            ((byte)'r', false) => LuaFileMode.Read,
            ((byte)'r', true) => LuaFileMode.ReadUpdate,
            ((byte)'w', false) => LuaFileMode.Write,
            ((byte)'w', true) => LuaFileMode.WriteUpdate,
            ((byte)'a', false) => LuaFileMode.Append,
            _ => LuaFileMode.AppendUpdate,
        };
        mode = new IoMode(kind, exclusive);
        return true;
    }
}
