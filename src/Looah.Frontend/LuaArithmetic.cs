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
}
