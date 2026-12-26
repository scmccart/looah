namespace Looah.Frontend;

/// <summary>
/// Lua 5.1's arithmetic on numbers. The compiler folds constants with these and the runtime computes with them, so a
/// folded constant equals what the operation gives at run time (engine R2).
/// </summary>
internal static class LuaArithmetic
{
    /// <summary><c>a % b</c>, defined as <c>a - floor(a / b) * b</c>.</summary>
    public static double Mod(double a, double b) => a - (Math.Floor(a / b) * b);

    /// <summary><c>a ^ b</c>.</summary>
    public static double Pow(double a, double b) => Math.Pow(a, b);

    // LuaJIT's bit operators (add-luajit-3-syntax D10), on signed 32-bit integers. A shift takes the low five bits of its
    // count, as C#'s operators do.

    // 2^52 + 2^51: added to a double, it leaves the integer nearest to it, ties to even, in the low 32 bits of the sum's
    // representation, for any number of magnitude below 2^51. Lua BitOp defines its conversion this way, so numbers
    // beyond that keep the same rule: the low 32 bits of the sum, which isn't the number modulo 2^32 above 2^53.
    private const double ToInt32Bias = 6755399441055744.0;

    /// <summary>The signed 32-bit integer that a bit operation makes of a number, as Lua BitOp does.</summary>
    public static int ToInt32(double value) => unchecked((int)BitConverter.DoubleToInt64Bits(value + ToInt32Bias));

    /// <summary><c>a &amp; b</c>.</summary>
    public static double BAnd(double a, double b) => ToInt32(a) & ToInt32(b);

    /// <summary><c>a | b</c>.</summary>
    public static double BOr(double a, double b) => ToInt32(a) | ToInt32(b);

    /// <summary><c>a ~ b</c>, exclusive or.</summary>
    public static double BXor(double a, double b) => ToInt32(a) ^ ToInt32(b);

    /// <summary><c>a &lt;&lt; b</c>.</summary>
    public static double Shl(double a, double b) => ToInt32(a) << ToInt32(b);

    /// <summary><c>a &gt;&gt; b</c>, which shifts in zeros. The result is signed too.</summary>
    public static double Shr(double a, double b) => unchecked((int)((uint)ToInt32(a) >> ToInt32(b)));

    /// <summary><c>a ~&gt;&gt; b</c>, which shifts in copies of the sign.</summary>
    public static double Sar(double a, double b) => ToInt32(a) >> ToInt32(b);

    /// <summary><c>~a</c>.</summary>
    public static double BNot(double a) => ~ToInt32(a);
}
