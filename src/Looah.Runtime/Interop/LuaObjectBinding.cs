using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Looah;

/// <summary>
/// A binding that <see cref="LuaEngine.Binding{TBinding}"/> can make: how a .NET type looks to one engine's scripts.
/// </summary>
/// <typeparam name="TSelf">The binding itself.</typeparam>
public interface ILuaBinding<TSelf>
    where TSelf : LuaObjectBinding, ILuaBinding<TSelf>
{
    /// <summary>Makes the binding for <paramref name="engine"/>.</summary>
    static abstract TSelf Create(LuaEngine engine);
}

/// <summary>The base of <see cref="LuaObjectBinding{T}"/>: what doesn't depend on the type bound.</summary>
public abstract class LuaObjectBinding
{
    // A property's entry in Members is a number: its id, and two bits.
    private protected const int Readable = 1, Writable = 2, FlagBits = 2;

    private protected readonly IdentityMap? Identities;

    private protected LuaObjectBinding(LuaEngine engine, string typeName, bool identity)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentException.ThrowIfNullOrEmpty(typeName);
        Engine = engine;
        TypeName = typeName;
        Members = engine.CreateTable();
        Metatable = engine.CreateTable();
        Identities = identity ? new IdentityMap() : null;
        Metatable[engine.CreateString("__index")] = new MemberAccessor("__index", CallIndex, this);
        Metatable[engine.CreateString("__newindex")] = new MemberAccessor("__newindex", CallNewIndex, this);
        Metatable[engine.CreateString("__metatable")] = engine.CreateString(typeName);
        if (!identity)
        {
            Metatable[engine.CreateString("__eq")] = engine.CreateFunction("__eq", static (ref c) => c.Return(
                c[0].TryGetUserdata(out var a) && c[1].TryGetUserdata(out var b) && ReferenceEquals(a.Value, b.Value)));
        }
    }

    /// <summary>The engine this binding is for.</summary>
    public LuaEngine Engine { get; }

    /// <summary>The type's name in messages, and what <c>getmetatable</c> gives a script instead of the metatable.</summary>
    public string TypeName { get; }

    /// <summary>What scripts can reach: a method's function, or a property's id and flags.</summary>
    private protected LuaTable Members { get; }

    private protected LuaTable Metatable { get; }

    /// <summary>Makes a method scripts can call as <c>object:name(...)</c>: argument 0 is the object (<c>Self</c>).</summary>
    protected void DefineMethod(string name, LuaHostFunction body) => Define(name, Engine.CreateFunction(name, body));

    /// <summary>Makes a property scripts can use as <c>object.name</c>.</summary>
    /// <param name="name">The name scripts use.</param>
    /// <param name="id">What the binding's <c>GetProperty</c> and <c>SetProperty</c> are given.</param>
    /// <param name="canRead">Whether a script can read it.</param>
    /// <param name="canWrite">Whether a script can assign to it.</param>
    protected void DefineProperty(string name, int id, bool canRead = true, bool canWrite = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(id);
        Define(name, ((long)id << FlagBits) | (canRead ? Readable : 0L) | (canWrite ? Writable : 0L));
    }

    /// <summary>Sets a metamethod other than <c>__index</c>, <c>__newindex</c> and <c>__metatable</c>, such as <c>__tostring</c>.</summary>
    protected void DefineMetamethod(string name, LuaHostFunction body)
    {
        if (name is "__index" or "__newindex" or "__metatable")
        {
            throw new ArgumentException($"The binding defines {name} itself.", nameof(name));
        }

        Metatable[Engine.CreateString(name)] = Engine.CreateFunction(name, body);
    }

    private void Define(string name, LuaValue member)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        LuaValue key = Engine.CreateString(name);
        if (!Members.RawGet(key).IsNil)
        {
            throw new ArgumentException($"{TypeName} already has a member '{name}'.", nameof(name));
        }

        Members.RawSet(key, member);
    }

    /// <summary><c>target[key]</c>, called by the shared index operation.</summary>
    internal abstract LuaValue Index(LuaThread thread, LuaValue target, LuaValue key);

    /// <summary><c>target[key] = value</c>, called by the shared index operation.</summary>
    internal abstract void NewIndex(LuaThread thread, LuaValue target, LuaValue key, LuaValue value);

    // The two as ordinary functions, for a caller that got hold of them (debug.getmetatable).
    private int CallIndex(ref LuaCallContext c) => c.Return(Index(c.RunningThread, c[0], c[1]));

    private int CallNewIndex(ref LuaCallContext c)
    {
        NewIndex(c.RunningThread, c[0], c[1], c[2]);
        return 0;
    }

    // The engine calls this for each of its bindings. Not an ILuaMemoryHolder: the target of the methods' delegates, a
    // binding would be measured once for each of them.
    internal void MeasureMemory(MemoryTrace trace)
    {
        trace.Mark(Metatable);
        trace.Mark(Members);
        Identities?.MeasureMemory(trace);
    }

    // A key in a message. A script chose it, so only a short one is quoted (engine R4).
    internal static string KeyText(LuaValue key) =>
        key.IsNumber ? $"[{key}]"
        : key.IsString && key.StringUnchecked.Length <= 80 ? $"'{key.StringUnchecked}'"
        : $"a {key.TypeName} key";
}

/// <summary>
/// How the .NET class <typeparamref name="T"/> looks to one engine's scripts: which members they reach, and by what
/// names. Generated from <typeparamref name="T"/>'s attributes, or written by hand. Only what is defined can be reached.
/// </summary>
/// <remarks>
/// <para>A derived class defines the members in its constructor and overrides <see cref="GetProperty"/> and
/// <see cref="SetProperty"/>. Get it with <see cref="LuaEngine.Binding{TBinding}"/>.</para>
/// <para>Reading a member that isn't defined gives nil and assigning to one is an error, unless <see cref="GetItem"/> and
/// <see cref="SetItem"/> say otherwise. Scripts can't reach or replace the metatable.</para>
/// <para>The constructor can't ask for another binding that in turn needs this one: the methods can, when called.</para>
/// </remarks>
public abstract class LuaObjectBinding<T> : LuaObjectBinding
    where T : class
{
    private Type? _knownType;

    /// <summary>Makes a binding with no members.</summary>
    /// <param name="engine">The engine it is for.</param>
    /// <param name="typeName">The type's name in messages.</param>
    /// <param name="identity">
    /// Whether an object is one userdata for as long as a script keeps it, so that it can be a table key. If not, each
    /// <see cref="ToLua"/> makes a userdata, equal (<c>==</c>) to the object's others but not the same key.
    /// </param>
    protected LuaObjectBinding(LuaEngine engine, string typeName, bool identity = true)
        : base(engine, typeName, identity)
    {
    }

    /// <summary>The object as a Lua value; nil for null.</summary>
    /// <remarks>Scripts reach what this binding defines, whatever other members the object's own type has.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public LuaValue ToLua(T? value)
    {
        if (value is null)
        {
            return default;
        }

        return new LuaValue(Identities?.Find(value) ?? Wrap(value));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private LuaUserdata Wrap(T value)
    {
        var userdata = Engine.CreateUserdata(value, Metatable);
        Identities?.Reserve(Engine.Memory);
        Identities?.Add(userdata);
        return userdata;
    }

    /// <summary>The object in a userdata, of any binding, if it is a <typeparamref name="T"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryFromLua(LuaValue value, [NotNullWhen(true)] out T? result)
    {
        if (value.TryGetUserdata(out var userdata) && userdata.Value is T found)
        {
            result = found;
            return true;
        }

        result = null;
        return false;
    }

    // The object in a userdata this binding made. One of another binding of the same type is refused: that binding may hide
    // what this one offers, and a script could otherwise take a method from here and call it on the other's object.
    //
    // The type is checked too, since the debug library can give any userdata this metatable. In code shared between types
    // "is T" is a call, so the last type that passed is kept. Unsafe.As is sound as only a type that passed is stored.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryTarget(LuaValue value, [NotNullWhen(true)] out T? result)
    {
        if (value.TryGetUserdata(out var userdata) && ReferenceEquals(userdata.Metatable, Metatable))
        {
            var target = userdata.Value;
            if (target.GetType() == _knownType || IsKnown(target))
            {
                result = Unsafe.As<T>(target);
                return true;
            }
        }

        result = null;
        return false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool IsKnown(object target)
    {
        if (target is not T)
        {
            return false;
        }

        _knownType = target.GetType();
        return true;
    }

    /// <summary>The object a method was called on: argument 0, which must be a userdata of this binding.</summary>
    /// <exception cref="LuaException">"bad argument #1 to 'name' (Player expected, got T)": not called with a colon.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected T Self(ref LuaCallContext c)
    {
        if (!TryTarget(c[0], out var result))
        {
            c.TypeError(0, TypeName);
        }

        return result;
    }

    /// <summary>Argument <paramref name="index"/> (from 0), an object of this type under any binding.</summary>
    /// <exception cref="LuaException">"bad argument #n to 'name' (Player expected, got T)".</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public T Argument(ref LuaCallContext c, int index)
    {
        if (!TryFromLua(c[index], out var result))
        {
            c.TypeError(index, TypeName);
        }

        return result;
    }

    /// <summary>Reads the property defined with <paramref name="id"/>. It can call Lua, but not yield.</summary>
    protected virtual LuaValue GetProperty(T self, int id) => throw NoAccessor(id);

    /// <summary>
    /// Assigns to the property defined with <paramref name="id"/>. <see cref="LuaAssignment.Convert"/> gives the value, or
    /// raises an error that names the property.
    /// </summary>
    protected virtual void SetProperty(T self, int id, LuaAssignment value) => throw NoAccessor(id);

    /// <summary>Reads <c>self[key]</c> for a key that isn't a member's name, as a collection does. Nil unless overridden.</summary>
    protected virtual LuaValue GetItem(T self, LuaValue key) => default;

    /// <summary>Assigns to <c>self[key]</c> for a key that isn't a member's name. An error unless overridden.</summary>
    protected virtual void SetItem(T self, LuaValue key, LuaAssignment value) => value.NoMember();

    private InvalidOperationException NoAccessor(int id) =>
        new($"The binding of {TypeName} defines property {id} but doesn't override its accessor.");

    // No frame is pushed for a property: the accessor runs as part of the instruction, as a table read does, and an error
    // has the position of the running line. Its other exceptions become Lua errors as a host function's do.
    internal sealed override LuaValue Index(LuaThread thread, LuaValue target, LuaValue key)
    {
        var self = Target(thread, target);
        var member = Members.RawGet(key);
        if (member.IsFunction)
        {
            return member;
        }

        var property = member.IsNumber ? (long)member.NumberUnchecked : Readable;
        if ((property & Readable) == 0)
        {
            LuaErrors.Run(thread, $"{KeyText(key)} of {TypeName} can't be read");
        }

        Exception error;
        try
        {
            return member.IsNil ? GetItem(self, key) : GetProperty(self, (int)(property >> FlagBits));
        }
        catch (Exception e) when (Interpreter.IsHostError(thread, e))
        {
            error = e;
        }

        throw Interpreter.HostError(thread, error);
    }

    internal sealed override void NewIndex(LuaThread thread, LuaValue target, LuaValue key, LuaValue value)
    {
        var self = Target(thread, target);
        var member = Members.RawGet(key);
        var property = member.IsNumber ? (long)member.NumberUnchecked : member.IsNil ? Writable : 0;
        if ((property & Writable) == 0)
        {
            LuaErrors.Run(thread, $"{KeyText(key)} of {TypeName} can't be assigned to");
        }

        var assignment = new LuaAssignment(this, thread, key, value);
        Exception error;
        try
        {
            if (member.IsNil)
            {
                SetItem(self, key, assignment);
            }
            else
            {
                SetProperty(self, (int)(property >> FlagBits), assignment);
            }

            return;
        }
        catch (Exception e) when (Interpreter.IsHostError(thread, e))
        {
            error = e;
        }

        throw Interpreter.HostError(thread, error);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private T Target(LuaThread thread, LuaValue target)
    {
        if (!TryTarget(target, out var self))
        {
            LuaErrors.Run(thread, $"{TypeName} expected, got {target.TypeName}");
        }

        return self;
    }
}

/// <summary>A value a script assigns to a property or an item of a bound object.</summary>
public readonly ref struct LuaAssignment
{
    private readonly LuaObjectBinding _binding;
    private readonly LuaThread _thread;
    private readonly LuaValue _key;

    internal LuaAssignment(LuaObjectBinding binding, LuaThread thread, LuaValue key, LuaValue value)
    {
        _binding = binding;
        _thread = thread;
        _key = key;
        Value = value;
    }

    /// <summary>The value as the script gave it.</summary>
    public LuaValue Value { get; }

    /// <summary>The value as <typeparamref name="TValue"/>, converted as <see cref="LuaConvert{T}"/> does.</summary>
    /// <exception cref="LuaException">"'health' of Player can't be a string: a number was expected".</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public TValue Convert<TValue>()
    {
        if (!LuaConvert<TValue>.TryFromLua(_binding.Engine, Value, out var result))
        {
            TypeError(LuaConvert<TValue>.Expected(_binding.Engine));
        }

        return result;
    }

    /// <summary>Raises the error of a value that isn't what is wanted, such as <c>a number from 0 to 1</c>.</summary>
    [DoesNotReturn]
    public void TypeError(string expected) =>
        LuaErrors.Run(_thread, $"{LuaObjectBinding.KeyText(_key)} of {_binding.TypeName} can't be {LuaConversion.Describe(Value)}: {expected} was expected");

    [DoesNotReturn]
    internal void NoMember() => LuaErrors.Run(_thread, $"{_binding.TypeName} has no member {LuaObjectBinding.KeyText(_key)}");
}

/// <summary>Converts a type through its binding, which is made when first needed.</summary>
internal sealed class BindingConverter<T, TBinding> : LuaConverter<T>
    where T : class
    where TBinding : LuaObjectBinding<T>, ILuaBinding<TBinding>
{
    private readonly LuaEngine _engine;

    public BindingConverter(LuaEngine engine) => _engine = engine;

    public override string Expected => "a " + _engine.Binding<TBinding>().TypeName;

    public override LuaValue ToLua(LuaEngine engine, T value) => engine.Binding<TBinding>().ToLua(value);

    public override bool TryFromLua(LuaEngine engine, LuaValue value, [MaybeNullWhen(false)] out T result) =>
        LuaObjectBinding<T>.TryFromLua(value, out result);
}

/// <summary>
/// A binding's <c>__index</c> or <c>__newindex</c>. The shared index operations recognise it and call the binding
/// directly, with no frame and no nested call; as a function it does the same.
/// </summary>
internal sealed class MemberAccessor(string name, LuaHostFunction body, LuaObjectBinding binding) : HostFunction(name, body)
{
    public LuaObjectBinding Binding { get; } = binding;
}
