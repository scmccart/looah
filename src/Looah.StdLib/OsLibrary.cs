namespace Looah;

/// <summary>
/// One piece of Lua 5.1's <c>os</c> table (§5.8), opened with the port it needs (add-host-libraries D5). Each piece adds
/// its functions to one <c>os</c> table, made by the first piece opened. The clock piece is in <c>OsTimeLibrary.cs</c>.
/// </summary>
internal abstract class OsPiece : LuaLibrary
{
    public override string Name => "os";

    public override void Install(LuaEngine engine)
    {
        var name = engine.CreateString("os");
        var os = engine.Globals[name].IsTable ? engine.Globals[name].AsTable() : engine.CreateTable();
        engine.Globals[name] = os;
        AddTo(engine, os);
    }

    /// <summary>Sets this piece's functions in <paramref name="os"/>.</summary>
    protected abstract void AddTo(LuaEngine engine, LuaTable os);

    /// <summary>
    /// loslib's <c>os_pushresult</c> (host-ports R7): <c>true</c>, or <c>nil, "path: message", code</c> with the path
    /// as the script wrote it, up to a zero byte as C's <c>%s</c> reads it.
    /// </summary>
    protected static int PushResult(ref LuaCallContext c, LuaIoResult result, LuaString path)
    {
        if (result.Succeeded)
        {
            return c.Return(true);
        }

        var name = path.AsSpan();
        var zero = name.IndexOf((byte)0);
        if (zero >= 0)
        {
            name = name[..zero];
        }

        var message = System.Text.Encoding.UTF8.GetBytes(": " + result.Message);
        var text = new byte[name.Length + message.Length];
        name.CopyTo(text);
        message.CopyTo(text.AsSpan(name.Length));
        c.Push(LuaValue.Nil);
        c.Push(c.Engine.CreateString(text));
        c.Push(result.Code);
        return 3;
    }

    /// <summary>A Lua string as the C string a port would get from it: up to its first zero byte, as UTF-8.</summary>
    protected static string CString(LuaString s)
    {
        var bytes = s.AsSpan();
        var zero = bytes.IndexOf((byte)0);
        return System.Text.Encoding.UTF8.GetString(zero >= 0 ? bytes[..zero] : bytes);
    }
}

/// <summary>
/// <c>remove</c>, <c>rename</c> and <c>tmpname</c> on the host's file system (add-host-libraries D5): each path passes
/// <see cref="LuaPath.TryNormalize"/> first, and a refused one fails as the port's failures do, with
/// <see cref="LuaPath.NotAllowed"/> and 13.
/// </summary>
internal sealed class OsFilesLibrary : OsPiece
{
    private readonly ILuaFileSystem _files;

    public OsFilesLibrary(ILuaFileSystem files)
    {
        ArgumentNullException.ThrowIfNull(files);
        _files = files;
    }

    protected override void AddTo(LuaEngine engine, LuaTable os)
    {
        var files = _files;
        void Set(string name, LuaHostFunction body) => os[engine.CreateString(name)] = engine.CreateFunction(name, body);

        Set("remove", (ref LuaCallContext c) =>
        {
            var path = c.CheckString(0);
            var result = LuaPath.TryNormalize(path.AsSpan(), out var normalized) ? files.Remove(normalized) : LuaPath.Refused;
            return PushResult(ref c, result, path);
        });
        Set("rename", (ref LuaCallContext c) =>
        {
            var from = c.CheckString(0);
            var to = c.CheckString(1);

            // As 5.1's, the message names the old path, whichever path failed.
            var result = LuaPath.TryNormalize(from.AsSpan(), out var source) && LuaPath.TryNormalize(to.AsSpan(), out var target)
                ? files.Rename(source, target)
                : LuaPath.Refused;
            return PushResult(ref c, result, from);
        });
        Set("tmpname", (ref LuaCallContext c) =>
        {
            // The port's path, relative to its root: PUC-Rio's is an absolute /tmp path, which no port would accept.
            if (!files.CreateTemporary(out var path).Succeeded)
            {
                c.Error("unable to generate a unique filename");
            }

            return c.Return(c.Engine.CreateString(path));
        });
    }
}

/// <summary><c>getenv</c>, answered by the host's environment port alone (add-host-libraries D5).</summary>
internal sealed class OsEnvironmentLibrary : OsPiece
{
    private readonly ILuaEnvironment _environment;

    public OsEnvironmentLibrary(ILuaEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        _environment = environment;
    }

    protected override void AddTo(LuaEngine engine, LuaTable os)
    {
        var environment = _environment;
        os[engine.CreateString("getenv")] = engine.CreateFunction("getenv", (ref LuaCallContext c) =>
        {
            var value = environment.Get(CString(c.CheckString(0)));
            return c.Return(value is null ? LuaValue.Nil : c.Engine.CreateString(value));
        });
    }
}

/// <summary>
/// <c>execute</c> and <c>exit</c> on the host's process port (add-host-libraries D5, D7). When the port's <c>Exit</c>
/// returns, <c>os.exit</c> throws <see cref="LuaExitException"/>, which no protected call catches.
/// </summary>
internal sealed class OsProcessLibrary : OsPiece
{
    private readonly ILuaProcess _process;

    public OsProcessLibrary(ILuaProcess process)
    {
        ArgumentNullException.ThrowIfNull(process);
        _process = process;
    }

    protected override void AddTo(LuaEngine engine, LuaTable os)
    {
        var process = _process;
        os[engine.CreateString("execute")] = engine.CreateFunction("execute", (ref LuaCallContext c) =>
        {
            if (c[0].IsNil)
            {
                // system(NULL): the port's answer to whether there is a shell, as it is.
                return c.Return(process.Execute(null));
            }

            return c.Return(WaitStatus(process.Execute(CString(c.CheckString(0)))));
        });
        os[engine.CreateString("exit")] = engine.CreateFunction("exit", (ref LuaCallContext c) =>
        {
            // luaL_optint: EXIT_SUCCESS without a code; true or a string that isn't a number is a bad argument.
            var code = c.OptionalInt(0, 0);
            process.Exit(code);
            throw new LuaExitException(code);
        });
    }

    /// <summary>
    /// The port's exit code as 5.1 on Linux returns <c>system</c>'s result, a raw wait status: the code times 256, so
    /// <c>exit 3</c> gives 768. -1, the shell not starting, stays -1, as <c>system</c> returns it. A code outside 0 to
    /// 255 keeps its low 8 bits, as a POSIX parent sees a child's exit code.
    /// </summary>
    internal static int WaitStatus(int code) => code == -1 ? -1 : (code & 0xFF) << 8;
}
