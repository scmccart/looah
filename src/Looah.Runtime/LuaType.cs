namespace Looah;

/// <summary>The eight types of Lua 5.1 (§2.2), as <see cref="LuaValue.Type"/> reports them.</summary>
public enum LuaType : byte
{
    /// <summary><c>nil</c>, the type of the default <see cref="LuaValue"/>.</summary>
    Nil,

    /// <summary><c>true</c> and <c>false</c>.</summary>
    Boolean,

    /// <summary>A double-precision number.</summary>
    Number,

    /// <summary>An immutable byte string, a <see cref="LuaString"/>.</summary>
    String,

    /// <summary>A <see cref="LuaTable"/>.</summary>
    Table,

    /// <summary>A <see cref="LuaFunction"/>, written in Lua or in .NET.</summary>
    Function,

    /// <summary>A coroutine, a <see cref="LuaThread"/>.</summary>
    Thread,

    /// <summary>A .NET object held by a <see cref="LuaUserdata"/>.</summary>
    Userdata,
}

/// <summary>Names of <see cref="LuaType"/> as Lua's <c>type</c> function returns them.</summary>
public static class LuaTypeNames
{
    /// <summary>The name Lua gives a type: <c>nil</c>, <c>boolean</c>, <c>number</c>, and so on.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value isn't a defined <see cref="LuaType"/>.</exception>
    public static string Name(this LuaType type) => type switch
    {
        LuaType.Nil => "nil",
        LuaType.Boolean => "boolean",
        LuaType.Number => "number",
        LuaType.String => "string",
        LuaType.Table => "table",
        LuaType.Function => "function",
        LuaType.Thread => "thread",
        LuaType.Userdata => "userdata",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };
}
