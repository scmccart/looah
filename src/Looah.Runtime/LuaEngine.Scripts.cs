using System.Runtime.CompilerServices;

namespace Looah;

// The short ways to run a script and to share globals with it, over Load, Call and LuaConvert (D-106).
public sealed partial class LuaEngine
{
    /// <summary>Runs a script and returns its first result, or nil.</summary>
    /// <param name="source">The source text.</param>
    /// <param name="fileName">
    /// The name messages use, as it is: <c>mod.lua</c> gives <c>mod.lua:1: …</c>. The other methods take a chunk name
    /// instead, in which a file's name starts with <c>@</c>.
    /// </param>
    /// <exception cref="LuaException">The source has a syntax error, or the script raised an error.</exception>
    /// <remarks>
    /// To tell a syntax error from one the script raised, use <see cref="Load(string, string, LuaTable?)"/>. To run a script
    /// more than once, keep the function <see cref="LoadOrThrow(string, string, LuaTable?)"/> gives.
    /// </remarks>
    public LuaValue Run(string source, string fileName = "script")
    {
        ArgumentNullException.ThrowIfNull(fileName);
        return Call(LoadOrThrow(source, "@" + fileName));
    }

    /// <summary>Runs a script that is part of an assembly and returns its first result, or nil.</summary>
    /// <param name="script">The script, from a class marked <see cref="LuaScriptsAttribute"/>.</param>
    /// <exception cref="LuaException">The script was rejected, such as for want of memory, or it raised an error.</exception>
    public LuaValue Run(LuaScript script) => Call(LoadOrThrow(script));

    /// <summary>
    /// As <see cref="Load(string, string, LuaTable?)"/>, for a host that has nothing to do about a syntax error where it
    /// loads the script: the error is thrown.
    /// </summary>
    /// <inheritdoc cref="Load(ReadOnlyMemory{byte}, string, LuaTable?)" path="/param"/>
    /// <returns>The chunk's main function. Calling it runs the chunk.</returns>
    /// <exception cref="LuaException">The source was rejected.</exception>
    public LuaFunction LoadOrThrow(string source, string chunkName, LuaTable? environment = null) =>
        LoadedOrThrow(Load(source, chunkName, environment));

    /// <summary>
    /// As <see cref="Load(ReadOnlyMemory{byte}, string, LuaTable?)"/>, but throws the error of a source that was rejected.
    /// </summary>
    /// <inheritdoc cref="LoadOrThrow(string, string, LuaTable?)"/>
    public LuaFunction LoadOrThrow(ReadOnlyMemory<byte> source, string chunkName, LuaTable? environment = null) =>
        LoadedOrThrow(Load(source, chunkName, environment));

    /// <summary>
    /// As <see cref="Load(LuaScript, LuaTable?)"/>, but throws the error of a script that was rejected.
    /// </summary>
    /// <param name="script">The script, from a class marked <see cref="LuaScriptsAttribute"/>.</param>
    /// <param name="environment">The table the chunk's globals live in; the engine's <see cref="Globals"/> if null.</param>
    /// <returns>The chunk's main function. Calling it runs the chunk.</returns>
    /// <exception cref="LuaException">The script was rejected, such as for want of memory.</exception>
    public LuaFunction LoadOrThrow(LuaScript script, LuaTable? environment = null) => LoadedOrThrow(Load(script, environment));

    // The error is this engine's, as a function it called may be what loads the script.
    private LuaFunction LoadedOrThrow(LuaLoadResult result) => result switch
    {
        LuaLoadResult.Loaded loaded => loaded.Function,
        LuaLoadResult.Rejected rejected => throw new LuaException(rejected.Message) { Left = this },
        _ => throw new System.Diagnostics.UnreachableException(),
    };

    /// <summary>
    /// Sets the global <paramref name="name"/> to <paramref name="value"/>, converted as <see cref="LuaConvert{T}"/> does:
    /// a number, a string, a function, an object of a class marked <see cref="LuaObjectAttribute"/>, or any other type
    /// registered with the engine.
    /// </summary>
    /// <remarks>Raw: a metatable of <see cref="Globals"/> isn't consulted.</remarks>
    /// <exception cref="InvalidOperationException">The type has no conversion (<see cref="RegisterMarshaler"/>).</exception>
    public void SetGlobal<T>(string name, T value)
    {
        ArgumentNullException.ThrowIfNull(name);
        LuaConvert<T>.Require(this);
        EnterChecked();
        var thread = Current;
        var depth = thread.Depth;
        try
        {
            Globals[CreateString(name)] = LuaConvert<T>.ToLua(this, value);
        }
        catch (LuaException e) when (AttachTraceback(thread, depth, e))
        {
            throw; // not reached: the filter only records
        }
        finally
        {
            ExitChecked();
        }
    }

    /// <summary>
    /// The global <paramref name="name"/>, converted as <see cref="LuaConvert{T}"/> does. Ask for a
    /// <see cref="LuaValue"/>, or a nullable value type, if the script needn't have set it.
    /// </summary>
    /// <remarks>Raw: a metatable of <see cref="Globals"/> isn't consulted.</remarks>
    /// <exception cref="InvalidOperationException">The type has no conversion (<see cref="RegisterMarshaler"/>).</exception>
    /// <exception cref="LuaException">
    /// The value doesn't convert: "global 'x' is a table where a number was expected".
    /// </exception>
    public T GetGlobal<T>(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        LuaConvert<T>.Require(this);
        EnterChecked();
        var thread = Current;
        var depth = thread.Depth;
        try
        {
            var value = Globals[CreateString(name)];
            if (!LuaConvert<T>.TryFromLua(this, value, out var result))
            {
                throw GlobalError<T>(name, value);
            }

            this.KeepConverted(value, result);
            return result;
        }
        catch (LuaException e) when (AttachTraceback(thread, depth, e))
        {
            throw; // not reached: the filter only records
        }
        finally
        {
            ExitChecked();
        }
    }

    // The script made the wrong thing, so this is a Lua error, as it is for a result (ResultError).
    [MethodImpl(MethodImplOptions.NoInlining)]
    private LuaException GlobalError<T>(string name, LuaValue value) =>
        ConversionError($"global '{name}'", value, LuaConvert<T>.Explain(this, value), LuaConvert<T>.Expected(this));
}
