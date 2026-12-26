using System.Diagnostics.CodeAnalysis;

namespace Looah;

/// <summary>
/// A Lua error: what <c>error</c> raises and <c>pcall</c> catches. Every Lua error is one, and nothing else is
/// (types-and-errors R5). <see cref="Value"/> is the error object, which needn't be a string.
/// </summary>
public class LuaException : Exception
{
    /// <summary>Creates an error whose object is <paramref name="value"/>.</summary>
    public LuaException(LuaValue value)
    {
        Value = value;
    }

    /// <summary>Creates an error whose object is the string <paramref name="message"/>.</summary>
    public LuaException(string message)
        : this(new LuaValue(LuaString.FromString(message)))
    {
    }

    /// <summary>Creates an error whose object is <paramref name="value"/>, caused by <paramref name="inner"/>.</summary>
    public LuaException(LuaValue value, Exception? inner)
        : base(null, inner)
    {
        Value = value;
    }

    /// <summary>The error object.</summary>
    public LuaValue Value { get; }

    /// <summary>
    /// The Lua functions that were active when the error left the engine, innermost first, in PUC-Rio's format
    /// (<c>stack traceback:</c> and one line per level). Null while the error is still inside Lua.
    /// </summary>
    public string? LuaTraceback { get; internal set; }

    /// <summary>Whether the error came from an error handler, so it is reported as "error in error handling".</summary>
    internal bool InHandler { get; init; }

    /// <summary>
    /// The stack slot of the xpcall frame whose handler has already run for this error, while its frames were in place;
    /// -1 if none has. A slot rather than a flag, so an error rethrown into another xpcall gets that one's handler.
    /// </summary>
    internal int HandledAt { get; set; } = -1;

    /// <summary>What the handler returned, for the frame at <see cref="HandledAt"/>.</summary>
    internal LuaValue HandledValue { get; set; }

    /// <summary>Whether calls between .NET and Lua nested too deeply, here or in an engine the call went through.</summary>
    internal bool IsNesting { get; set; }

    /// <summary>The engine it has left for .NET, if any.</summary>
    internal LuaEngine? Left { get; set; }

    /// <summary>Whether it left another engine than <paramref name="engine"/>.</summary>
    internal bool IsForeignTo(LuaEngine engine) => Left is not null && !ReferenceEquals(Left, engine);

    /// <summary>
    /// The error as <paramref name="engine"/> may catch it. One that left another engine, whose code the host called from a
    /// function of this one or by raising an event, becomes its text, with the original as the inner exception: its object
    /// would give this engine's scripts a way into the other (engine R4).
    /// </summary>
    internal LuaException In(LuaEngine engine) =>
        !IsForeignTo(engine)
            ? this
            : new LuaException(Value.Type is LuaType.Nil or LuaType.Boolean or LuaType.Number or LuaType.String ? Value : new LuaException(Message).Value, this)
            {
                IsNesting = IsNesting || InHandler,
            };

    /// <summary>
    /// The error object as text, made only when asked for: a script that catches the error with <c>pcall</c> never
    /// pays for it.
    /// </summary>
    public override string Message => Value.Type switch
    {
        LuaType.String or LuaType.Number => Value.ToString(),
        LuaType.Nil => "nil",
        LuaType.Userdata when Value.AsUserdata().Value is Exception host => host.Message,
        LuaType.Boolean or LuaType.Table or LuaType.Function or LuaType.Thread or LuaType.Userdata =>
            "(error object is a " + Value.TypeName + " value)",
        _ => throw new System.Diagnostics.UnreachableException(),
    };
}

/// <summary>
/// Throw helpers. Throwing from a separate method keeps the throw out of hot callers, so they stay small enough to
/// inline. Lua errors are <see cref="LuaException"/> (types-and-errors R5); host misuse is a .NET exception.
/// </summary>
internal static class LuaThrow
{
    /// <summary>A Lua error: a string would pass the engine's length limit.</summary>
    [DoesNotReturn]
    public static void StringLengthOverflow() => throw new LuaException("string length overflow");

    /// <summary>A Lua error: the engine's memory budget is used up. PUC-Rio's message, which has no position either.</summary>
    [DoesNotReturn]
    public static void NotEnoughMemory() => throw new LuaException("not enough memory");

    /// <summary>A Lua error: a table was written with a nil key.</summary>
    [DoesNotReturn]
    public static void TableIndexIsNil() => throw new LuaException("table index is nil");

    /// <summary>A Lua error: a table was written with a NaN key.</summary>
    [DoesNotReturn]
    public static void TableIndexIsNaN() => throw new LuaException("table index is NaN");

    /// <summary>A Lua error: <c>next</c> was given a key that isn't in the table.</summary>
    [DoesNotReturn]
    public static void InvalidKeyToNext() => throw new LuaException("invalid key to 'next'");

    /// <summary>Host misuse, not a Lua error: a value was read as a type it doesn't have (design D5).</summary>
    [DoesNotReturn]
    public static void WrongType(LuaType expected, LuaType actual) =>
        throw new InvalidOperationException($"The value is a {actual.Name()}, not a {expected.Name()}.");
}
