namespace Looah;

/// <summary>
/// The io library's state for one engine (add-host-libraries D4, D6): the handles' shared metatable, the default input
/// and output, the files still open, the bytes written against the quota, and scratch space for reads. The engine owns
/// it (<see cref="LuaEngine.Own"/>), and disposing it flushes and closes every file still open. Nothing is static
/// (engine R9).
/// </summary>
internal sealed class IoState : IDisposable, ILuaMemoryHolder
{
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
        Stdout = Wrap(new IoFile(engine.Options.Output));
        Stderr = Wrap(new IoFile(options.ErrorOutput));
        DefaultInput = Stdin;
        DefaultOutput = Stdout;
        Text = new StringState(engine);
        engine.AddMemoryHolder(this);
    }

    /// <summary>
    /// What a script can put things in or drop: the metatable, the default files, and the files open, which stay open,
    /// with their buffers, until the <c>__gc</c> of a dropped handle has run.
    /// </summary>
    public void MeasureMemory(LuaMemoryMeter meter)
    {
        meter.Add(Metatable);
        meter.Add(DefaultInput);
        meter.Add(DefaultOutput);
        meter.AddBytes((long)_open.Count * IoFile.OpenSize);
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

    public IoFile DefaultInputFile => (IoFile)DefaultInput.Value;

    public IoFile DefaultOutputFile => (IoFile)DefaultOutput.Value;

    /// <summary>The bytes written to the file system so far, holes included, against <see cref="LuaIoOptions.MaxBytesWritten"/>.</summary>
    public long Written { get; set; }

    /// <summary>How many files the script has open now, standard files aside.</summary>
    public int OpenCount => _open.Count;

    /// <summary>Whether the open-file limit is reached.</summary>
    public bool IsFull => _open.Count >= Options.MaxOpenFiles;

    /// <summary>Scratch space for reads longer than one buffer and for messages, capped by the string limit.</summary>
    public StringState Text { get; }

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

        // All that can be refused comes before there is a stream to leak: the memory, then the handle.
        Engine.ChargeMemory(IoFile.OpenSize + IoFile.ObjectSize);

        var admitted = Admit();
        if (!admitted.Succeeded)
        {
            return admitted;
        }

        var made = Wrap(new IoFile(mode.Mode));

        if (mode.Exclusive && mode.Mode is not (LuaFileMode.Read or LuaFileMode.ReadUpdate))
        {
            // glibc's "x": O_EXCL, so an existing file is refused. The port has no such mode, so look first, by reading.
            // Only "nothing there" lets the open go on: a file that can't be read (write-only, locked) still exists,
            // and opening it to write would empty it. A path the policy or the port's link checks refuse stays refused.
            var probe = OpenPort(normalized, LuaFileMode.Read, out var existing);
            existing?.Dispose();
            if (probe.Code is not (LuaIoResult.NotFound or LuaIoResult.NotADirectory))
            {
                return probe.Message == LuaPath.NotAllowed ? probe : LuaIoResult.Failure(LuaIoResult.Exists);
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
                return LuaIoResult.FromException(e);
            }
            catch
            {
                stream.Dispose(); // a port's bug: the error goes on, but the stream doesn't leak
                throw;
            }
        }

        handle = Register(made, stream!, temporaryPath: null);
        return LuaIoResult.Success;
    }

    /// <summary><c>io.tmpfile</c>: a new temporary file, open as <c>w+</c>, removed when it closes.</summary>
    public LuaIoResult OpenTemporary(out LuaUserdata? handle)
    {
        handle = null;
        var admitted = Admit();
        if (!admitted.Succeeded)
        {
            return admitted;
        }

        Engine.ChargeMemory(IoFile.OpenSize + IoFile.ObjectSize);
        var made = Wrap(new IoFile(LuaFileMode.WriteUpdate));   // before there is a file, as in Open
        var created = Files.CreateTemporary(out var path);
        if (!created.Succeeded)
        {
            return created;
        }

        LuaIoResult result;
        Stream? stream;
        try
        {
            result = OpenPort(path, LuaFileMode.WriteUpdate, out stream);
        }
        catch
        {
            Files.Remove(path); // a port's bug: the error goes on, but the file it made doesn't stay behind
            throw;
        }

        if (!result.Succeeded)
        {
            Files.Remove(path);
            return result;
        }

        handle = Register(made, stream!, path);
        return LuaIoResult.Success;
    }

    /// <summary>
    /// Closes <paramref name="file"/> if it is open and not a standard file, ignoring a failure, as 5.1's <c>io_gc</c>
    /// and the end of <c>io.lines</c> drop <c>fclose</c>'s result.
    /// </summary>
    public void CloseQuietly(IoFile file)
    {
        if (file.Closed || file.IsStandard)
        {
            return;
        }

        try
        {
            Close(file);
        }
        catch (Exception e) when (IsStreamFailure(e))
        {
            // dropped, as in 5.1
        }
    }

    /// <summary>
    /// Whether <paramref name="e"/>, from a file's stream, is a failure the script sees as <c>nil, message, code</c>: an
    /// <see cref="IOException"/>, or the <see cref="ArgumentOutOfRangeException"/> a <c>FileStream</c> throws on
    /// Linux for EFBIG, a write past the largest file the file system holds. Anything else is a port's bug, which
    /// becomes a Lua error (D-061).
    /// </summary>
    public static bool IsStreamFailure(Exception e) => e is IOException or ArgumentOutOfRangeException;

    /// <summary>The result for a stream failure (<see cref="IsStreamFailure"/>).</summary>
    public static LuaIoResult StreamFailure(Exception e) =>
        e is ArgumentOutOfRangeException ? LuaIoResult.Failure(LuaIoResult.FileTooLarge) : LuaIoResult.FromException(e);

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
    /// Flushes and closes every file still open, then forgets them (D6). A stream's failure is dropped, as 5.1's
    /// <c>io_gc</c> drops <c>fclose</c>'s result, so a file a script left in a bad state can't make the host's dispose
    /// throw; a port's bug (any other exception) is rethrown at the end, the first one.
    /// </summary>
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
            catch (Exception e) when (IsStreamFailure(e))
            {
                // dropped, as in 5.1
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
            return LuaIoResult.FromException(e);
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

    // Whether one more file may open: none once the engine is disposed, as nothing would close it, and no more than the
    // open-file limit.
    private LuaIoResult Admit() =>
        Disposed ? LuaIoResult.Failure(LuaIoResult.BadFile)
        : _open.Count >= Options.MaxOpenFiles ? LuaIoResult.Failure(LuaIoResult.TooManyOpenFiles)
        : LuaIoResult.Success;

    // Opens the handle made by Wrap. Nothing here can fail.
    private LuaUserdata Register(LuaUserdata handle, Stream stream, string? temporaryPath)
    {
        var file = (IoFile)handle.Value;
        file.Attach(stream, temporaryPath);
        file.Slot = _open.Count;
#pragma warning disable RS0030 // bounded by MaxOpenFiles (engine R4)
        _open.Add(file);
#pragma warning restore RS0030
        return handle;
    }

    private LuaUserdata Wrap(IoFile file) => Engine.CreateUserdata(file, Metatable);
}

/// <summary>A C <c>fopen</c> mode as glibc reads it (add-host-libraries D4).</summary>
internal readonly record struct IoMode(LuaFileMode Mode, bool Exclusive)
{
    /// <summary>
    /// Reads <paramref name="text"/> as glibc's <c>fopen</c> does, which is what PUC-Rio 5.1.5 does on Linux (it passes
    /// the mode through unchecked): up to the first NUL, the first character is <c>r</c>, <c>w</c> or <c>a</c>; of the
    /// next six, <c>+</c> asks for update and <c>x</c> for exclusive creation, a comma ends the scan, and any other
    /// character (<c>b</c>, <c>t</c>, ...) is ignored. Otherwise the mode is invalid (EINVAL).
    /// </summary>
    public static bool TryParse(ReadOnlySpan<byte> text, out IoMode mode)
    {
        mode = default;
        text = CText.UpToZero(text);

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
