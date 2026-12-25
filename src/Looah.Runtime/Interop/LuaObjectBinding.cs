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
    private protected string? ExpectedText;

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

    /// <summary>Makes the bound type convert in typed calls, unless the host has registered a conversion for it.</summary>
    internal abstract void RegisterConversion();

    // The engine calls this for each of its bindings. Not an ILuaMemoryHolder: the target of the methods' delegates, a
    // binding would be measured once for each of them.
    internal void MeasureMemory(MemoryTrace trace)
    {
        trace.Mark(Metatable);
        trace.Mark(Members);
        Identities?.MeasureMemory(trace);
    }

    // A key in a message. A script chose it, so only a short one is quoted (engine R4).
    private protected static string KeyText(LuaValue key) => key.IsString && key.StringUnchecked.Length <= 80
        ? $"'{key.StringUnchecked}'"
        : $"a {key.TypeName} key";
}

/// <summary>
/// How the .NET class <typeparamref name="T"/> looks to one engine's scripts: which members they reach, and by what
/// names. Generated from <typeparamref name="T"/>'s attributes, or written by hand. Only what is defined can be reached.
/// </summary>
/// <remarks>
/// <para>A derived class defines the members in its constructor and overrides <see cref="GetProperty"/> and
/// <see cref="SetProperty"/>. Get it with <see cref="LuaEngine.Binding{TBinding}"/>.</para>
/// <para>Reading a member that isn't defined gives nil; assigning to one is an error. Scripts can't reach or replace the
/// metatable.</para>
/// <para>Making the first binding of <typeparamref name="T"/> also lets typed calls take and return it
/// (<see cref="LuaConvert{T}"/>), unless the host has registered a conversion of its own.</para>
/// </remarks>
public abstract class LuaObjectBinding<T> : LuaObjectBinding
    where T : class
{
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
        Engine.Memory.Charge(MemoryBudget.UserdataSize);
        Identities?.Reserve(Engine.Memory);
        var userdata = new LuaUserdata(value) { Metatable = Metatable };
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

    /// <summary>The object a method was called on: argument 0.</summary>
    /// <exception cref="LuaException">"bad argument #1 to 'name' (Player expected, got T)": not called with a colon.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected T Self(ref LuaCallContext c) => Argument(ref c, 0);

    /// <summary>Argument <paramref name="index"/> (from 0), an object of this type.</summary>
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
    /// Assigns to the property defined with <paramref name="id"/>, once <paramref name="value"/> has converted
    /// (<see cref="TryConvert"/>). Returns false, having changed nothing, if it doesn't.
    /// </summary>
    protected virtual bool SetProperty(T self, int id, LuaValue value) => throw NoAccessor(id);

    private InvalidOperationException NoAccessor(int id) =>
        new($"The binding of {TypeName} defines property {id} but doesn't override its accessor.");

    /// <summary>
    /// Converts a value for <see cref="SetProperty"/>, as <see cref="LuaConvert{T}"/> does; false if it can't be, which
    /// <c>SetProperty</c> then returns.
    /// </summary>
    protected bool TryConvert<TValue>(LuaValue value, [MaybeNullWhen(false)] out TValue result) =>
        LuaConvert<TValue>.TryFromLua(Engine, value, out result) || Expected(LuaConvert<TValue>.Expected(Engine));

    /// <summary>
    /// Records what <see cref="SetProperty"/> wanted, for the message, such as <c>a Player</c>. Returns false, for
    /// <c>SetProperty</c> to return.
    /// </summary>
    protected bool Expected(string what)
    {
        ExpectedText = what;
        return false;
    }

    internal sealed override void RegisterConversion()
    {
        if (Engine.Converter<T>() is null)
        {
            Engine.RegisterConversion(new Converter(this));
        }
    }

    // No frame is pushed for a property: the accessor runs as part of the instruction, as a table read does, and an error
    // has the position of the running line. Its other exceptions become Lua errors as a host function's do.
    internal sealed override LuaValue Index(LuaThread thread, LuaValue target, LuaValue key)
    {
        if (!TryFromLua(target, out var self))
        {
            LuaErrors.Run(thread, $"{TypeName} expected, got {target.TypeName}");
        }

        var member = Members.RawGet(key);
        if (!member.IsNumber)
        {
            return member;   // a method, or nil
        }

        var property = (long)member.NumberUnchecked;
        if ((property & Readable) == 0)
        {
            LuaErrors.Run(thread, $"{KeyText(key)} of {TypeName} can't be read");
        }

        Exception error;
        try
        {
            return GetProperty(self, (int)(property >> FlagBits));
        }
        catch (Exception e) when (e is not LuaException && Interpreter.IsHostError(thread, e))
        {
            error = e;
        }

        throw Interpreter.HostError(thread, error);
    }

    internal sealed override void NewIndex(LuaThread thread, LuaValue target, LuaValue key, LuaValue value)
    {
        if (!TryFromLua(target, out var self))
        {
            LuaErrors.Run(thread, $"{TypeName} expected, got {target.TypeName}");
        }

        var member = Members.RawGet(key);
        var property = member.IsNumber ? (long)member.NumberUnchecked : 0;
        if ((property & Writable) == 0)
        {
            LuaErrors.Run(thread, member.IsNil
                ? $"{TypeName} has no member {KeyText(key)}"
                : $"{KeyText(key)} of {TypeName} can't be assigned to");
        }

        var converted = false;
        Exception? error = null;
        try
        {
            converted = SetProperty(self, (int)(property >> FlagBits), value);
        }
        catch (Exception e) when (e is not LuaException && Interpreter.IsHostError(thread, e))
        {
            error = e;
        }

        if (error is not null)
        {
            throw Interpreter.HostError(thread, error);
        }

        if (!converted)
        {
            LuaErrors.Run(thread, $"{KeyText(key)} of {TypeName} can't be {LuaConversion.Describe(value)}: "
                + $"{ExpectedText ?? "another type"} was expected");
        }
    }
    private sealed class Converter(LuaObjectBinding<T> binding) : LuaConverter<T>
    {
        public override string Expected => "a " + binding.TypeName;

        public override LuaValue ToLua(LuaEngine engine, T value) => binding.ToLua(value);

        public override bool TryFromLua(LuaEngine engine, LuaValue value, [MaybeNullWhen(false)] out T result) =>
            LuaObjectBinding<T>.TryFromLua(value, out result);
    }
}

/// <summary>
/// A binding's <c>__index</c> or <c>__newindex</c>. The shared index operations recognise it and call the binding
/// directly, with no frame and no nested call; as a function it does the same.
/// </summary>
internal sealed class MemberAccessor(string name, LuaHostFunction body, LuaObjectBinding binding) : HostFunction(name, body)
{
    public LuaObjectBinding Binding { get; } = binding;
}
