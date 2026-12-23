using System.Runtime.CompilerServices;

namespace Looah;

/// <summary>
/// .NET allocations whose size a script chooses, charged to its engine's memory budget before they are made (engine R4).
/// </summary>
internal static class Charged
{
    /// <summary>A <see cref="LuaUserdata"/>'s size: the runtime's <c>MemoryBudget.UserdataSize</c>, which isn't public.</summary>
    public const int UserdataSize = 40;

    /// <summary>The size of a .NET string of <paramref name="length"/> characters.</summary>
    public static long TextSize(int length) => 24 + (2L * length);

#pragma warning disable RS0030 // the forms the rest of the library must not use: here they are charged (engine R4)
    /// <summary>Adds to a list, charging its array as it doubles.</summary>
    public static void Add<T>(LuaEngine engine, List<T> list, T item)
    {
        if (list.Count == list.Capacity)
        {
            engine.ChargeMemory(24 + (Unsafe.SizeOf<T>() * Math.Max(4L, 2L * list.Capacity)));
        }

        list.Add(item);
    }

    /// <summary>A copy of <paramref name="bytes"/>.</summary>
    public static byte[] ToArray(LuaEngine engine, ReadOnlySpan<byte> bytes)
    {
        engine.ChargeMemory(bytes.Length);
        return bytes.ToArray();
    }
#pragma warning restore RS0030

    /// <summary>
    /// An array of <paramref name="size"/> items that starts with the first <paramref name="used"/> of
    /// <paramref name="old"/>, which a refusal leaves as it was.
    /// </summary>
    public static T[] Grow<T>(LuaEngine engine, T[] old, int used, long size)
    {
        engine.ChargeMemory(size * Unsafe.SizeOf<T>());
        var grown = new T[size];
        old.AsSpan(0, used).CopyTo(grown);
        return grown;
    }

    /// <summary><paramref name="s"/> as a .NET string.</summary>
    public static string ToText(LuaEngine engine, LuaString s)
    {
        ChargeText(engine, s.Length);
        return s.ToString();
    }

    /// <summary>Charges a .NET string of up to <paramref name="length"/> characters.</summary>
    public static void ChargeText(LuaEngine engine, int length) => engine.ChargeMemory(TextSize(length));
}
