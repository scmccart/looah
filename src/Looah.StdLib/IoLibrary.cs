namespace Looah;

/// <summary>
/// Lua 5.1's <c>io</c> table (§5.7) over a host's file system (add-host-libraries D4), on the runtime's public API
/// (host-ports R9). Results and messages are PUC-Rio 5.1.5's on Linux, where <c>liolib.c</c> passes modes to glibc's
/// <c>fopen</c> and reads numbers with <c>fscanf("%lf")</c>. File methods are in <c>IoLibrary.File.cs</c>, reading in
/// <c>IoLibrary.Read.cs</c>. There is no <c>io.popen</c>.
/// </summary>
internal sealed partial class IoLibrary : LuaLibrary
{
    private readonly ILuaFileSystem _files;
    private readonly LuaIoOptions _options;

    public IoLibrary(ILuaFileSystem files, LuaIoOptions options)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _files = files;
        _options = options;
    }

    public override string Name => "io";

    public override void Install(LuaEngine engine)
    {
        // One state per installation, owned by the engine, which closes its files when disposed (D6).
        var state = new IoState(engine, _files, _options);
        engine.Own(state);

        var io = engine.CreateTable(0, 16);
        void Set(string name, LuaHostFunction body) => io[engine.CreateString(name)] = engine.CreateFunction(name, body);
        Set("close", (ref LuaCallContext c) => Close(ref c, state));
        Set("flush", (ref LuaCallContext c) => Flush(ref c, state, DefaultFile(ref c, state, output: true)));
        Set("input", (ref LuaCallContext c) => SetDefault(ref c, state, output: false));
        Set("lines", (ref LuaCallContext c) => Lines(ref c, state));
        Set("open", (ref LuaCallContext c) => Open(ref c, state));
        Set("output", (ref LuaCallContext c) => SetDefault(ref c, state, output: true));
        Set("read", (ref LuaCallContext c) => Read(ref c, state, DefaultFile(ref c, state, output: false), 0));
        Set("tmpfile", (ref LuaCallContext c) => TemporaryFile(ref c, state));
        Set("type", (ref LuaCallContext c) => Type(ref c, state));
        Set("write", (ref LuaCallContext c) => Write(ref c, state, DefaultFile(ref c, state, output: true), 0));
        io[engine.CreateString("stdin")] = state.Stdin;
        io[engine.CreateString("stdout")] = state.Stdout;
        io[engine.CreateString("stderr")] = state.Stderr;
        InstallMethods(engine, state);
        engine.Globals[engine.CreateString("io")] = io;
    }

    // io.open(filename [, mode]): the mode as glibc reads it, then the path policy, the open-file limit and the port.
    private static int Open(ref LuaCallContext c, IoState state)
    {
        var path = c.CheckString(0);
        var mode = c[1].IsNil ? "r"u8 : c.CheckString(1).AsSpan();
        if (!IoMode.TryParse(mode, out var parsed))
        {
            return Fail(ref c, state, path, LuaIoResult.Failure(LuaIoResult.InvalidArgument));
        }

        var result = state.Open(path.AsSpan(), parsed, out var handle);
        return result.Succeeded ? c.Return(handle) : Fail(ref c, state, path, result);
    }

    private static int TemporaryFile(ref LuaCallContext c, IoState state)
    {
        var result = state.OpenTemporary(out var handle);
        return result.Succeeded ? c.Return(handle) : Fail(ref c, result);
    }

    // io.close([file]): with no argument at all, the default output (5.1's lua_isnone; nil is a bad argument).
    private static int Close(ref LuaCallContext c, IoState state)
    {
        var file = c.ArgumentCount == 0 ? (IoFile)state.DefaultOutput.Value : CheckFile(ref c, state, 0);
        if (file.Closed)
        {
            c.Error("attempt to use a closed file");
        }

        if (file.IsStandard)
        {
            return c.Return(LuaValue.Nil, state.CannotCloseStandard);
        }

        try
        {
            state.Close(file);
        }
        catch (IOException e)
        {
            return Fail(ref c, IoState.FromException(e));
        }

        return c.Return(true);
    }

    private static int Type(ref LuaCallContext c, IoState state)
    {
        var file = state.AsFile(c.CheckAny(0));
        return c.Return(file is null ? LuaValue.Nil : file.Closed ? state.ClosedFileName : state.FileName);
    }

    // io.input([file]) and io.output([file]): a name opens a file ("r" or "w") and raises if it can't; a handle must be
    // open. Either way the result is the current default.
    private static int SetDefault(ref LuaCallContext c, IoState state, bool output)
    {
        var argument = c[0];
        if (!argument.IsNil)
        {
            if (argument.IsString || argument.IsNumber)
            {
                var name = c.CheckString(0);
                var mode = new IoMode(output ? LuaFileMode.Write : LuaFileMode.Read, Exclusive: false);
                var result = state.Open(name.AsSpan(), mode, out var handle);
                if (!result.Succeeded)
                {
                    c.ArgumentError(0, $"{name}: {result.Message}");
                }

                SetDefault(state, output, handle!);
            }
            else
            {
                if (CheckFile(ref c, state, 0).Closed)
                {
                    c.Error("attempt to use a closed file");
                }

                SetDefault(state, output, argument.AsUserdata());
            }
        }

        return c.Return(output ? state.DefaultOutput : state.DefaultInput);
    }

    private static void SetDefault(IoState state, bool output, LuaUserdata handle)
    {
        if (output)
        {
            state.DefaultOutput = handle;
        }
        else
        {
            state.DefaultInput = handle;
        }
    }

    // io.lines([filename]): a named file is closed at its end; without one, the default input, left open.
    private static int Lines(ref LuaCallContext c, IoState state)
    {
        if (c[0].IsNil)
        {
            // 5.1 checks argument 1 for a handle, so io.lines(nil) is a bad argument and only io.lines() works.
            if (c.ArgumentCount > 0)
            {
                c.TypeError(0, "FILE*");
            }

            if (((IoFile)state.DefaultInput.Value).Closed)
            {
                c.Error("attempt to use a closed file");
            }

            return c.Return(LineIterator(state, state.DefaultInput, close: false));
        }

        var name = c.CheckString(0);
        var result = state.Open(name.AsSpan(), new IoMode(LuaFileMode.Read, Exclusive: false), out var handle);
        if (!result.Succeeded)
        {
            c.ArgumentError(0, $"{name}: {result.Message}");
        }

        return c.Return(LineIterator(state, handle!, close: true));
    }

    // The default input or output, which may have been closed (5.1's getiofile).
    private static IoFile DefaultFile(ref LuaCallContext c, IoState state, bool output)
    {
        var file = (IoFile)(output ? state.DefaultOutput : state.DefaultInput).Value;
        if (file.Closed)
        {
            c.Error(output ? "standard output file is closed" : "standard input file is closed");
        }

        return file;
    }

    // luaL_checkudata against the handles' metatable: "FILE* expected"; closed handles pass, for close and tostring.
    private static IoFile CheckFile(ref LuaCallContext c, IoState state, int index)
    {
        var file = state.AsFile(c[index]);
        if (file is null)
        {
            c.TypeError(index, "FILE*");
        }

        return file;
    }

    // An open handle, as 5.1's tofile.
    private static IoFile CheckOpenFile(ref LuaCallContext c, IoState state, int index)
    {
        var file = CheckFile(ref c, state, index);
        if (file.Closed)
        {
            c.Error("attempt to use a closed file");
        }

        return file;
    }

    // 5.1's pushresult for a failure without a file name: nil, the message and the code.
    private static int Fail(ref LuaCallContext c, LuaIoResult result)
    {
        c.Push(LuaValue.Nil);
        c.Push(c.Engine.CreateString(result.Message!));
        c.Push(result.Code);
        return 3;
    }

    // ... and with one: nil, "path: message" and the code.
    private static int Fail(ref LuaCallContext c, IoState state, LuaString path, LuaIoResult result)
    {
        c.Push(LuaValue.Nil);
        c.Push(state.PathMessage(path.AsSpan(), result.Message!));
        c.Push(result.Code);
        return 3;
    }
}
