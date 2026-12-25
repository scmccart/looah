using System.Runtime.CompilerServices;

namespace Looah;

// .NET objects in Lua: userdata and the bindings of host types.
public sealed partial class LuaEngine
{
    // Bindings by LuaBindingSlot<TBinding>.Index. Only AddBinding<TBinding> writes slot Index of TBinding, with a
    // TBinding, so the Unsafe.As in Binding<TBinding> is sound.
    private LuaObjectBinding?[] _bindings = [];

    /// <summary>Wraps a .NET object as a userdata, for a host that does without a binding.</summary>
    /// <param name="value">The object. Scripts can pass it around, and reach only what <paramref name="metatable"/> offers.</param>
    /// <param name="metatable">The userdata's own metatable (§2.8).</param>
    /// <exception cref="LuaException">"not enough memory", only while a script runs.</exception>
    public LuaUserdata CreateUserdata(object value, LuaTable? metatable = null)
    {
        ArgumentNullException.ThrowIfNull(value);
        Memory.Charge(MemoryBudget.UserdataSize);
        return new LuaUserdata(value) { Metatable = metatable };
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
        var binding = TBinding.Create(this);
        if (!ReferenceEquals(binding.Engine, this))
        {
            throw new InvalidOperationException($"{typeof(TBinding).Name}.Create returned a binding for another engine.");
        }

        if (index >= _bindings.Length)
        {
            Array.Resize(ref _bindings, Math.Max(index + 1, _bindings.Length * 2));
        }

        binding.RegisterConversion();
        _bindings[index] = binding;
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
