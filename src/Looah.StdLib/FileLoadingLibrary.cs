namespace Looah;

/// <summary>
/// <c>loadfile</c> and <c>dofile</c> (§5.1) over a host's file port and its path policy (add-debug-and-package-libraries
/// D4), with PUC-Rio 5.1.5's messages (<c>luaL_loadfile</c>). They compile source only: a file starting with byte 1B is
/// refused as <c>load</c> refuses it (D-062). Without a name they read standard input: the stream in the
/// <see cref="LuaIoOptions"/> given, the same one <c>io.stdin</c> reads if the host passes <c>io</c> the same options.
/// </summary>
internal sealed class FileLoadingLibrary : LuaLibrary
{
    private const string StdinName = "=stdin";

    private readonly ILuaFileSystem _files;
    private readonly Stream? _input;

    public FileLoadingLibrary(ILuaFileSystem files, LuaIoOptions? io)
    {
        ArgumentNullException.ThrowIfNull(files);
        _files = files;
        _input = io?.Input;
    }

    public override string Name => "loadfile";

    public override void Install(LuaEngine engine)
    {
        engine.Globals[engine.CreateString("loadfile")] = engine.CreateFunction("loadfile", (ref LuaCallContext c) =>
        {
            // loadfile([name [, mode [, env]]]): LuaJIT 2.1's mode and environment (add-luajit-extensions D4). Its
            // arguments are checked in order before the file is read.
            if (!c[0].IsNil)
            {
                c.CheckString(0);
            }

            var mode = ChunkFiles.OptionalMode(ref c, 1);
            return Read(ref c, out var source, out var chunkName) is { } failure
                ? c.Return(LuaValue.Nil, c.Engine.CreateString(failure))
                : ChunkFiles.LoadAndReturn(
                    ref c, ChunkFiles.SkipHeader(source, fromFile: !c[0].IsNil), chunkName, mode, ChunkFiles.OptionalEnvironment(ref c, 2));
        });
        engine.Globals[engine.CreateString("dofile")] = engine.CreateFunction("dofile", (ref LuaCallContext c) =>
        {
            var failure = Read(ref c, out var source, out var chunkName);
            LuaFunction? function = null;
            if (failure is null)
            {
                ChunkFiles.TryFunction(ChunkFiles.Load(ref c, source, chunkName, fromFile: !c[0].IsNil), out function, out failure);
            }

            if (function is null)
            {
                c.ThrowError(c.Engine.CreateString(failure!), level: 0); // lua_error: the message as it is
            }

            // Only the chunk's results: dofile passes it no arguments.
            return c.CallThen(function!, [], static (ref LuaCallContext c, bool ok, int count) => count);
        });
    }

    // luaL_loadfile's read, of argument 1 (a file name, or nil for standard input): null and the source, or the message.
    private string? Read(ref LuaCallContext c, out ReadOnlyMemory<byte> source, out string chunkName)
    {
        var limit = c.Engine.Options.MaxStringLength;
        source = default;
        if (c[0].IsNil)
        {
            chunkName = StdinName;
            return _input is null
                ? "cannot open stdin: " + LuaIoResult.Describe(LuaIoResult.NotFound)
                : ReadStream(_input, "stdin", limit, c.Engine, out source);
        }

        var name = c.CheckString(0);
        Charged.ChargeText(c.Engine, name.Length);
        Charged.ChargeText(c.Engine, name.Length);   // and again in the message, or to open it
        chunkName = "@" + name;

        // A directory opens in glibc and fails on the first read, so its message says "read", as PUC-Rio's does on Linux.
        Stream? stream = null;
        var result = LuaPath.TryNormalize(name.AsSpan(), out var path) ? _files.Open(path, LuaFileMode.Read, out stream) : LuaPath.Refused;
        if (!result.Succeeded || stream is null)
        {
            stream?.Dispose();
            var what = result.Code == LuaIoResult.IsADirectory ? "read" : "open";
            return $"cannot {what} {name}: {(result.Succeeded ? LuaIoResult.Describe(LuaIoResult.IoError) : result.Message)}";
        }

        using (stream)
        {
            return ReadStream(stream, name.ToString(), limit, c.Engine, out source);
        }
    }

    // The whole stream, capped at MaxStringLength as load's source is (D-066).
    private static string? ReadStream(Stream stream, string name, int limit, LuaEngine engine, out ReadOnlyMemory<byte> source)
    {
        try
        {
            source = ChunkFiles.ReadCapped(stream, limit, engine);
        }
        catch (IOException e)
        {
            source = default;
            return $"cannot read {name}: {LuaIoResult.FromException(e).Message}";
        }

        return source.Length > limit ? ChunkFiles.TooBig : null;
    }
}
