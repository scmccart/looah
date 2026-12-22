using System.Buffers.Binary;
using System.Numerics;

namespace Looah;

/// <summary>
/// LuaJIT 2.1's <c>bit</c> table (Lua BitOp), without the FFI's 64-bit forms (add-luajit-extensions D4), on the
/// runtime's public API (host-ports R9). Every argument is a number, or a string that converts to one, and is reduced
/// to a signed 32-bit integer as <see cref="ToBit"/> does; every result is signed.
/// </summary>
/// <remarks>Every function is a static lambda over its arguments, so a warm call allocates nothing (D6).</remarks>
internal sealed class BitLibrary : LuaLibrary
{
    // 2^52 + 2^51: added to a double, it leaves the integer nearest to it, ties to even, in the low 32 bits of the sum's
    // representation, for any number of magnitude below 2^51. Lua BitOp defines its conversion this way, so numbers
    // beyond that keep the same rule: the low 32 bits of the sum, which isn't the number modulo 2^32 above 2^53.
    private const double Magic = 6755399441055744.0;

    // The most digits tohex writes: LuaJIT caps the count at 254.
    private const int MaxHexDigits = 254;

    public override string Name => "bit";

    public override void Install(LuaEngine engine)
    {
        var bit = engine.CreateTable(0, 12);
        void Set(string name, LuaHostFunction body) => bit[engine.CreateString(name)] = engine.CreateFunction(name, body);

        Set("tobit", static (ref LuaCallContext c) => c.Return(Check(ref c, 0)));
        Set("bnot", static (ref LuaCallContext c) => c.Return(~Check(ref c, 0)));
        Set("bswap", static (ref LuaCallContext c) => c.Return(BinaryPrimitives.ReverseEndianness(Check(ref c, 0))));
        Set("band", static (ref LuaCallContext c) => Fold(ref c, Op.And));
        Set("bor", static (ref LuaCallContext c) => Fold(ref c, Op.Or));
        Set("bxor", static (ref LuaCallContext c) => Fold(ref c, Op.Xor));
        Set("lshift", static (ref LuaCallContext c) => c.Return(Shift(ref c, out var n) << n));
        Set("rshift", static (ref LuaCallContext c) => c.Return((int)((uint)Shift(ref c, out var n) >> n)));
        Set("arshift", static (ref LuaCallContext c) => c.Return(Shift(ref c, out var n) >> n));
        Set("rol", static (ref LuaCallContext c) => c.Return((int)BitOperations.RotateLeft((uint)Shift(ref c, out var n), n)));
        Set("ror", static (ref LuaCallContext c) => c.Return((int)BitOperations.RotateRight((uint)Shift(ref c, out var n), n)));
        Set("tohex", ToHex);
        engine.Globals[engine.CreateString("bit")] = bit;
    }

    /// <summary>Lua BitOp's conversion of a number to a signed 32-bit integer (design D4).</summary>
    internal static int ToBit(double value) => unchecked((int)(uint)BitConverter.DoubleToUInt64Bits(value + Magic));

    private static int Check(ref LuaCallContext c, int index) => ToBit(c.CheckNumber(index));

    // The value and the shift count's low five bits, checked in that order.
    private static int Shift(ref LuaCallContext c, out int count)
    {
        var x = Check(ref c, 0);
        count = Check(ref c, 1) & 31;
        return x;
    }

    private enum Op
    {
        And,
        Or,
        Xor,
    }

    // At least one argument, each checked in turn.
    private static int Fold(ref LuaCallContext c, Op op)
    {
        var result = Check(ref c, 0);
        for (var i = 1; i < c.ArgumentCount; i++)
        {
            var x = Check(ref c, i);
            result = op switch
            {
                Op.And => result & x,
                Op.Or => result | x,
                _ => result ^ x,
            };
        }

        return c.Return(result);
    }

    // tohex(x [, n]): |n| hex digits (8 without n, upper case when n is negative), as LuaJIT's default build writes them:
    // x as an unsigned 32-bit value, so digits past the eighth are zeros; at most 254 digits, and none for n = 0. A nil n
    // given explicitly is an error, as in LuaJIT.
    private static int ToHex(ref LuaCallContext c)
    {
        ulong x = (uint)Check(ref c, 0);
        var n = c.ArgumentCount < 2 ? 8 : Check(ref c, 1);
        var upper = false;
        if (n < 0)
        {
            n = unchecked(-n);
            upper = true;
        }

        if ((uint)n > MaxHexDigits)
        {
            n = MaxHexDigits;
        }

        if (n < 16)
        {
            x &= (1UL << (4 * n)) - 1;
        }

        var digits = upper ? "0123456789ABCDEF"u8 : "0123456789abcdef"u8;
        Span<byte> text = stackalloc byte[MaxHexDigits];
        var at = text.Length;
        while (x != 0)
        {
            text[--at] = digits[(int)(x & 15)];
            x >>= 4;
        }

        while (text.Length - at < n)
        {
            text[--at] = (byte)'0';
        }

        return c.Return(c.Engine.CreateString(text[at..]));
    }
}
