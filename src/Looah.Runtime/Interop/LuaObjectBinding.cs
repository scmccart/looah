using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Looah.Interop;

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

/// <summary>
/// An object that knows which binding shows all of it. Generated for a class marked <see cref="LuaObjectAttribute"/>, so
/// that an object is the same Lua value whether the host declares it as its own class or as a base class.
/// </summary>
public interface ILuaObject
{
    /// <summary>The binding of the object's own class in <paramref name="engine"/>.</summary>
    LuaObjectBinding GetLuaBinding(LuaEngine engine);
}

/// <summary>The base of <see cref="LuaObjectBinding{T}"/>: what doesn't depend on the type bound.</summary>
public abstract class LuaObjectBinding
{
    // A property's entry in Members is a number: its id, and two bits.
    private protected const int Readable = 1, Writable = 2, FlagBits = 2;

    private protected readonly IdentityMap? Identities;
    private readonly LuaString _name;
    private LuaTable? _lastAccepted;
    private LuaClassBinding? _statics;
    private LuaUserdata? _classObject;

    private protected LuaObjectBinding(LuaEngine engine, string typeName, bool identity, LuaObjectBinding? extends)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentException.ThrowIfNullOrEmpty(typeName);
        Engine = engine;
        TypeName = typeName;
        Extends = extends;
        Members = engine.CreateTable();
        Metatable = engine.CreateTable();
        Identities = identity ? new IdentityMap() : null;
        if (extends is not null)
        {
            // Its operators. The same functions, as Lua compares two objects only if they share an __eq (§2.8).
            foreach (var (name, function) in extends.Metatable)
            {
                Metatable[name] = function;
            }
        }

        Metatable[engine.CreateString("__index")] = new MemberAccessor("__index", CallIndex, this);
        Metatable[engine.CreateString("__newindex")] = new MemberAccessor("__newindex", CallNewIndex, this);
        Metatable[engine.CreateString("__metatable")] = _name = engine.CreateString(typeName);
        LuaValue eq = engine.CreateString("__eq");
        if (!identity && Metatable.RawGet(eq).IsNil)
        {
            Metatable[eq] = engine.CreateFunction("__eq", static (ref c) => c.Return(
                c[0].TryGetUserdata(out var a) && c[1].TryGetUserdata(out var b) && ReferenceEquals(a.Value, b.Value)));
        }
    }

    /// <summary>The engine this binding is for.</summary>
    public LuaEngine Engine { get; }

    /// <summary>The type's name in messages, and what <c>getmetatable</c> gives a script instead of the metatable.</summary>
    public string TypeName { get; }

    /// <summary>The binding of a base class, whose members this one offers too, or null.</summary>
    public LuaObjectBinding? Extends { get; }

    /// <summary>
    /// The class itself as a Lua value, to give to scripts as a global, say: its static members, and its constructors as
    /// <c>new</c>. It is the same value each time, and scripts can't change it. Static members of a base class aren't on it.
    /// </summary>
    public LuaValue ClassObject => new(_classObject ??= Engine.CreateBoundUserdata(this, Statics.Metatable));

    // Made when first needed, as most bindings have no static members. Its own is never asked for.
    private LuaClassBinding Statics => _statics ??= new LuaClassBinding(this);

    /// <summary>What scripts can reach, besides the base binding's: a method's function, or a property's id and flags.</summary>
    private protected LuaTable Members { get; }

    private protected LuaTable Metatable { get; }

    /// <summary>What a value must be, for messages.</summary>
    internal string Expected => "a " + TypeName;

    internal abstract Type BoundType { get; }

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

    /// <summary>
    /// Makes a function of the class object, which scripts call as <c>Player.name(...)</c>: argument 0 is the first they pass.
    /// </summary>
    protected void DefineStaticMethod(string name, LuaHostFunction body) => Statics.DefineMethod(name, body);

    /// <summary>Makes a property of the class object, which scripts use as <c>Player.name</c>.</summary>
    /// <param name="name">The name scripts use.</param>
    /// <param name="id">What <see cref="GetStaticProperty"/> and <see cref="SetStaticProperty"/> are given.</param>
    /// <param name="canRead">Whether a script can read it.</param>
    /// <param name="canWrite">Whether a script can assign to it.</param>
    protected void DefineStaticProperty(string name, int id, bool canRead = true, bool canWrite = false) =>
        Statics.DefineProperty(name, id, canRead, canWrite);

    /// <summary>Reads the static property defined with <paramref name="id"/>. It can call Lua, but not yield.</summary>
    protected virtual LuaValue GetStaticProperty(int id) => throw NoAccessor(id);

    /// <summary>Assigns to the static property defined with <paramref name="id"/>.</summary>
    protected virtual void SetStaticProperty(int id, LuaAssignment value) => throw NoAccessor(id);

    // The two for LuaClassBinding. They aren't internal themselves: how to override one would then depend on whether the
    // host's assembly sees looah's internals, which the generator can't know.
    internal LuaValue ReadStatic(int id) => GetStaticProperty(id);

    internal void AssignStatic(int id, LuaAssignment value) => SetStaticProperty(id, value);

    private protected InvalidOperationException NoAccessor(int id) =>
        new($"The binding of {TypeName} defines property {id} but doesn't override its accessor.");

    /// <summary>
    /// Whether argument <paramref name="index"/> (from 0) names this binding's class, for a generic method: its
    /// <see cref="ClassObject"/>, or its name as a string.
    /// </summary>
    public bool IsTypeArgument(ref LuaCallContext c, int index)
    {
        var value = c[index];
        return value.TryGetUserdata(out var userdata)
            ? ReferenceEquals(userdata.Value, this)
            : value.IsString && value.StringUnchecked.Equals(_name);
    }

    /// <summary>Checks that argument <paramref name="index"/> names this binding's class (<see cref="IsTypeArgument"/>).</summary>
    /// <exception cref="LuaException">"bad argument #n to 'name' (type Player expected, got T)".</exception>
    public void TypeArgument(ref LuaCallContext c, int index)
    {
        if (!IsTypeArgument(ref c, index))
        {
            c.ThrowTypeError(index, "type " + TypeName);
        }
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

        // The base binding accepts this one's objects, so a script could always use its member instead (AcceptsMetatable).
        if (InheritedFrom(key, out _) is { } inherited)
        {
            throw new ArgumentException($"{TypeName} already has a member '{name}', from {inherited.TypeName}, which it extends.", nameof(name));
        }

        Members.RawSet(key, member);
    }

    /// <summary><c>target[key]</c>, called by the shared index operation.</summary>
    internal abstract LuaValue Index(LuaThread thread, LuaValue target, LuaValue key);

    /// <summary><c>target[key] = value</c>, called by the shared index operation.</summary>
    internal abstract void NewIndex(LuaThread thread, LuaValue target, LuaValue key, LuaValue value);

    /// <summary>The binding's <c>ToLua</c>, <c>GetItem</c> and <c>SetItem</c>, for an object of a binding that extends it.</summary>
    internal abstract LuaValue ObjectToLua(object value);

    internal abstract LuaValue GetObjectItem(object self, LuaValue key);

    internal abstract void SetObjectItem(object self, LuaValue key, LuaAssignment value);

    internal bool IsOrExtends(LuaObjectBinding other)
    {
        for (var binding = this; binding is not null; binding = binding.Extends)
        {
            if (ReferenceEquals(binding, other))
            {
                return true;
            }
        }

        return false;
    }

    // Whether showing an object under this binding hides members of its own binding that a script could get back: it would
    // pass the object to a binding both extend, which gives it out again under its own.
    private protected bool HidesInVain(LuaObjectBinding own)
    {
        if (Extends is null || IsOrExtends(own))
        {
            return false;
        }

        var root = Extends;
        while (root.Extends is not null)
        {
            root = root.Extends;
        }

        return own.IsOrExtends(root);
    }

    /// <summary>Whether this binding made the userdata, or one that extends it.</summary>
    internal bool Accepts(LuaUserdata userdata) =>
        ReferenceEquals(userdata.Metatable, Metatable) || AcceptsMetatable(userdata.Metatable);

    // Whether a metatable that isn't this binding's belongs to one that extends it. Such a binding hides nothing this one
    // offers, as it can't redefine a member (Define), and nothing the object's own offers (HidesInVain).
    private protected bool AcceptsMetatable(LuaTable? metatable)
    {
        if (metatable is null)
        {
            return false;
        }

        if (ReferenceEquals(metatable, _lastAccepted))
        {
            return true;
        }

        // The debug library can copy an accessor into another table, so the binding must agree that the table is its own.
        if (metatable.RawGet(MetaCache.Names[(int)MetaMethod.Index]).AsObject() is not MemberAccessor { Binding: { } binding }
            || !ReferenceEquals(binding.Metatable, metatable) || !binding.IsOrExtends(this))
        {
            return false;
        }

        _lastAccepted = metatable;
        return true;
    }

    // The binding that offers a member this one doesn't define, and the member, or null.
    private protected LuaObjectBinding? InheritedFrom(LuaValue key, out LuaValue member)
    {
        for (var binding = Extends; binding is not null; binding = binding.Extends)
        {
            member = binding.Members.RawGet(key);
            if (!member.IsNil)
            {
                return binding;
            }
        }

        member = default;
        return null;
    }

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
        _statics?.MeasureMemory(trace);
        if (_classObject is not null)
        {
            trace.Mark(_classObject);
        }
    }

    // Whether a message quotes a key. A script chose it, so only a short one is (engine R4).
    internal static bool IsQuotable(LuaValue key) => key.IsString && key.StringUnchecked.Length <= 80;

    // A key in a message.
    internal static string KeyText(LuaValue key) =>
        key.IsNumber ? $"[{key}]"
        : IsQuotable(key) ? $"'{key.StringUnchecked}'"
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
/// <para>The constructor can't use this binding, nor another whose constructor does: that throws
/// <see cref="InvalidOperationException"/>. The methods can, when called.</para>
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
    /// <param name="extends">
    /// The binding of a base class. This one then offers its members too, and can't redefine them. The base binding accepts
    /// this one's objects, so this one can add to it but not restrict it: that also goes for what <see cref="GetItem"/> and
    /// <see cref="SetItem"/> refuse. Metamethods can be redefined.
    /// </param>
    protected LuaObjectBinding(LuaEngine engine, string typeName, bool identity = true, LuaObjectBinding? extends = null)
        : base(engine, typeName, identity, extends)
    {
        if (extends is not null && (!ReferenceEquals(extends.Engine, engine) || !extends.BoundType.IsAssignableFrom(typeof(T))))
        {
            throw new ArgumentException($"{typeName} can only extend the binding of a base class, for the same engine.", nameof(extends));
        }
    }

    internal sealed override Type BoundType => typeof(T);

    /// <summary>The object as a Lua value; nil for null.</summary>
    /// <remarks>
    /// Scripts reach what this binding defines, whatever other members the object's own type has. An <see cref="ILuaObject"/>
    /// whose own binding extends this one crosses under that one, so that it is one value however the host declares it.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// The object is an <see cref="ILuaObject"/> with another binding, and both bindings extend the same one. A script could
    /// pass the object through that one to get what this one hides. Use a binding that extends none.
    /// </exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public LuaValue ToLua(T? value)
    {
        if (value is null)
        {
            return default;
        }

        return Identities?.Find(value) is { } known ? new LuaValue(known) : Wrap(value);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private LuaValue Wrap(T value)
    {
        if (value is ILuaObject own && own.GetLuaBinding(Engine) is { } binding && !ReferenceEquals(binding, this))
        {
            if (binding.IsOrExtends(this))
            {
                return binding.ObjectToLua(value);
            }

            if (HidesInVain(binding))
            {
                throw new InvalidOperationException(
                    $"{TypeName} can't show an object whose own binding is {binding.TypeName}: both extend the same binding, through which a script would get the other's members.");
            }
        }

        var userdata = Engine.CreateBoundUserdata(value, Metatable);
        Identities?.Reserve(Engine.Memory);
        Identities?.Add(userdata);
        return new LuaValue(userdata);
    }

    // The casts check what an ILuaObject or a binding written by hand claims.
    internal sealed override LuaValue ObjectToLua(object value) => ToLua((T)value);

    internal sealed override LuaValue GetObjectItem(object self, LuaValue key) => GetItem((T)self, key);

    internal sealed override void SetObjectItem(object self, LuaValue key, LuaAssignment value) => SetItem((T)self, key, value);

    /// <summary>The object in a userdata this binding made, or one that extends it.</summary>
    /// <remarks>
    /// A userdata of any other binding is refused, even if its object is a <typeparamref name="T"/>. That binding may hide what
    /// this one offers, and a script could otherwise use this one's methods on its objects, or pass one through a property to
    /// get it back with this one's members. A host that wants the object anyway has <see cref="LuaUserdata.Value"/>.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryFromLua(LuaValue value, [NotNullWhen(true)] out T? result)
    {
        // The type is checked too, since the debug library can give any userdata this metatable. In code shared between types
        // "is T" is a call, so the last type that passed is kept. Unsafe.As is sound as only a type that passed is stored.
        if (value.TryGetUserdata(out var userdata)
            && (ReferenceEquals(userdata.Metatable, Metatable) || AcceptsMetatable(userdata.Metatable)))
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

    /// <summary>The object a method was called on: argument 0.</summary>
    /// <exception cref="LuaException">"bad argument #1 to 'name' (Player expected, got T)": not called with a colon.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected T Self(ref LuaCallContext c) => Checked(ref c, 0);

    /// <summary>
    /// Argument <paramref name="index"/> (from 0), an object of this binding (<see cref="TryFromLua"/>). It counts against the
    /// memory limit, if a little, for as long as it lives.
    /// </summary>
    /// <exception cref="LuaException">"bad argument #n to 'name' (Player expected, got T)".</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public T Argument(ref LuaCallContext c, int index)
    {
        var result = Checked(ref c, index);
        Engine.KeepBound(result);
        return result;
    }

    /// <summary>The same, or false if the argument is no object of this binding: to choose an overload.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryArgument(ref LuaCallContext c, int index, [NotNullWhen(true)] out T? result)
    {
        if (!TryFromLua(c[index], out result))
        {
            return false;
        }

        Engine.KeepBound(result);
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private T Checked(ref LuaCallContext c, int index)
    {
        if (!TryFromLua(c[index], out var result))
        {
            c.ThrowTypeError(index, TypeName);
        }

        return result;
    }

    /// <summary>A value a script assigns, an object of this binding (<see cref="TryFromLua"/>).</summary>
    /// <exception cref="LuaException">"'friend' of Player can't be a string: a Player was expected".</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public T Assigned(LuaAssignment value)
    {
        if (!TryFromLua(value.Value, out var result))
        {
            value.ThrowTypeError(Expected);
        }

        Engine.KeepBound(result);
        return result;
    }

    /// <summary>Reads the property defined with <paramref name="id"/>. It can call Lua, but not yield.</summary>
    protected virtual LuaValue GetProperty(T self, int id) => throw NoAccessor(id);

    /// <summary>
    /// Assigns to the property defined with <paramref name="id"/>. <see cref="LuaAssignment.Convert{TValue}()"/> gives the
    /// value, or raises an error that names the property.
    /// </summary>
    protected virtual void SetProperty(T self, int id, LuaAssignment value) => throw NoAccessor(id);

    /// <summary>
    /// Reads <c>self[key]</c> for a key that isn't a member's name, as a collection does. Unless overridden, what the base
    /// binding gives, or nil.
    /// </summary>
    protected virtual LuaValue GetItem(T self, LuaValue key) => Extends is null ? default : Extends.GetObjectItem(self, key);

    /// <summary>
    /// Assigns to <c>self[key]</c> for a key that isn't a member's name. Unless overridden, as the base binding does, or an
    /// error.
    /// </summary>
    protected virtual void SetItem(T self, LuaValue key, LuaAssignment value)
    {
        if (Extends is null)
        {
            value.NoMember();
        }

        Extends.SetObjectItem(self, key, value);
    }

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

        if (member.IsNil && Extends is not null && InheritedFrom(key, out var offered) is { } inherited)
        {
            return offered.IsFunction ? offered : inherited.Index(thread, target, key);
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
        if (member.IsNil && Extends is not null && InheritedFrom(key, out _) is { } inherited)
        {
            inherited.NewIndex(thread, target, key, value);
            return;
        }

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
        if (!TryFromLua(target, out var self))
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
            Fail(LuaConvert<TValue>.Explain(_binding.Engine, Value), LuaConvert<TValue>.Expected(_binding.Engine));
        }

        _binding.Engine.KeepConverted(Value, result);
        return result;
    }

    /// <summary>The value converted by a marshaler, for generated code. An error in a table names the place in it.</summary>
    /// <exception cref="LuaException">"'spawn.items[3]' of Level can't be a string: a number was expected".</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public TValue Convert<TValue, TMarshaler>()
        where TMarshaler : ILuaMarshaler<TValue> => Convert<TValue, TMarshaler>(notes: false, out _);

    /// <summary>The same, with what the conversion made if <paramref name="notes"/> is true.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal TValue Convert<TValue, TMarshaler>(bool notes, out Made made)
        where TMarshaler : ILuaMarshaler<TValue>
    {
        var reading = new LuaReading(_binding.Engine);
        if (notes)
        {
            reading.BeginMade(holds: !ViewElement<TValue>.IsLua);
        }

        if (!TMarshaler.TryFromLua(ref reading, Value, out var result))
        {
            Fail(reading.Failure, TMarshaler.Expected);
        }

        reading.KeepResult(result);
        made = notes ? reading.EndMade(default, apart: false) : default;
        return result;
    }

    /// <summary>Raises the error of an assignment that is refused whatever the value.</summary>
    [DoesNotReturn]
    internal void Refuse(string reason) =>
        LuaErrors.Run(_thread, $"{LuaObjectBinding.KeyText(_key)} of {_binding.TypeName} can't be assigned: {reason}");

    [DoesNotReturn, MethodImpl(MethodImplOptions.NoInlining)]
    private void Fail(ReadingFailure? failure, string expected)
    {
        if (failure is null or { IsInside: false })
        {
            ThrowTypeError(failure?.Expected ?? expected);
        }

        var key = LuaObjectBinding.IsQuotable(_key) ?_key.StringUnchecked.ToString() : LuaObjectBinding.KeyText(_key);
        LuaErrors.Run(_thread, failure.Reason is null
            ? $"'{failure.PathFrom(key)}' of {_binding.TypeName} can't be {LuaConversion.Describe(failure.Value)}: {failure.Expected} was expected"
            : $"{LuaObjectBinding.KeyText(_key)} of {_binding.TypeName} can't be assigned: {failure.Describe(failure.Path.Count > 0 ? key : "")}");
    }

    /// <summary>Throws the error of a value that isn't what is wanted, such as <c>a number from 0 to 1</c>.</summary>
    [DoesNotReturn]
    public void ThrowTypeError(string expected) =>
        LuaErrors.Run(_thread, $"{LuaObjectBinding.KeyText(_key)} of {_binding.TypeName} can't be {LuaConversion.Describe(Value)}: {expected} was expected");

    [DoesNotReturn]
    internal void NoMember() => LuaErrors.Run(_thread, $"{_binding.TypeName} has no member {LuaObjectBinding.KeyText(_key)}");
}

/// <summary>Converts a type through its binding, which is made when first needed.</summary>
internal sealed class BindingConverter<T, TBinding> : LuaConverter<T>
    where T : class
    where TBinding : LuaObjectBinding<T>, ILuaBinding<TBinding>
{
    public override string Expected(LuaEngine engine) => engine.Binding<TBinding>().Expected;

    public override LuaValue ToLua(LuaEngine engine, T value) => engine.Binding<TBinding>().ToLua(value);

    public override bool TryFromLua(LuaEngine engine, LuaValue value, [MaybeNullWhen(false)] out T result) =>
        engine.Binding<TBinding>().TryFromLua(value, out result);
}

/// <summary>
/// Converts a class whose objects know their binding (<see cref="ILuaObject"/>) and that wasn't registered. The type alone
/// doesn't say which binding is its own, but each object does.
/// </summary>
internal sealed class OwnBindingConverter<T> : LuaConverter<T>
{
    public override string Expected(LuaEngine engine) => "a " + typeof(T).Name;

    public override LuaValue ToLua(LuaEngine engine, T value) => ((ILuaObject)value!).GetLuaBinding(engine).ObjectToLua(value);

    // As a registered binding does, refuses an object that another binding shows, which may hide members of this one.
    public override bool TryFromLua(LuaEngine engine, LuaValue value, [MaybeNullWhen(false)] out T result)
    {
        if (value.TryGetUserdata(out var userdata)
            && userdata.Value is T target and ILuaObject own
            && own.GetLuaBinding(engine).Accepts(userdata))
        {
            result = target;
            return true;
        }

        result = default;
        return false;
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
