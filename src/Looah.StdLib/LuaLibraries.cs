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

    /// <summary>The <c>coroutine</c> table (§5.2): <c>create</c>, <c>resume</c>, <c>running</c>, <c>status</c>, <c>wrap</c> and <c>yield</c>.</summary>
    public static LuaLibrary Coroutine { get; } = new CoroutineLibrary();

    /// <summary>
    /// The <c>string</c> table (§5.4) and the string metatable, so <c>s:upper()</c> works. Pattern matching is bounded
    /// by <see cref="LuaEngineOptions.MaxPatternSteps"/>, and results by <see cref="LuaEngineOptions.MaxStringLength"/>.
    /// </summary>
    public static LuaLibrary String { get; } = new StringLibrary();

    /// <summary>
    /// The <c>table</c> table (§5.5): <c>concat</c>, <c>insert</c>, <c>maxn</c>, <c>remove</c> and <c>sort</c>, and 5.1's
    /// <c>foreach</c>, <c>foreachi</c>, <c>getn</c> and <c>setn</c>. <c>sort</c> orders ties as PUC-Rio 5.1.5 does.
    /// </summary>
    public static LuaLibrary Table { get; } = new TableLibrary();

    /// <summary>
    /// The <c>math</c> table (§5.6). <c>math.random</c> draws from the engine's own generator, seeded by
    /// <c>LuaEngineOptions.RandomSeed</c>, so a seed fixes every draw (replays, lockstep).
    /// </summary>
    public static LuaLibrary Math { get; } = new MathLibrary();

    /// <summary>
    /// Every library that reaches nothing outside the engine: no files, processes, environment, clock or engine
    /// internals. Safe for untrusted scripts, whose only output is through the host's <see cref="LuaEngineOptions.Output"/>.
    /// </summary>
    /// <remarks>A new array each time, so a caller can't change what others get.</remarks>
    public static LuaLibrary[] Safe => [Base, Coroutine, String, Table, Math];
}
