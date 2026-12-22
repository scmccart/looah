namespace Looah;

/// <summary>
/// One piece of Lua 5.1's <c>os</c> table (§5.8), opened with the port it needs (add-host-libraries D5). Each piece adds
/// its functions to one <c>os</c> table, made by the first piece opened. Skeleton: the functions come with tasks 4.1
/// and 4.2.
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
}

/// <summary><c>clock</c>, <c>date</c>, <c>difftime</c>, <c>time</c> and <c>setlocale</c>.</summary>
internal sealed class OsTimeLibrary : OsPiece
{
    private readonly TimeProvider _clock;

    public OsTimeLibrary(TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        _clock = clock;
    }

    protected override void AddTo(LuaEngine engine, LuaTable os) => _ = _clock;
}

/// <summary><c>remove</c>, <c>rename</c> and <c>tmpname</c>.</summary>
internal sealed class OsFilesLibrary : OsPiece
{
    private readonly ILuaFileSystem _files;

    public OsFilesLibrary(ILuaFileSystem files)
    {
        ArgumentNullException.ThrowIfNull(files);
        _files = files;
    }

    protected override void AddTo(LuaEngine engine, LuaTable os) => _ = _files;
}

/// <summary><c>getenv</c>.</summary>
internal sealed class OsEnvironmentLibrary : OsPiece
{
    private readonly ILuaEnvironment _environment;

    public OsEnvironmentLibrary(ILuaEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        _environment = environment;
    }

    protected override void AddTo(LuaEngine engine, LuaTable os) => _ = _environment;
}

/// <summary><c>execute</c> and <c>exit</c>.</summary>
internal sealed class OsProcessLibrary : OsPiece
{
    private readonly ILuaProcess _process;

    public OsProcessLibrary(ILuaProcess process)
    {
        ArgumentNullException.ThrowIfNull(process);
        _process = process;
    }

    protected override void AddTo(LuaEngine engine, LuaTable os) => _ = _process;
}
