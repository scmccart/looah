using Looah.Frontend;

namespace Looah;

/// <summary>What Lua's bit operators and LuaJIT's <c>bit</c> library do to a number before they work on it.</summary>
public static class LuaBits
{
    /// <summary>
    /// The signed 32-bit integer nearest to <paramref name="value"/>, ties to even, modulo 2^32. Above 2^51 in magnitude it is
    /// what Lua BitOp gives, which isn't always that; for NaN and the infinities it is 0.
    /// </summary>
    public static int ToInt32(double value) => LuaArithmetic.ToInt32(value);
}
