using System.Runtime.CompilerServices;

namespace Looah;

/// <summary>
/// .NET allocations whose size a script chooses, charged to its engine's memory budget before they are made (engine R4).
/// </summary>
internal static class Charged
{
    /// <summary>Adds to a list, charging its array as it doubles.</summary>
    public static void Add<T>(LuaEngine engine, List<T> list, T item)
    {
        if (list.Count == list.Capacity)
        {
            engine.ChargeMemory(24 + (Unsafe.SizeOf<T>() * Math.Max(4L, 2L * list.Capacity)));
        }

        list.Add(item);
    }

    /// <summary><paramref name="s"/> as a .NET string.</summary>
    public static string ToText(LuaEngine engine, LuaString s)
    {
        ChargeText(engine, s.Length);
        return s.ToString();
    }

    /// <summary>Charges a .NET string of up to <paramref name="length"/> characters.</summary>
    public static void ChargeText(LuaEngine engine, int length) => engine.ChargeMemory(24 + (2L * length));
}
