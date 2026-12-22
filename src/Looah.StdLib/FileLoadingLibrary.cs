using System.Text;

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
            var function = LoadFile(ref c, out var message);
            return function is null ? c.Return(LuaValue.Nil, message!) : c.Return(function);
        });
        engine.Globals[engine.CreateString("dofile")] = engine.CreateFunction("dofile", (ref LuaCallContext c) =>
        {
            var function = LoadFile(ref c, out var message);
            if (function is null)
            {
                c.Error(message!, level: 0); // lua_error: the message as it is
            }

            // Only the chunk's results: dofile passes it no arguments.
            return c.CallThen(function, [], static (ref LuaCallContext c, bool ok, int count) => count);
        });
    }

    // luaL_loadfile on argument 1 (a file name, or nil for standard input): the function, or null and the message.
    private LuaFunction? LoadFile(ref LuaCallContext c, out LuaString? message)
    {
        var engine = c.Engine;
        var fromFile = !c[0].IsNil;
        string chunkName;
        string? failure;
        byte[]? source = null;
        if (fromFile)
        {
            var name = c.CheckString(0);
            chunkName = "@" + name;
            failure = ReadFile(name, engine.Options.MaxStringLength, out source);
        }
        else
        {
            chunkName = StdinName;
            failure = _input is null
                ? "cannot open stdin: " + LuaIoResult.Describe(LuaIoResult.NotFound)
                : ReadStream(_input, "stdin", engine.Options.MaxStringLength, out source);
        }

        if (failure is not null)
        {
            message = engine.CreateString(failure);
            return null;
        }

        switch (engine.Load(SkipFirstLine(source!, fromFile), chunkName))
        {
            case LuaLoadResult.Loaded loaded:
                message = null;
                return loaded.Function;
            case LuaLoadResult.Rejected rejected:
                message = engine.CreateString(rejected.Message);
                return null;
            default:
                throw new System.Diagnostics.UnreachableException();
        }
    }

    // The file through the path policy and the port: null, or "cannot open name: reason". A directory opens in glibc
    // and fails on the first read, so its message says "read", as PUC-Rio's does on Linux.
    private string? ReadFile(LuaString name, int limit, out byte[]? source)
    {
        source = null;
        if (!LuaPath.TryNormalize(name.AsSpan(), out var path))
        {
            return $"cannot open {name}: {LuaPath.NotAllowed}";
        }

        var result = _files.Open(path, LuaFileMode.Read, out var stream);
        if (!result.Succeeded || stream is null)
        {
            var what = result.Code == LuaIoResult.IsADirectory ? "read" : "open";
            return $"cannot {what} {name}: {(result.Succeeded ? LuaIoResult.Describe(LuaIoResult.IoError) : result.Message)}";
        }

        using (stream)
        {
            return ReadStream(stream, name.ToString(), limit, out source);
        }
    }

    // The whole stream, capped at MaxStringLength as load's source is (D-066).
    private static string? ReadStream(Stream stream, string name, int limit, out byte[]? source)
    {
        source = null;
        var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        try
        {
            int read;
            while ((read = stream.Read(chunk)) > 0)
            {
                if (buffer.Length + read > limit)
                {
                    return "memory allocation error: block too big";
                }

                buffer.Write(chunk, 0, read);
            }
        }
        catch (IOException e)
        {
            return $"cannot read {name}: {LuaIoResult.FromException(e).Message}";
        }

        source = buffer.ToArray();
        return null;
    }

    // luaL_loadfile skips a first line starting with '#' (a Unix "#!" line) but keeps its newline, so line numbers stay
    // right. A file (not standard input) whose next byte is 1B is read from that byte, so it is refused as binary.
    private static ReadOnlyMemory<byte> SkipFirstLine(byte[] source, bool fromFile)
    {
        if (source.Length == 0 || source[0] != (byte)'#')
        {
            return source;
        }

        var newline = Array.IndexOf(source, (byte)'\n');
        var rest = newline < 0 ? source.Length : newline + 1;
        if (fromFile && rest < source.Length && source[rest] == 0x1B)
        {
            return source.AsMemory(rest);
        }

        var result = new byte[1 + source.Length - rest];
        result[0] = (byte)'\n';
        source.AsSpan(rest).CopyTo(result.AsSpan(1));
        return result;
    }
}
