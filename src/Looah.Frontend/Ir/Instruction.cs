namespace Looah.Frontend.Ir;

/// <summary>
/// Packs and unpacks instructions: Lua 5.1's layout in a 32-bit word (D-017). From the low bit: op 6 bits, A 8,
/// C 9, B 9; or op, A and an 18-bit Bx, or Bx read as sBx biased by <see cref="MaxSBx"/>.
/// </summary>
internal static class Instruction
{
    /// <summary>The largest A.</summary>
    public const int MaxA = 255;

    /// <summary>The largest B or C.</summary>
    public const int MaxB = 511;

    /// <summary>The largest C.</summary>
    public const int MaxC = 511;

    /// <summary>The largest Bx.</summary>
    public const int MaxBx = (1 << 18) - 1;

    /// <summary>The largest sBx in magnitude; sBx is stored as <c>sBx + MaxSBx</c>.</summary>
    public const int MaxSBx = MaxBx >> 1;

    /// <summary>The bit that makes an RK operand a constant index.</summary>
    public const int ConstantBit = 256;

    /// <summary>The largest constant index an RK operand can hold.</summary>
    public const int MaxRKConstant = ConstantBit - 1;

    /// <summary>Items stored by one <see cref="OpCode.SetList"/> batch.</summary>
    public const int FieldsPerFlush = 50;

    /// <summary>The number of opcodes.</summary>
    public const int OpCodeCount = (int)OpCode.BNot + 1;

    private const int PosA = 6;
    private const int PosC = 14;
    private const int PosB = 23;
    private const int PosBx = 14;

    /// <summary>Gets an opcode's operand layout.</summary>
    public static OpMode ModeOf(OpCode op) => op switch
    {
        OpCode.LoadK or OpCode.GetGlobal or OpCode.SetGlobal or OpCode.Closure => OpMode.ABx,
        OpCode.Jmp or OpCode.ForLoop or OpCode.ForPrep => OpMode.AsBx,
        OpCode.Move or OpCode.LoadBool or OpCode.LoadNil or OpCode.GetUpval or OpCode.GetTable or OpCode.SetUpval
            or OpCode.SetTable or OpCode.NewTable or OpCode.Self or OpCode.Add or OpCode.Sub or OpCode.Mul or OpCode.Div
            or OpCode.Mod or OpCode.Pow or OpCode.Unm or OpCode.Not or OpCode.Len or OpCode.Concat or OpCode.Eq
            or OpCode.Lt or OpCode.Le or OpCode.Test or OpCode.TestSet or OpCode.Call or OpCode.TailCall
            or OpCode.Return or OpCode.TForLoop or OpCode.SetList or OpCode.Close or OpCode.VarArg
            or OpCode.BAnd or OpCode.BOr or OpCode.BXor or OpCode.Shl or OpCode.Shr or OpCode.Sar or OpCode.BNot => OpMode.Abc,
        _ => throw new ArgumentOutOfRangeException(nameof(op), op, null),
    };

    /// <summary>Packs an ABC instruction.</summary>
    /// <exception cref="ArgumentOutOfRangeException">An operand doesn't fit, or the opcode has another layout.</exception>
    public static uint CreateAbc(OpCode op, int a, int b, int c)
    {
        CheckOp(op, OpMode.Abc);
        Check(a, MaxA, nameof(a));
        Check(b, MaxB, nameof(b));
        Check(c, MaxC, nameof(c));
        return (uint)op | ((uint)a << PosA) | ((uint)c << PosC) | ((uint)b << PosB);
    }

    /// <summary>Packs an ABx instruction.</summary>
    /// <exception cref="ArgumentOutOfRangeException">An operand doesn't fit, or the opcode has another layout.</exception>
    public static uint CreateABx(OpCode op, int a, int bx)
    {
        CheckOp(op, OpMode.ABx);
        Check(a, MaxA, nameof(a));
        Check(bx, MaxBx, nameof(bx));
        return (uint)op | ((uint)a << PosA) | ((uint)bx << PosBx);
    }

    /// <summary>Packs an AsBx instruction.</summary>
    /// <exception cref="ArgumentOutOfRangeException">An operand doesn't fit, or the opcode has another layout.</exception>
    public static uint CreateAsBx(OpCode op, int a, int sbx)
    {
        CheckOp(op, OpMode.AsBx);
        Check(a, MaxA, nameof(a));
        CheckSBx(sbx);
        return (uint)op | ((uint)a << PosA) | ((uint)(sbx + MaxSBx) << PosBx);
    }

    /// <summary>Whether the next word is not an instruction but this <see cref="OpCode.SetList"/>'s batch number.</summary>
    public static bool HasDataWord(uint i) => GetOp(i) == OpCode.SetList && GetC(i) == 0;

    /// <summary>Whether <paramref name="op"/> tests something and skips the <see cref="OpCode.Jmp"/> that always follows it, or doesn't.</summary>
    public static bool IsTest(OpCode op) =>
        op is OpCode.Eq or OpCode.Lt or OpCode.Le or OpCode.Test or OpCode.TestSet or OpCode.TForLoop;

    /// <summary>Whether <paramref name="op"/> needs the running function itself: its upvalues, its environment or its functions.</summary>
    public static bool UsesClosure(OpCode op) =>
        op is OpCode.GetGlobal or OpCode.SetGlobal or OpCode.GetUpval or OpCode.SetUpval or OpCode.Closure;

    /// <summary>Where the jump <paramref name="i"/> at <paramref name="pc"/> goes: an instruction with an sBx.</summary>
    public static int TargetOf(uint i, int pc) => pc + 1 + GetSBx(i);

    /// <summary>Gets the opcode. A word that is not an instruction (after a <see cref="OpCode.SetList"/> with C = 0) may give any value.</summary>
    public static OpCode GetOp(uint i) => (OpCode)(i & 0x3F);

    /// <summary>Gets A.</summary>
    public static int GetA(uint i) => (int)((i >> PosA) & 0xFF);

    /// <summary>Gets B.</summary>
    public static int GetB(uint i) => (int)(i >> PosB);

    /// <summary>Gets C.</summary>
    public static int GetC(uint i) => (int)((i >> PosC) & 0x1FF);

    /// <summary>Gets Bx.</summary>
    public static int GetBx(uint i) => (int)(i >> PosBx);

    /// <summary>Gets sBx.</summary>
    public static int GetSBx(uint i) => (int)(i >> PosBx) - MaxSBx;

    /// <summary>Replaces A, keeping the rest.</summary>
    public static uint WithA(uint i, int a)
    {
        Check(a, MaxA, nameof(a));
        return (i & ~(0xFFu << PosA)) | ((uint)a << PosA);
    }

    /// <summary>Replaces B, keeping the rest.</summary>
    public static uint WithB(uint i, int b)
    {
        Check(b, MaxB, nameof(b));
        return (i & ~(0x1FFu << PosB)) | ((uint)b << PosB);
    }

    /// <summary>Replaces C, keeping the rest.</summary>
    public static uint WithC(uint i, int c)
    {
        Check(c, MaxC, nameof(c));
        return (i & ~(0x1FFu << PosC)) | ((uint)c << PosC);
    }

    /// <summary>Replaces sBx, keeping the rest.</summary>
    public static uint WithSBx(uint i, int sbx)
    {
        CheckSBx(sbx);
        return (i & ((1u << PosBx) - 1)) | ((uint)(sbx + MaxSBx) << PosBx);
    }

    // sBx + MaxSBx must fit 18 bits, so sBx may reach MaxSBx + 1, as in PUC-Rio's encoding.
    private static void CheckSBx(int sbx)
    {
        if (sbx is < -MaxSBx or > MaxSBx + 1)
        {
            throw new ArgumentOutOfRangeException(nameof(sbx), sbx, "Operand out of range.");
        }
    }

    /// <summary>Replaces the opcode, keeping the operands.</summary>
    public static uint WithOp(uint i, OpCode op) => (i & ~0x3Fu) | (uint)op;

    /// <summary>Whether an RK operand names a constant.</summary>
    public static bool IsConstant(int rk) => (rk & ConstantBit) != 0;

    /// <summary>The constant index an RK operand names; only when <see cref="IsConstant"/>.</summary>
    public static int ConstantIndex(int rk) => rk & ~ConstantBit;

    /// <summary>The RK operand for constant <paramref name="index"/>, which must be at most <see cref="MaxRKConstant"/>.</summary>
    public static int RKConstant(int index) => index | ConstantBit;

    /// <summary>
    /// Encodes a table size hint as a "floating point byte", <c>eeeeexxx</c>: <c>xxx</c> when <c>eeeee</c> is 0, otherwise
    /// <c>(1xxx) * 2^(eeeee - 1)</c>, rounding up. The interpreter decodes it with <see cref="FloatingByteToInt"/>.
    /// </summary>
    public static int IntToFloatingByte(int value)
    {
        var x = (uint)value;
        var e = 0;
        while (x >= 16)
        {
            x = (x + 1) >> 1;
            e++;
        }

        return x < 8 ? (int)x : ((e + 1) << 3) | ((int)x - 8);
    }

    /// <summary>Decodes <see cref="IntToFloatingByte"/>.</summary>
    public static int FloatingByteToInt(int x)
    {
        var e = (x >> 3) & 31;
        return e == 0 ? x : ((x & 7) + 8) << (e - 1);
    }

    private static void CheckOp(OpCode op, OpMode mode)
    {
        if ((uint)op >= OpCodeCount || ModeOf(op) != mode)
        {
            throw new ArgumentOutOfRangeException(nameof(op), op, "Opcode doesn't have this operand layout.");
        }
    }

    private static void Check(int value, int max, string name)
    {
        if ((uint)value > (uint)max)
        {
            throw new ArgumentOutOfRangeException(name, value, "Operand out of range.");
        }
    }
}
