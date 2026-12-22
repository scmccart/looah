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

    /// <summary>The error object.</summary>
    public LuaValue Value { get; }

    /// <summary>
    /// The error object as text, made only when asked for: a script that catches the error with <c>pcall</c> never
    /// pays for it.
    /// </summary>
    public override string Message => Value.Type switch
    {
        LuaType.String or LuaType.Number => Value.ToString(),
        LuaType.Nil => "nil",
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
