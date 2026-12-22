namespace Looah;

/// <summary>
/// Lua 5.1's <c>io</c> table (§5.7) over a host's file system (add-host-libraries D4), on the runtime's public API
/// (host-ports R9). Skeleton: the functions come with tasks 3.1–3.4.
/// </summary>
internal sealed class IoLibrary : LuaLibrary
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
        _ = _files;
        _ = _options;
        engine.Globals[engine.CreateString("io")] = engine.CreateTable();
    }
}
