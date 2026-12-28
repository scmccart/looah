namespace Looah.Interop;

/// <summary>
/// What an engine offers to someone who writes a library as basic as Lua's own: <c>((ILuaLibrarySupport)engine)</c>. A host
/// that runs scripts has no need of it.
/// </summary>
// The standard library uses only what any library can (host-ports R9), so these are public, but off LuaEngine's own
// members, where every host would see them (D-105).
public interface ILuaLibrarySupport
{
    /// <summary>The most bytes <see cref="FormatNumber"/> writes.</summary>
    public const int MaxNumberLength = NumberFormatter.MaxLength;

    /// <summary>
    /// Makes the function <c>coroutine.wrap</c> returns: each call resumes a coroutine running
    /// <paramref name="function"/> with the call's arguments and returns what it yields or returns, and an error in the
    /// coroutine is raised in the caller. The coroutine's thread is reused once it ends, unless the coroutine made it a
    /// Lua value.
    /// </summary>
    LuaFunction CreateCoroutineFunction(LuaFunction function);

    /// <summary>
    /// Makes Lua's <c>pcall</c>, or <c>xpcall</c> with <paramref name="withHandler"/>. A Lua call to it runs its
    /// argument as a protected frame of the same loop, with no .NET call. From anywhere else (.NET, a host metamethod, a
    /// continuation, <c>pcall(pcall, f)</c>) it runs as a host function with a nested loop of its own, which counts against
    /// <see cref="LuaEngineOptions.MaxNesting"/>; a host wrapper that must not nest calls
    /// <see cref="LuaCallContext.CallProtectedThen"/> instead.
    /// </summary>
    LuaFunction CreateProtectedCall(bool withHandler);

    /// <summary>
    /// Whether the first line of <paramref name="source"/> is a line directive, such as <c># 12 "file.lua"</c>, which a
    /// chunk may start with. A loader that skips a file's first line if it starts with <c>#</c>, as Lua does for
    /// <c>#!</c> lines, should keep this one.
    /// </summary>
    /// <param name="source">The source, perhaps after a UTF-8 byte-order mark.</param>
    static bool StartsWithLineDirective(ReadOnlyMemory<byte> source) => Frontend.LuaCompiler.StartsWithLineDirective(source);

    /// <summary>
    /// Writes <paramref name="value"/> as <c>tostring</c> does (<c>%.14g</c>) into <paramref name="destination"/>,
    /// without creating a string, and returns the byte count.
    /// </summary>
    /// <param name="value">The number.</param>
    /// <param name="destination">At least <see cref="MaxNumberLength"/> bytes.</param>
    static int FormatNumber(double value, Span<byte> destination) => NumberFormatter.Format(value, destination);

    /// <summary>
    /// Reads <paramref name="text"/> as a number, as <c>tonumber</c> reads a string (<see cref="LuaString.TryParseNumber"/>),
    /// without creating a string: a decimal or hexadecimal numeral, <c>inf</c> or <c>nan</c>, with an optional sign and
    /// white space around it. The text ends at its first zero byte, as in PUC-Rio.
    /// </summary>
    /// <param name="text">The bytes to read.</param>
    /// <param name="value">The number, or 0 if <paramref name="text"/> isn't one.</param>
    /// <returns>Whether <paramref name="text"/> is a number.</returns>
    static bool TryParseNumber(ReadOnlySpan<byte> text, out double value) => Frontend.LuaNumber.TryParseText(text, out value);
}
