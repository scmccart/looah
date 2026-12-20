namespace MiniVm.Frontend;

/// <summary>
/// Lua 5.1's instruction layout: op 6 bits, A 8, C 9, B 9; or op, A and an 18-bit Bx
/// (unsigned) / sBx (biased by <see cref="SbxBias"/>).
/// </summary>
public static class Packed
{
    public const int SbxBias = 131071;

    public static bool UsesBx(OpCode op) => op is OpCode.LoadK or OpCode.GetGlobal or OpCode.SetGlobal or OpCode.Closure;

    public static bool UsesSbx(OpCode op) => op is OpCode.Jmp or OpCode.ForPrep or OpCode.ForLoop;

    public static uint Encode(Instr i)
    {
        if (i.A is < 0 or > 255) throw new InvalidOperationException($"A out of range in {i}");
        var word = (uint)i.Op | ((uint)i.A << 6);
        if (UsesBx(i.Op))
        {
            if (i.B is < 0 or > 262143) throw new InvalidOperationException($"Bx out of range in {i}");
            return word | ((uint)i.B << 14);
        }

        if (UsesSbx(i.Op))
        {
            var biased = i.B + SbxBias;
            if (biased is < 0 or > 262143) throw new InvalidOperationException($"sBx out of range in {i}");
            return word | ((uint)biased << 14);
        }

        if (i.B is < 0 or > 511 || i.C is < 0 or > 511) throw new InvalidOperationException($"B/C out of range in {i}");
        return word | ((uint)i.C << 14) | ((uint)i.B << 23);
    }

    public static Instr Decode(uint w)
    {
        var op = (OpCode)(w & 0x3F);
        var a = (int)((w >> 6) & 0xFF);
        if (UsesBx(op)) return new Instr(op, a, (int)(w >> 14), 0);
        if (UsesSbx(op)) return new Instr(op, a, (int)(w >> 14) - SbxBias, 0);
        return new Instr(op, a, (int)(w >> 23), (int)((w >> 14) & 0x1FF));
    }

    public static void EncodeAll(Proto p)
    {
        p.PackedCode = p.Code.Select(Encode).ToArray();
        foreach (var child in p.Protos) EncodeAll(child);
    }
}
