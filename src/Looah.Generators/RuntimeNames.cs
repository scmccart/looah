namespace Looah.Generators;

/// <summary>
/// Every name of the runtime that the generator reads or writes (pure-core R8). It has no reference to the runtime, so
/// tests that compile and run the output check them.
/// </summary>
internal static class RuntimeNames
{
    // Attributes and types, by metadata name.
    public const string Namespace = "Looah";
    public const string ObjectAttribute = "Looah.LuaObjectAttribute";
    public const string BindingAttribute = "Looah.LuaBindingAttribute";
    public const string MemberAttribute = "Looah.LuaMemberAttribute";
    public const string IncludeAttribute = "Looah.LuaIncludeAttribute";
    public const string PropertyAttribute = "Looah.LuaPropertyAttribute";
    public const string MetamethodAttribute = "Looah.LuaMetamethodAttribute";
    public const string MarshalAttribute = "Looah.LuaMarshalAttribute";
    public const string MarshalerAttribute = "Looah.LuaMarshalerAttribute";
    public const string NamingAttribute = "Looah.LuaNamingAttribute";
    public const string MarshalerInterface = "ILuaMarshaler";
    public const string CallContextType = "LuaCallContext";

    // Named arguments of the attributes.
    public const string Identity = "Identity";
    public const string Extends = "Extends";
    public const string ReadOnly = "ReadOnly";

    /// <summary>The nested class generated for a class the host owns.</summary>
    public const string NestedBinding = "LuaBinding";

    // Types in the output.
    public const string Engine = "global::Looah.LuaEngine";
    public const string Value = "global::Looah.LuaValue";
    public const string Convert = "global::Looah.LuaConvert";
    public const string CallContext = "global::Looah.LuaCallContext";
    public const string Assignment = "global::Looah.LuaAssignment";
    public const string ObjectBinding = "global::Looah.LuaObjectBinding";
    public const string BindingInterface = "global::Looah.ILuaBinding";
    public const string ObjectInterface = "global::Looah.ILuaObject";

    /// <summary>The runtime's own types that <c>LuaConvert</c> converts.</summary>
    public static bool IsConvertible(string typeName) => typeName is
        "LuaValue" or "LuaString" or "LuaTable" or "LuaFunction" or "LuaThread" or "LuaUserdata" or "LuaObject";

    /// <summary>What a <c>LuaMetamethod</c> defines, by its value: the event, and how many parameters its method takes.</summary>
    public static Metamethod? MetamethodOf(int value) => value switch
    {
        0 => new("__tostring", 1, "string"),
        1 => new("__eq", 2, "bool"),
        2 => new("__lt", 2, "bool"),
        3 => new("__le", 2, "bool"),
        4 => new("__add", 2),
        5 => new("__sub", 2),
        6 => new("__mul", 2),
        7 => new("__div", 2),
        8 => new("__mod", 2),
        9 => new("__pow", 2),
        10 => new("__unm", 1),
        11 => new("__concat", 2),
        12 => new("__len", 1),
        13 => new("__call", null),
        _ => null,
    };

    /// <param name="Event">The metatable's key.</param>
    /// <param name="Parameters">How many parameters the method takes, or null for one or more.</param>
    /// <param name="Result">The type it must return, or null for any.</param>
    public sealed record Metamethod(string Event, int? Parameters, string? Result = null);
}
