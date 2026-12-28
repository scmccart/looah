using System.Runtime.CompilerServices;

namespace Looah;

// .NET objects in Lua: userdata and the bindings of host types.
public sealed partial class LuaEngine
{
    // Bindings by LuaBindingSlot<TBinding>.Index. Only AddBinding<TBinding> writes slot Index of TBinding, with a
    // TBinding, so the Unsafe.As in Binding<TBinding> is sound.
    private LuaObjectBinding?[] _bindings = [];
    private readonly HashSet<int> _bindingsBeingMade = [];

    /// <summary>Wraps a .NET object as a userdata, for a host that does without a binding.</summary>
    /// <param name="value">The object. Scripts can pass it around, and reach only what <paramref name="metatable"/> offers.</param>
    /// <param name="metatable">The userdata's own metatable (§2.8). Its <c>__gc</c>, if it has one now, is called once the
    /// userdata is garbage (<see cref="RunFinalizers()"/>).</param>
    /// <exception cref="LuaException">"not enough memory", only while a script runs.</exception>
    public LuaUserdata CreateUserdata(object value, LuaTable? metatable = null)
    {
        ArgumentNullException.ThrowIfNull(value);
        Memory.Charge(MemoryBudget.UserdataSize);
        return new LuaUserdata(value) { Metatable = metatable };
    }

    // A userdata of a binding, whose metatable's __gc never runs, though a script with the debug library can put one there:
    // the object can cross again while its old userdata waits, and would then have two (D-097).
    internal LuaUserdata CreateBoundUserdata(object value, LuaTable metatable)
    {
        Memory.Charge(MemoryBudget.UserdataSize);
        return new LuaUserdata(value, metatable);
    }

    /// <summary>
    /// Makes <typeparamref name="T"/> convert through <typeparamref name="TBinding"/> in typed calls and
    /// <see cref="LuaConvert{T}"/>. Replaces an earlier registration for the type, as
    /// <see cref="RegisterMarshaler"/> does. The binding is made when first used, so types may refer to each other.
    /// </summary>
    /// <remarks>
    /// A class marked <see cref="LuaObjectAttribute"/> converts without it. It is for a binding written by hand, or generated
    /// for a class the host doesn't own (<see cref="LuaBindingAttribute"/>). It is for values declared as
    /// <typeparamref name="T"/>: an object of a marked class that the host passes as another type has its own binding.
    /// </remarks>
    public void RegisterBinding<T, TBinding>()
        where T : class
        where TBinding : LuaObjectBinding<T>, ILuaBinding<TBinding> =>
        Register(new BindingConverter<T, TBinding>());

    // Keys by LuaBindingSlot<TKeys>.Index, made when first used. The host's types bound how many there are.
    private LuaString[]?[] _tableKeys = [];

    /// <summary>
    /// The keys of a type that converts to a table, as this engine's strings, made the first time. A table a script made has
    /// the same strings, so that looking one up compares references.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ReadOnlySpan<LuaString> TableKeys<TKeys>()
        where TKeys : ILuaTableKeys
    {
        var index = LuaBindingSlot<TKeys>.Index;
        var all = _tableKeys;
        return (uint)index < (uint)all.Length && all[index] is { } keys ? keys : AddTableKeys<TKeys>(index);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private LuaString[] AddTableKeys<TKeys>(int index)
        where TKeys : ILuaTableKeys
    {
        var names = TKeys.Keys;
        var keys = new LuaString[names.Length];
        for (var i = 0; i < keys.Length; i++)
        {
            keys[i] = CreateString(names[i]);
        }

        SetSlot(ref _tableKeys, index, keys);
        return keys;
    }

    /// <summary>This engine's <typeparamref name="TBinding"/>, made the first time.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public TBinding Binding<TBinding>()
        where TBinding : LuaObjectBinding, ILuaBinding<TBinding>
    {
        var index = LuaBindingSlot<TBinding>.Index;
        var bindings = _bindings;
        return (uint)index < (uint)bindings.Length && bindings[index] is { } binding
            ? Unsafe.As<TBinding>(binding)
            : AddBinding<TBinding>(index);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private TBinding AddBinding<TBinding>(int index)
        where TBinding : LuaObjectBinding, ILuaBinding<TBinding>
    {
        // A binding needed to make itself would recurse without end, or be made twice.
        if (!_bindingsBeingMade.Add(index))
        {
            throw new InvalidOperationException($"{typeof(TBinding).Name} is needed to make itself. Use it from its methods, not its constructor.");
        }

        TBinding binding;
        try
        {
            binding = TBinding.Create(this);
        }
        finally
        {
            _bindingsBeingMade.Remove(index);
        }

        if (!ReferenceEquals(binding.Engine, this))
        {
            throw new InvalidOperationException($"{typeof(TBinding).Name}.Create returned a binding for another engine.");
        }

        SetSlot(ref _bindings, index, binding);
        return binding;
    }
}

/// <summary>
/// An index per binding type, into each engine's bindings, bounded by the program's types as
/// <see cref="LuaConverterSlots"/> are (engine R4).
/// </summary>
internal static class LuaBindingSlots
{
    internal static int Count;
}

internal static class LuaBindingSlot<TBinding>
{
    public static readonly int Index = Interlocked.Increment(ref LuaBindingSlots.Count) - 1;
}
