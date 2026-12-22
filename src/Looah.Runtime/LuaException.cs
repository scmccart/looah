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
        : base(Describe(value))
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

    private static string Describe(LuaValue value) => value.Type switch
    {
        LuaType.String or LuaType.Number => value.ToString(),
        LuaType.Nil => "nil",
        LuaType.Boolean or LuaType.Table or LuaType.Function or LuaType.Thread or LuaType.Userdata =>
            "(error object is a " + value.Type.Name() + " value)",
        _ => throw new System.Diagnostics.UnreachableException(),
    };
}

/// <summary>
/// Raises Lua errors (types-and-errors R5). Throwing from a separate method keeps the throw out of hot callers, so
/// they stay small enough to inline.
/// </summary>
internal static class LuaThrow
{
    [DoesNotReturn]
    public static void StringLengthOverflow() => throw new LuaException("string length overflow");

    [DoesNotReturn]
    public static void WrongType(LuaType expected, LuaType actual) =>
        throw new InvalidOperationException($"The value is a {actual.Name()}, not a {expected.Name()}.");
}
