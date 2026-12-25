using System.Diagnostics.CodeAnalysis;

namespace Looah;

/// <summary>
/// Generates a binding for a partial class, as its nested class <c>LuaBinding</c>. Scripts reach the members marked
/// <see cref="LuaMemberAttribute"/>, and those of the nearest base class marked with this attribute.
/// </summary>
/// <param name="name">The type's name in messages and to <c>getmetatable</c>. By default, the class's name.</param>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class LuaObjectAttribute(string? name = null) : Attribute
{
    /// <summary>The type's name, or null for the class's.</summary>
    public string? Name { get; } = name;

    /// <summary>
    /// Whether an object is one userdata for as long as a script keeps it, so that it can be a table key. Turn it off for
    /// objects that are mostly passed once.
    /// </summary>
    public bool Identity { get; set; } = true;
}

/// <summary>
/// Makes a partial class the binding of a class the host doesn't own. <see cref="LuaIncludeAttribute"/> picks that class's
/// members. Static methods marked <see cref="LuaMemberAttribute"/> or <see cref="LuaPropertyAttribute"/>, which take the
/// object first, add others.
/// </summary>
/// <param name="type">The class to bind.</param>
/// <param name="name">The type's name in messages and to <c>getmetatable</c>. By default, the bound class's name.</param>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class LuaBindingAttribute(Type type, string? name = null) : Attribute
{
    /// <summary>The class to bind.</summary>
    public Type Type { get; } = type;

    /// <summary>The type's name, or null for the bound class's.</summary>
    public string? Name { get; } = name;

    /// <summary>
    /// The binding of a base class: a class marked with this attribute. This binding then offers its members too, and it
    /// accepts this one's objects.
    /// </summary>
    public Type? Extends { get; set; }

    /// <inheritdoc cref="LuaObjectAttribute.Identity"/>
    public bool Identity { get; set; } = true;
}

/// <summary>Lets scripts use a property, field or method.</summary>
/// <param name="name">The name scripts use. By default, the member's by the assembly's <see cref="LuaNamingAttribute"/>.</param>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Method, Inherited = false)]
public sealed class LuaMemberAttribute(string? name = null) : Attribute
{
    /// <summary>The name scripts use, or null for the default.</summary>
    public string? Name { get; } = name;

    /// <summary>Keeps scripts from assigning to a property or field that has a setter they could use.</summary>
    public bool ReadOnly { get; set; }
}

/// <summary>Lets scripts use a public member of the class a <see cref="LuaBindingAttribute"/> names.</summary>
/// <param name="member">The member's name in .NET.</param>
/// <param name="name">The name scripts use. By default, the member's by the assembly's <see cref="LuaNamingAttribute"/>.</param>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class LuaIncludeAttribute(string member, string? name = null) : Attribute
{
    /// <summary>The member's name in .NET.</summary>
    public string Member { get; } = member;

    /// <summary>The name scripts use, or null for the default.</summary>
    public string? Name { get; } = name;

    /// <inheritdoc cref="LuaMemberAttribute.ReadOnly"/>
    public bool ReadOnly { get; set; }
}

/// <summary>
/// Makes a static method of a <see cref="LuaBindingAttribute"/> class a property's getter, <c>T Get(TObject self)</c>, or its
/// setter, <c>void Set(TObject self, T value)</c>. A property that has both uses one name for them.
/// </summary>
/// <param name="name">The name scripts use.</param>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class LuaPropertyAttribute(string name) : Attribute
{
    /// <summary>The name scripts use.</summary>
    public string Name { get; } = name;
}

/// <summary>Makes a static method an operator for scripts, or what <c>tostring</c>, <c>#</c> or a call of the object does.</summary>
/// <param name="metamethod">What the method defines.</param>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class LuaMetamethodAttribute(LuaMetamethod metamethod) : Attribute
{
    /// <summary>What the method defines.</summary>
    public LuaMetamethod Metamethod { get; } = metamethod;
}

/// <summary>The events (§2.8) a <see cref="LuaMetamethodAttribute"/> can define.</summary>
public enum LuaMetamethod
{
    /// <summary><c>tostring(a)</c>, which <c>print</c> uses.</summary>
    ToString,

    /// <summary><c>a == b</c>, for two objects that aren't the same one.</summary>
    Eq,

    /// <summary><c>a &lt; b</c>.</summary>
    Lt,

    /// <summary><c>a &lt;= b</c>.</summary>
    Le,

    /// <summary><c>a + b</c>. One operand may be of another type, here and in the other operators.</summary>
    Add,

    /// <summary><c>a - b</c>.</summary>
    Sub,

    /// <summary><c>a * b</c>.</summary>
    Mul,

    /// <summary><c>a / b</c>.</summary>
    Div,

    /// <summary><c>a % b</c>.</summary>
    Mod,

    /// <summary><c>a ^ b</c>.</summary>
    Pow,

    /// <summary><c>-a</c>.</summary>
    Unm,

    /// <summary><c>a .. b</c>.</summary>
    Concat,

    /// <summary><c>#a</c>.</summary>
    Len,

    /// <summary><c>a(...)</c>.</summary>
    Call,
}

/// <summary>How generated bindings name members that don't give a name.</summary>
public enum LuaNaming
{
    /// <summary><c>MaxHealth</c> is <c>max_health</c>, and <c>HTTPServer</c> is <c>http_server</c>.</summary>
    SnakeCase,

    /// <summary><c>MaxHealth</c> is <c>maxHealth</c>, and <c>HTTPServer</c> is <c>httpServer</c>.</summary>
    CamelCase,

    /// <summary>Names are as in .NET.</summary>
    AsDeclared,
}

/// <summary>Chooses how the assembly's generated bindings name members. The default is <see cref="LuaNaming.SnakeCase"/>.</summary>
/// <param name="naming">The policy.</param>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class LuaNamingAttribute(LuaNaming naming) : Attribute
{
    /// <summary>The policy.</summary>
    public LuaNaming Naming { get; } = naming;
}

/// <summary>
/// A host's own conversion of <typeparamref name="T"/>, for generated bindings. They call the methods directly, so it needs
/// no registration and costs no virtual call.
/// </summary>
/// <typeparam name="T">The type converted.</typeparam>
public interface ILuaMarshaler<T>
{
    /// <summary>What a value must be, for messages: "'pos' of Player can't be a string: <i>this</i> was expected".</summary>
    static abstract string Expected { get; }

    /// <summary>The Lua value for <paramref name="value"/>.</summary>
    static abstract LuaValue ToLua(LuaEngine engine, T value);

    /// <summary>Converts a Lua value, or returns false if it has no <typeparamref name="T"/> form.</summary>
    static abstract bool TryFromLua(LuaEngine engine, LuaValue value, [MaybeNullWhen(false)] out T result);
}

/// <summary>Converts a member, parameter or result with a marshaler, or through a binding other than the type's own.</summary>
/// <param name="marshaler">
/// A type that implements <see cref="ILuaMarshaler{T}"/> for the type converted, or a class marked
/// <see cref="LuaBindingAttribute"/> for it.
/// </param>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.ReturnValue)]
public sealed class LuaMarshalAttribute(Type marshaler) : Attribute
{
    /// <summary>The marshaler.</summary>
    public Type Marshaler { get; } = marshaler;
}

/// <summary>Converts a type with a marshaler wherever the assembly's generated bindings meet it.</summary>
/// <param name="marshaler">A type that implements <see cref="ILuaMarshaler{T}"/>, for one or more types.</param>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class LuaMarshalerAttribute(Type marshaler) : Attribute
{
    /// <summary>The marshaler.</summary>
    public Type Marshaler { get; } = marshaler;
}
