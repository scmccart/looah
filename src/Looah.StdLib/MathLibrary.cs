namespace Looah;

/// <summary>
/// Lua 5.1's <c>math</c> table (§5.6), with 5.1.5's <c>math.mod</c>. <c>random</c> and <c>randomseed</c> draw from
/// the engine's generator, <c>LuaEngine.Random</c>, so a seed fixes every draw (add-table-and-math-libraries D5).
/// Results and messages are PUC-Rio 5.1.5's on glibc; the functions are <c>System.Math</c>'s (D6).
/// </summary>
/// <remarks>Every function is a static lambda over its arguments and the engine, so a warm call allocates nothing (D8).</remarks>
internal sealed class MathLibrary : LuaLibrary
{
    // lmathlib's RADIANS_PER_DEGREE, PI/180.0, with PI as the C double nearest to pi, which Math.PI is.
    private const double RadiansPerDegree = Math.PI / 180.0;

    public override string Name => "math";

    public override void Install(LuaEngine engine)
    {
        var m = engine.CreateTable(0, 32);
        void Set(string name, LuaHostFunction body) => m[engine.CreateString(name)] = engine.CreateFunction(name, body);

        Set("abs", static (ref LuaCallContext c) => c.Return(Math.Abs(c.CheckNumber(0))));
        Set("acos", static (ref LuaCallContext c) => c.Return(Math.Acos(c.CheckNumber(0))));
        Set("asin", static (ref LuaCallContext c) => c.Return(Math.Asin(c.CheckNumber(0))));
        Set("atan", static (ref LuaCallContext c) => c.Return(Math.Atan(c.CheckNumber(0))));
        // The functions of two arguments check the second first: lmathlib passes both checks as arguments of one C
        // call, which gcc on x86-64 evaluates right to left, so math.atan2("x") complains about argument #2.
        Set("atan2", static (ref LuaCallContext c) =>
        {
            var x = c.CheckNumber(1);
            return c.Return(Math.Atan2(c.CheckNumber(0), x));
        });
        Set("ceil", static (ref LuaCallContext c) => c.Return(Math.Ceiling(c.CheckNumber(0))));
        Set("cos", static (ref LuaCallContext c) => c.Return(Math.Cos(c.CheckNumber(0))));
        Set("cosh", static (ref LuaCallContext c) => c.Return(Math.Cosh(c.CheckNumber(0))));
        Set("deg", static (ref LuaCallContext c) => c.Return(c.CheckNumber(0) / RadiansPerDegree));
        Set("exp", static (ref LuaCallContext c) => c.Return(Math.Exp(c.CheckNumber(0))));
        Set("floor", static (ref LuaCallContext c) => c.Return(Math.Floor(c.CheckNumber(0))));
        Set("fmod", Fmod);
        Set("frexp", Frexp);
        Set("ldexp", static (ref LuaCallContext c) =>
        {
            var exponent = c.CheckInt(1);
            return c.Return(Math.ScaleB(c.CheckNumber(0), exponent));
        });
        Set("log", Log);
        Set("log10", static (ref LuaCallContext c) => c.Return(Math.Log10(c.CheckNumber(0))));
        Set("max", Max);
        Set("min", Min);
        Set("modf", Modf);
        Set("pow", static (ref LuaCallContext c) =>
        {
            var y = c.CheckNumber(1);
            return c.Return(Math.Pow(c.CheckNumber(0), y));
        });
        Set("rad", static (ref LuaCallContext c) => c.Return(c.CheckNumber(0) * RadiansPerDegree));
        Set("random", Random);
        Set("randomseed", static (ref LuaCallContext c) =>
        {
            // 5.1 requires the argument; LuaJIT 2.1 seeds from entropy without one, which would break replays (D5).
            c.Engine.Random.Seed(c.CheckNumber(0));
            return 0;
        });
        Set("sin", static (ref LuaCallContext c) => c.Return(Math.Sin(c.CheckNumber(0))));
        Set("sinh", static (ref LuaCallContext c) => c.Return(Math.Sinh(c.CheckNumber(0))));
        Set("sqrt", static (ref LuaCallContext c) => c.Return(Math.Sqrt(c.CheckNumber(0))));
        Set("tan", static (ref LuaCallContext c) => c.Return(Math.Tan(c.CheckNumber(0))));
        Set("tanh", static (ref LuaCallContext c) => c.Return(Math.Tanh(c.CheckNumber(0))));
        m[engine.CreateString("pi")] = Math.PI;
        m[engine.CreateString("huge")] = double.PositiveInfinity;

        // LUA_COMPAT_MOD, on in 5.1.5's default build: the very function fmod is, so math.mod == math.fmod. Messages
        // take the name from the call site, so math.mod(true) still says 'mod'.
        m[engine.CreateString("mod")] = m[engine.CreateString("fmod")];
        engine.Globals[engine.CreateString("math")] = m;
    }

    // LuaJIT 2.1's math.log(x [, base]) (add-luajit-extensions D4). Any second argument, nil included, is the base, and x
    // is checked first. The result is log2(x) times the reciprocal of log2(base), as LuaJIT computes it, not
    // log(x) / log(base): the two differ in the last bit for some bases (recorded in luajit/math.lua).
    private static int Log(ref LuaCallContext c)
    {
        var x = c.CheckNumber(0);
        if (c.ArgumentCount < 2)
        {
            return c.Return(Math.Log(x));
        }

        var b = c.CheckNumber(1);
        return c.Return(Math.Log2(x) * (1.0 / Math.Log2(b)));
    }

    // C's fmod: the remainder with the dividend's sign, which is what C#'s % on doubles computes.
    // The second argument is checked first, as atan2's is.
    private static int Fmod(ref LuaCallContext c)
    {
        var divisor = c.CheckNumber(1);
        return c.Return(c.CheckNumber(0) % divisor);
    }

    private static int Max(ref LuaCallContext c)
    {
        // As lmathlib's: the first argument, replaced by each later one that compares greater, so NaN is kept only first.
        var result = c.CheckNumber(0);
        for (var i = 1; i < c.ArgumentCount; i++)
        {
            var d = c.CheckNumber(i);
            if (d > result)
            {
                result = d;
            }
        }

        return c.Return(result);
    }

    private static int Min(ref LuaCallContext c)
    {
        var result = c.CheckNumber(0);
        for (var i = 1; i < c.ArgumentCount; i++)
        {
            var d = c.CheckNumber(i);
            if (d < result)
            {
                result = d;
            }
        }

        return c.Return(result);
    }

    private static int Frexp(ref LuaCallContext c)
    {
        var fraction = Frexp(c.CheckNumber(0), out var exponent);
        return c.Return(fraction, exponent);
    }

    private const int FractionBits = 52;
    private const long ExponentMask = 0x7FFL << FractionBits;

    /// <summary>
    /// C's <c>frexp</c>, as glibc computes it: <paramref name="x"/> = fraction * 2^exponent with |fraction| in [0.5, 1).
    /// Zeros (keeping their sign), infinities and NaN come back unchanged, with exponent 0.
    /// </summary>
    private static double Frexp(double x, out int exponent)
    {
        var bits = BitConverter.DoubleToInt64Bits(x);
        var biased = (int)((bits & ExponentMask) >> FractionBits);
        exponent = 0;
        if (biased == 0x7FF || (bits & long.MaxValue) == 0)
        {
            return x;
        }

        if (biased == 0)
        {
            // Subnormal: scale into the normal range by 2^54, which is exact, and count it back.
            bits = BitConverter.DoubleToInt64Bits(x * 18014398509481984.0);
            biased = (int)((bits & ExponentMask) >> FractionBits);
            exponent = -54;
        }

        // A fraction in [0.5, 1) has biased exponent 1022.
        exponent += biased - 1022;
        return BitConverter.Int64BitsToDouble((bits & ~ExponentMask) | (1022L << FractionBits));
    }

    private static int Modf(ref LuaCallContext c)
    {
        var fraction = Modf(c.CheckNumber(0), out var integral);
        return c.Return(integral, fraction);
    }

    /// <summary>
    /// C's <c>modf</c>, as glibc computes it: the fraction, with <paramref name="integral"/> the integral part, both with
    /// <paramref name="x"/>'s sign. An infinity has fraction ±0, and NaN gives NaN for both.
    /// </summary>
    private static double Modf(double x, out double integral)
    {
        var bits = BitConverter.DoubleToInt64Bits(x);
        var power = (int)((bits & ExponentMask) >> FractionBits) - 1023;
        if (power < 0)
        {
            // |x| < 1, or a zero or subnormal: nothing integral.
            integral = BitConverter.Int64BitsToDouble(bits & long.MinValue);
            return x;
        }

        if (power >= FractionBits)
        {
            // Every bit is integral (or x is an infinity or NaN, with the all-ones exponent).
            integral = x;
            return double.IsNaN(x) ? x : BitConverter.Int64BitsToDouble(bits & long.MinValue);
        }

        // Clear the fraction bits below the binary point; the difference is exact. A zero fraction keeps x's sign.
        integral = BitConverter.Int64BitsToDouble(bits & ~((1L << (FractionBits - power)) - 1));
        return Math.CopySign(x - integral, x);
    }

    private static int Random(ref LuaCallContext c)
    {
        var r = c.Engine.Random.NextDouble();
        switch (c.ArgumentCount)
        {
            case 0:
                return c.Return(r);
            case 1:
            {
                var upper = c.CheckInt(0);
                if (upper < 1)
                {
                    c.ThrowArgumentError(0, "interval is empty");
                }

                return c.Return(Math.Floor(r * upper) + 1);
            }

            case 2:
            {
                var lower = c.CheckInt(0);
                var upper = c.CheckInt(1);
                if (lower > upper)
                {
                    c.ThrowArgumentError(1, "interval is empty");
                }

                // u - l + 1 in C int arithmetic, which wraps on x86-64 for a range wider than an int, as 5.1.5's does.
                return c.Return(Math.Floor(r * unchecked(upper - lower + 1)) + lower);
            }

            default:
                c.ThrowError("wrong number of arguments");
                return 0;
        }
    }
}
