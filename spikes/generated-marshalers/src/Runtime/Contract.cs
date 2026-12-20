namespace Looah.Spikes.Interop;

// ---------------------------------------------------------------------------
// Declarations (design D3–D5). The generator reads these; at runtime they do nothing.
// ---------------------------------------------------------------------------

/// <summary>What to do with table keys a shape doesn't declare.</summary>
public enum UnknownKeys
{
    /// <summary>Drop them (default).</summary>
    Ignore,

    /// <summary>Fail the conversion.</summary>
    Error,

    /// <summary>Keep them in the member marked <see cref="LuaExtraAttribute"/>.</summary>
    Capture,
}

public enum LuaNaming
{
    AsDeclared,
    CamelCase,
    SnakeCase,
}

/// <summary>A C# class, struct or record that represents a Lua table, converted by copying.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class LuaTableAttribute : Attribute
{
    public UnknownKeys UnknownKeys { get; set; }

    /// <summary>Overrides the assembly's <see cref="LuaNamingPolicyAttribute"/>.</summary>
    public LuaNaming Naming { get; set; } = (LuaNaming)(-1);
}

/// <summary>A partial struct over a Lua table with typed, live (non-copying) properties.</summary>
[AttributeUsage(AttributeTargets.Struct, Inherited = false)]
public sealed class LuaTableViewAttribute : Attribute
{
    public LuaNaming Naming { get; set; } = (LuaNaming)(-1);
}

[AttributeUsage(AttributeTargets.Assembly)]
public sealed class LuaNamingPolicyAttribute(LuaNaming naming) : Attribute
{
    public LuaNaming Naming { get; } = naming;
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.Method)]
public sealed class LuaNameAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

/// <summary>Receives unknown keys when the shape uses <see cref="UnknownKeys.Capture"/>. Must be a <see cref="LuaTable"/>.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
public sealed class LuaExtraAttribute : Attribute;

/// <summary>Marshal this member with a user-written <see cref="ILuaMarshaler{T}"/>.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.ReturnValue)]
public sealed class LuaMarshalAttribute(Type marshaler) : Attribute
{
    public Type Marshaler { get; } = marshaler;
}

/// <summary>Marshal every use of the marshaler's type with it, unless a member overrides.</summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class LuaMarshalerAttribute(Type marshaler) : Attribute
{
    public Type Marshaler { get; } = marshaler;
}

/// <summary>Marshal this enum by name instead of by number.</summary>
[AttributeUsage(AttributeTargets.Enum)]
public sealed class LuaEnumAsNameAttribute : Attribute;

/// <summary>How generated <c>__index</c> finds a member by name (design D5, task 6.3).</summary>
public enum LuaDispatch
{
    /// <summary>A C# <c>switch</c> on the string.</summary>
    Switch,

    /// <summary>A <c>FrozenDictionary&lt;string,int&gt;</c> slot lookup, then a <c>switch</c> on the slot.</summary>
    Frozen,

    /// <summary>Reference comparison against interned key strings (assumes the core interns strings).</summary>
    Interned,
}

/// <summary>A type you own, exposed to Lua as userdata. Only members marked <see cref="LuaMemberAttribute"/> are visible.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class LuaObjectAttribute : Attribute
{
    public LuaDispatch Dispatch { get; set; }

    /// <summary>Cross as the same userdata every time (default). Turn off for value-like objects that are created per crossing.</summary>
    public bool Identity { get; set; } = true;
}

/// <summary>Defines how a type you don't own looks to Lua. Static members take the target as their first parameter.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class LuaViewAttribute(Type target) : Attribute
{
    public Type Target { get; } = target;

    public LuaDispatch Dispatch { get; set; }
}

/// <summary>Exposes a property, field or method to Lua, optionally renamed.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Method | AttributeTargets.Constructor | AttributeTargets.Event)]
public sealed class LuaMemberAttribute(string? name = null) : Attribute
{
    public string? Name { get; } = name;
}

/// <summary>In a <see cref="LuaViewAttribute"/> class: a static getter <c>T Get(Target self)</c> or setter <c>void Set(Target self, T value)</c>.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class LuaPropertyAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

public enum LuaMetamethods
{
    ToString,
    Eq,
    Lt,
    Le,
    Add,
    Sub,
    Mul,
    Div,
    Unm,
    Len,
    Call,
    Concat,
    /// <summary>Runs on the host thread after the object becomes unreachable (type-coverage spike, design D5).</summary>
    Gc,
}

/// <summary>A static method implementing a metamethod.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class LuaMetamethodAttribute(LuaMetamethods metamethod) : Attribute
{
    public LuaMetamethods Metamethod { get; } = metamethod;
}

// ---------------------------------------------------------------------------
// Conversion contracts.
// ---------------------------------------------------------------------------

/// <summary>A table shape's generated (or hand-written) marshaler, through static abstract members (design D3).</summary>
public interface ILuaShape<T>
{
    static abstract LuaValue ToLua(T value);

    static abstract bool TryFromLua(in LuaValue value, out T result, ref MarshalError error);
}

/// <summary>A user-written precise marshaler (design D4). Implement on a struct or static-like class.</summary>
public interface ILuaMarshaler<T>
{
    static abstract LuaValue ToLua(T value);

    static abstract bool TryFromLua(in LuaValue value, out T result, ref MarshalError error);
}

/// <summary>The instance-based alternative to <see cref="ILuaMarshaler{T}"/>, benchmarked against it.</summary>
public interface IInstanceMarshaler<T>
{
    LuaValue ToLua(T value);

    bool TryFromLua(in LuaValue value, out T result, ref MarshalError error);
}

/// <summary>Thrown by live views and by .NET→Lua conversions that would lose information.</summary>
public sealed class LuaMarshalException(string message) : Exception(message);

/// <summary>
/// A conversion failure. Success paths never touch it beyond passing the ref; the
/// key path (<c>items[3].name</c>) is assembled only after a failure, as each
/// enclosing marshaler prepends its segment.
/// </summary>
public struct MarshalError
{
    private List<string>? _path;

    public string? Message { get; private set; }

    public readonly bool HasError => Message is not null;

    public bool Fail(string message)
    {
        Message = message;
        return false;
    }

    public bool Mismatch(string expected, in LuaValue actual) =>
        Fail($"expected {expected}, got {actual.Type.ToString().ToLowerInvariant()}");

    public bool AtKey(string key)
    {
        (_path ??= []).Add("." + key);
        return false;
    }

    public bool AtIndex(int index)
    {
        (_path ??= []).Add($"[{index}]");
        return false;
    }

    public readonly string Path
    {
        get
        {
            if (_path is null) return "";
            var sb = new System.Text.StringBuilder();
            for (var i = _path.Count - 1; i >= 0; i--) sb.Append(_path[i]);
            var s = sb.ToString();
            return s.StartsWith('.') ? s[1..] : s;
        }
    }

    public readonly override string ToString() => _path is null ? Message ?? "" : $"{Path}: {Message}";
}
