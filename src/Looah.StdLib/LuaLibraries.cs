namespace Looah;

/// <summary>
/// The standard libraries, to pass to <see cref="LuaEngine.Open"/> (add-base-library D1). A new engine has none; open
/// the ones a script should have.
/// </summary>
/// <example>
/// <code>
/// var engine = new LuaEngine(new LuaEngineOptions { Output = new StreamOutput(Console.OpenStandardOutput()) });
/// engine.Open(LuaLibraries.Safe);
/// </code>
/// </example>
public static class LuaLibraries
{
    /// <summary>
    /// The basic functions (§5.1): <c>print</c>, <c>pcall</c>, <c>pairs</c>, <c>tostring</c> and the rest, without
    /// <c>loadfile</c> and <c>dofile</c>, which need file access, and without <c>getfenv</c> and <c>setfenv</c>
    /// (<see cref="Environments"/>).
    /// </summary>
    public static LuaLibrary Base { get; } = new BaseLibrary();

    /// <summary>
    /// <c>getfenv</c> and <c>setfenv</c>. Not in <see cref="Safe"/>: they hand a script the environment of any Lua
    /// function it can reach or that called it, so open them only if every such function may share the script's
    /// environment, as when everything runs in the globals.
    /// </summary>
    public static LuaLibrary Environments { get; } = new EnvironmentLibrary();

    /// <summary>
    /// The <c>coroutine</c> table (§5.2): <c>create</c>, <c>resume</c>, <c>running</c>, <c>status</c>, <c>wrap</c> and
    /// <c>yield</c>, and LuaJIT 2.1's <c>isyieldable</c>.
    /// </summary>
    public static LuaLibrary Coroutine { get; } = new CoroutineLibrary();

    /// <summary>
    /// The <c>string</c> table (§5.4) and the string metatable, so <c>s:upper()</c> works. Pattern matching is bounded
    /// by <see cref="LuaEngineOptions.MaxPatternSteps"/>, and results by <see cref="LuaEngineOptions.MaxStringLength"/>.
    /// </summary>
    public static LuaLibrary String { get; } = new StringLibrary();

    /// <summary>
    /// The <c>table</c> table (§5.5): <c>concat</c>, <c>insert</c>, <c>maxn</c>, <c>remove</c> and <c>sort</c>, and 5.1's
    /// <c>foreach</c>, <c>foreachi</c>, <c>getn</c> and <c>setn</c>. <c>sort</c> orders ties as PUC-Rio 5.1.5 does.
    /// LuaJIT 2.1's <c>move</c> is there too; its <c>table.new</c> and <c>table.clear</c> are reached through
    /// <c>require</c> when <see cref="Package"/> is open, whichever of the two opens first.
    /// </summary>
    public static LuaLibrary Table { get; } = new TableLibrary();

    /// <summary>
    /// The <c>math</c> table (§5.6). <c>math.random</c> draws from the engine's own generator, seeded by
    /// <c>LuaEngineOptions.RandomSeed</c>, so a seed fixes every draw (replays, lockstep).
    /// </summary>
    public static LuaLibrary Math { get; } = new MathLibrary();

    /// <summary>
    /// The <c>io</c> table (§5.7) over <paramref name="files"/>, with <c>io.stdout</c> on the engine's output (add-host-libraries
    /// D4). Not in <see cref="Safe"/>: a script reaches every file <paramref name="files"/> holds. There is no
    /// <c>io.popen</c>. Files a script leaves open are flushed and closed when the engine is disposed (D6).
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="files"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A limit in <paramref name="options"/> is out of range.</exception>
    public static LuaLibrary Io(ILuaFileSystem files, LuaIoOptions? options = null) => new IoLibrary(files, options ?? new LuaIoOptions());

    /// <summary>
    /// <c>os.clock</c>, <c>date</c>, <c>difftime</c>, <c>time</c> and <c>setlocale</c> on <paramref name="clock"/> and its
    /// time zone (add-host-libraries D5). Not in <see cref="Safe"/>: a script that can measure time has a timing channel.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="clock"/> is null.</exception>
    public static LuaLibrary OsTime(TimeProvider clock) => new OsTimeLibrary(clock);

    /// <summary><c>os.remove</c>, <c>rename</c> and <c>tmpname</c> on <paramref name="files"/> (add-host-libraries D5).</summary>
    /// <exception cref="ArgumentNullException"><paramref name="files"/> is null.</exception>
    public static LuaLibrary OsFiles(ILuaFileSystem files) => new OsFilesLibrary(files);

    /// <summary><c>os.getenv</c> on <paramref name="environment"/> (add-host-libraries D5).</summary>
    /// <exception cref="ArgumentNullException"><paramref name="environment"/> is null.</exception>
    public static LuaLibrary OsEnvironment(ILuaEnvironment environment) => new OsEnvironmentLibrary(environment);

    /// <summary>
    /// <c>os.execute</c> and <c>os.exit</c> on <paramref name="process"/> (add-host-libraries D5, D7): apart from the other
    /// pieces, so a host can grant time, files and the environment without granting the process.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="process"/> is null.</exception>
    public static LuaLibrary OsProcess(ILuaProcess process) => new OsProcessLibrary(process);

    /// <summary>
    /// The <c>debug</c> table (§5.9): <c>traceback</c>, <c>getinfo</c>, <c>getlocal</c>, <c>setlocal</c>,
    /// <c>getupvalue</c>, <c>setupvalue</c>, <c>getmetatable</c>, <c>setmetatable</c>, <c>getfenv</c>, <c>setfenv</c> and
    /// <c>getregistry</c>, without <c>debug.debug</c>. Not in <see cref="Safe"/>: a script with it reads and changes
    /// everything on its stack and every value's metatable and environment, including the metatables every string or
    /// number shares, and the locals of any function that calls it. <c>getregistry</c> is a table of the library's own,
    /// one per engine.
    /// </summary>
    public static LuaLibrary Debug { get; } = new DebugLibrary();

    /// <summary>
    /// <c>require</c>, <c>module</c> and the <c>package</c> table (§5.3), finding modules in <c>package.preload</c>,
    /// then <paramref name="options"/>' overrides, then <paramref name="source"/> through <c>package.path</c>
    /// (<c>?.lua;?/init.lua</c>), whose candidates pass <see cref="LuaPath.TryNormalize(ReadOnlySpan{byte}, out string?)"/>. Without a source, only
    /// <c>preload</c> and the overrides find modules. Not in <see cref="Safe"/>: <c>module</c> sets the environment of
    /// the Lua function that calls it (add-debug-and-package-libraries D3). Native libraries never load:
    /// <c>package.loadlib</c> and the C loaders fail, as a PUC-Rio built without <c>dlopen</c>.
    /// </summary>
    /// <remarks>
    /// <c>package.loaded</c> starts with the standard libraries already open (<c>_G</c>, <c>string</c>, …) and
    /// <c>package</c>, as 5.1's does, so open this one last.
    /// </remarks>
    public static LuaLibrary Package(ILuaModuleSource? source = null, LuaPackageOptions? options = null) =>
        new PackageLibrary(source, options ?? new LuaPackageOptions());

    /// <summary>
    /// <c>loadfile</c> and <c>dofile</c> (§5.1), reading through <paramref name="files"/> and its path policy and
    /// compiling source only (add-debug-and-package-libraries D4). Without a file name they read
    /// <paramref name="io"/>'s <see cref="LuaIoOptions.Input"/>; pass the options given to <see cref="Io"/> so both
    /// read the same standard input. Without one, standard input is a missing file. Not in <see cref="Safe"/>: a
    /// script runs any file <paramref name="files"/> holds.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="files"/> is null.</exception>
    public static LuaLibrary FileLoading(ILuaFileSystem files, LuaIoOptions? io = null) => new FileLoadingLibrary(files, io);

    /// <summary>
    /// Every library that reaches nothing outside the engine: no files, processes, environment, clock or engine
    /// internals. Safe for untrusted scripts, whose only output is through the host's <see cref="LuaEngineOptions.Output"/>.
    /// </summary>
    /// <remarks>A new array each time, so a caller can't change what others get.</remarks>
    public static LuaLibrary[] Safe => [Base, Coroutine, String, Table, Math, Bit];

    /// <summary>
    /// LuaJIT 2.1's <c>bit</c> table: <c>tobit</c>, <c>tohex</c>, <c>bnot</c>, <c>band</c>, <c>bor</c>, <c>bxor</c>,
    /// <c>lshift</c>, <c>rshift</c>, <c>arshift</c>, <c>rol</c>, <c>ror</c> and <c>bswap</c>, on signed 32-bit integers.
    /// With <see cref="Package"/> opened after it, <c>require "bit"</c> returns it, as for the other standard libraries.
    /// </summary>
    public static LuaLibrary Bit { get; } = new BitLibrary();
}
