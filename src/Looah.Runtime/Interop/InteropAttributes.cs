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

/// <summary>
/// Makes a partial class a <see cref="LuaLibrary"/>: a table with a function for each method marked
/// <see cref="LuaMemberAttribute"/>, static or not. Give an object of it to <see cref="LuaEngine.Open"/>. Constants and
/// readonly fields so marked are values in the table, and an event is two functions.
/// </summary>
/// <remarks>
/// The class can have constructors, for what its methods need. To add what isn't generated, such as class objects, write
/// <c>partial void OnInstall(LuaEngine engine, LuaTable table)</c>.
/// </remarks>
/// <param name="name">The global the table is in. By default, the class's name by the assembly's <see cref="LuaNamingAttribute"/>.</param>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class LuaModuleAttribute(string? name = null) : Attribute
{
    /// <summary>The module's name, or null for the default.</summary>
    public string? Name { get; } = name;

    /// <summary>Puts the functions and values in the globals themselves, and makes no table.</summary>
    public bool Global { get; set; }

    /// <summary>A class whose static methods and constants <see cref="LuaIncludeAttribute"/> adds, such as <c>typeof(MathF)</c>.</summary>
    public Type? Type { get; set; }
}

/// <summary>
/// Lets scripts use a property, field, method, event or constructor. Static members and constructors are on the class object
/// (<see cref="LuaObjectBinding.ClassObject"/>). An event is two methods, which add and remove a function.
/// </summary>
/// <param name="name">
/// The name scripts use. By default, the member's by the assembly's <see cref="LuaNamingAttribute"/>, and <c>new</c> for a
/// constructor. For an event, what follows <c>add_</c> and <c>remove_</c>, written by that policy too.
/// </param>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Method | AttributeTargets.Constructor | AttributeTargets.Event, Inherited = false)]
public sealed class LuaMemberAttribute(string? name = null) : Attribute
{
    /// <summary>The name scripts use, or null for the default.</summary>
    public string? Name { get; } = name;

    /// <summary>
    /// Keeps scripts from assigning to a property or field that has a setter they could use. It is an error on a method or
    /// an event, and in a contract.
    /// </summary>
    public bool ReadOnly { get; set; }

    /// <summary>
    /// Puts a static method of a <see cref="LuaBindingAttribute"/> class on the class object, where it takes only what a
    /// script passes. Without it, the method takes the object first and is one of the object's.
    /// </summary>
    public bool Static { get; set; }
}

/// <summary>
/// Binds a generic method for the types listed. A script names them before the other arguments, by a class object or as a
/// string: <c>entity:get(Health)</c> or <c>entity:get("int")</c>. Give one for each list of types.
/// </summary>
/// <param name="types">A type for each of the method's type parameters.</param>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
public sealed class LuaGenericAttribute(params Type[] types) : Attribute
{
    /// <summary>A type for each of the method's type parameters.</summary>
    public Type[] Types { get; } = types;
}

/// <summary>
/// Generates a static class for an enum, <c>ColorLua</c> for <c>Color</c>, whose <c>CreateTable</c> makes a table of the
/// enum's names and values. <see cref="LuaMemberAttribute"/> gives a value another name, and <see cref="LuaIgnoreAttribute"/>
/// leaves one out.
/// </summary>
[AttributeUsage(AttributeTargets.Enum)]
public sealed class LuaEnumAttribute : Attribute;

/// <summary>
/// Lets scripts use a public member of the class a <see cref="LuaBindingAttribute"/> names: of a method, all overloads.
/// Static ones are on the class object (<see cref="LuaObjectBinding.ClassObject"/>). Or a static one of the class that
/// <see cref="LuaModuleAttribute.Type"/> names.
/// </summary>
/// <param name="member">The member's name in .NET, or <c>new</c> for the constructors.</param>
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

    /// <summary>
    /// The types of a method's parameters, to include that overload and not the others: <c>new[] { typeof(int) }</c>. For one
    /// by reference, the type it refers to.
    /// </summary>
    public Type[]? Parameters { get; set; }

    /// <summary>The types to bind a generic method for, as <see cref="LuaGenericAttribute"/> does. Include it again for others.</summary>
    public Type[]? TypeArguments { get; set; }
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
/// Makes a partial class, struct or record convert to and from a Lua table, by copying. The conversion is the nested struct
/// <c>LuaShape</c>. Public properties and fields that can be read and set are the table's entries, those of base classes
/// too.
/// </summary>
/// <remarks>
/// A member whose key a table lacks keeps the value it has in a new object. One that is <c>required</c>, or a parameter of
/// the constructor without a default, must be there unless it can be null. An abstract class gets no conversion: mark it for
/// the attributes of its members, which the classes derived from it have in their tables.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class LuaTableAttribute : Attribute
{
    /// <summary>What a key no member has does to a conversion.</summary>
    public LuaUnknownKeys UnknownKeys { get; set; }
}

/// <summary>What a key that no member of a <see cref="LuaTableAttribute"/> type has does to a conversion.</summary>
public enum LuaUnknownKeys
{
    /// <summary>Nothing. A member marked <see cref="LuaExtraAttribute"/> gets such entries.</summary>
    Ignore,

    /// <summary>It fails, and names the key: for configuration, where one is a spelling mistake.</summary>
    Refuse,
}

/// <summary>
/// Leaves a public member out of its <see cref="LuaTableAttribute"/> type's table, a value out of a
/// <see cref="LuaEnumAttribute"/>'s, or a member of a <see cref="LuaContractAttribute"/> interface to its body.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Method | AttributeTargets.Event, Inherited = false)]
public sealed class LuaIgnoreAttribute : Attribute;

/// <summary>
/// Marks a member of a <see cref="LuaTableAttribute"/> type, a <see cref="LuaTable"/>, that gets the entries no other member
/// has, or null if there are none. They are written back with the others.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, Inherited = false)]
public sealed class LuaExtraAttribute : Attribute;

/// <summary>
/// Makes a partial struct or class a live view of a Lua table: each of its partial properties reads and writes one entry,
/// converted. Make one with <c>new View(engine, table)</c>. The nested struct <c>LuaView</c> converts between it and the table.
/// </summary>
/// <remarks>
/// Nothing is kept, so a view sees what scripts change. No metamethod runs. Reading an entry that is missing or has another
/// type throws a <see cref="LuaException"/>, unless it is missing and the property can be null. Setting null removes it. A
/// struct costs no allocation; a class allows <c>view.Stats.Agility = 1</c>, which C# refuses if <c>Stats</c> is a struct.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class LuaTableViewAttribute : Attribute;

/// <summary>
/// Generates a class that implements an interface with a Lua table, <c>IPluginLua</c> for <c>IPlugin</c>: a method calls the
/// table's function, and a property reads and writes its entry. A table then converts to the interface, or make one with
/// <c>new IPluginLua(engine, table)</c>.
/// </summary>
/// <remarks>
/// Members have the names that the assembly's <see cref="LuaNamingAttribute"/> gives, or that of a
/// <see cref="LuaMemberAttribute"/>. A member with a body in the interface is optional: the body runs if the table has nil for
/// it. <see cref="LuaIgnoreAttribute"/> leaves one out, so that the body always runs. The function of a method that returns a
/// task runs as a job of a <see cref="LuaScheduler"/>, so that it can wait: give that to
/// <see cref="LuaEngine.RegisterContract{T, TContract}"/>. See <see cref="LuaContract"/>.
/// </remarks>
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class LuaContractAttribute : Attribute
{
    /// <summary>
    /// Whether functions get the table first, as those that a script declares with <c>function plugin:on_load()</c> do. Turn it
    /// off for a table of plain functions.
    /// </summary>
    public bool PassSelf { get; set; } = true;
}

/// <summary>
/// A conversion of <typeparamref name="T"/>, for generated code: one a host wrote, or one of looah's own, which take others
/// as type arguments to convert what is in a collection. It needs no registration and costs no virtual call. A struct is
/// fastest. The methods run no Lua code.
/// </summary>
/// <typeparam name="T">The type converted.</typeparam>
public interface ILuaMarshaler<T>
{
    /// <summary>What a value must be, for messages: "'pos' of Player can't be a string: <i>this</i> was expected".</summary>
    static abstract string Expected { get; }

    /// <summary>The Lua value for <paramref name="value"/>, which isn't null.</summary>
    static abstract LuaValue ToLua(LuaEngine engine, T value);

    /// <summary>Converts a Lua value, or returns false if it has no <typeparamref name="T"/> form.</summary>
    /// <param name="reading">
    /// The conversion this one is part of, which has the engine. Pass it on, and read a table through it: it bounds what a
    /// script's table can cost, and notes where a failure is. To try one marshaler and then another, use
    /// <see cref="LuaReading.Try{T, TMarshaler}"/>.
    /// </param>
    /// <param name="value">The value.</param>
    /// <param name="result">The result.</param>
    static abstract bool TryFromLua(ref LuaReading reading, LuaValue value, [MaybeNullWhen(false)] out T result);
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

/// <summary>
/// Gives scripts a list or dictionary as a live view, through which they read and change the host's own, in place of a copy.
/// Members, parameters and results of type <see cref="IList{T}"/> and <see cref="IDictionary{TKey, TValue}"/> are views
/// without it.
/// </summary>
/// <remarks>
/// For a class or interface that is an <see cref="IList{T}"/> or <see cref="IDictionary{TKey, TValue}"/>. One that is only an
/// <see cref="IReadOnlyList{T}"/> or <see cref="IReadOnlyDictionary{TKey, TValue}"/> gets a view scripts can't change.
/// </remarks>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.ReturnValue)]
public sealed class LuaCollectionViewAttribute : Attribute
{
    /// <summary>
    /// Keeps scripts from changing the collection, but not elements that are views themselves. Its type must be a read-only
    /// interface or have one.
    /// </summary>
    public bool ReadOnly { get; set; }
}

/// <summary>Converts a type with a marshaler wherever the assembly's generated bindings meet it.</summary>
/// <param name="marshaler">A type that implements <see cref="ILuaMarshaler{T}"/>, for one or more types.</param>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class LuaDefaultMarshalerAttribute(Type marshaler) : Attribute
{
    /// <summary>The marshaler.</summary>
    public Type Marshaler { get; } = marshaler;
}
