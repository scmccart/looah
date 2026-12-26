using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Looah;

/// <summary>
/// Compares a dictionary's keys as .NET does, but hashes numbers, enums and Lua's own values in a way a script can't predict (D-082). .NET's
/// own hash of them is their value or its halves combined, so a script could choose keys that all collide, and filling the
/// dictionary would take time in proportion to the square of their number.
/// </summary>
/// <remarks>Its order isn't seen: a dictionary only added to has its entries in the order they were added.</remarks>
internal sealed class KeyedComparer<T> : IEqualityComparer<T>
{
    private static readonly KeyedComparer<T> Instance = new();

    private KeyedComparer()
    {
    }

    /// <summary>
    /// The comparer for a dictionary of any number of keys a script chose. Null, for .NET's, if there are at most 65,536 of
    /// the type, for a string, whose hash .NET keys when it must, and for a type of the host's.
    /// </summary>
    public static IEqualityComparer<T>? Any =>
        Unsafe.SizeOf<T>() > 2
        && (typeof(T).IsPrimitive || typeof(T).IsEnum || typeof(T) == typeof(decimal) || typeof(T) == typeof(LuaValue) || typeof(T) == typeof(LuaString))
            ? Instance
            : null;

    /// <summary>As <see cref="Any"/>, for a dictionary that only ever has <paramref name="count"/> keys. Null if they are few.</summary>
    public static IEqualityComparer<T>? For(int count) => count > KeyedHash.MaxChain ? Any : null;

    public bool Equals(T? x, T? y) => EqualityComparer<T>.Default.Equals(x, y);

    public int GetHashCode(T key)
    {
        // Their own hash is the tables' fixed one.
        if (typeof(T) == typeof(LuaValue))
        {
            return KeyedHash.Of(Unsafe.As<T, LuaValue>(ref key));
        }

        if (typeof(T) == typeof(LuaString))
        {
            return Unsafe.As<T, LuaString>(ref key).GetKeyedHash();
        }

        // Equal keys must hash alike: 0 and -0 and every NaN, as LuaValue sees to, and 1.0m and 1.00m.
        if (typeof(T) == typeof(double) || typeof(T) == typeof(float))
        {
            return KeyedHash.Of(new LuaValue(typeof(T) == typeof(double) ? Unsafe.As<T, double>(ref key) : Unsafe.As<T, float>(ref key)));
        }

        if (typeof(T) == typeof(decimal))
        {
            // Dividing by a 1 with every digit drops the zeros at the end.
            var value = Unsafe.As<T, decimal>(ref key);
            value = value == 0 ? 0 : value / 1.0000000000000000000000000000m;
            return KeyedHash.Of(MemoryMarshal.AsBytes(new ReadOnlySpan<decimal>(in value)));
        }

        // Sound as T is a primitive or an enum here (For): plain bits, all of which are its value.
        return KeyedHash.Of(MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<T, byte>(ref key), Unsafe.SizeOf<T>()));
    }
}
