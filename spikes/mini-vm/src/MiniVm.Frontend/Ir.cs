using System.Text;

namespace MiniVm.Frontend;

/// <summary>
/// Register IR (design D2), modelled on Lua 5.1. <c>RK(x)</c> operands are a register when
/// <c>x &lt; 256</c> and constant <c>x - 256</c> otherwise. Compare and test instructions are
/// always followed by a <see cref="Jmp"/>.
/// </summary>
public enum OpCode : byte
{
    /// <summary>R(A) = R(B)</summary>
    Move,
    /// <summary>R(A) = K(B)</summary>
    LoadK,
    /// <summary>R(A) = (bool)B; if C then pc++</summary>
    LoadBool,
    /// <summary>R(A..A+B) = nil</summary>
    LoadNil,
    /// <summary>R(A) = Upval(B)</summary>
    GetUpval,
    /// <summary>Upval(B) = R(A)</summary>
    SetUpval,
    /// <summary>R(A) = Globals[K(B)]</summary>
    GetGlobal,
    /// <summary>Globals[K(B)] = R(A)</summary>
    SetGlobal,
    /// <summary>R(A) = R(B)[RK(C)]</summary>
    GetTable,
    /// <summary>R(A)[RK(B)] = RK(C)</summary>
    SetTable,
    /// <summary>R(A) = {} (B array hint, C hash hint)</summary>
    NewTable,
    /// <summary>R(A) = RK(B) op RK(C)</summary>
    Add,
    Sub,
    Mul,
    Div,
    Mod,
    Pow,
    /// <summary>R(A) = op R(B)</summary>
    Unm,
    Not,
    Len,
    /// <summary>R(A) = R(B) .. R(C)</summary>
    Concat,
    /// <summary>pc += B (sBx)</summary>
    Jmp,
    /// <summary>if ((RK(B) op RK(C)) != A) then pc++</summary>
    Eq,
    Lt,
    Le,
    /// <summary>if (truthy(R(A)) != C) then pc++</summary>
    Test,
    /// <summary>R(A..A+C-2) = R(A)(R(A+1..A+B-1)): B-1 arguments, C-1 results (fixed counts only).</summary>
    Call,
    /// <summary>return R(A..A+B-2); B = 0 (only after TailCall) returns as many as the frame wants, left at R(A) by a non-Lua callee.</summary>
    Return,
    /// <summary>R(A) -= R(A+2); pc += B</summary>
    ForPrep,
    /// <summary>R(A) += R(A+2); if R(A) within R(A+1) then { pc += B; R(A+3) = R(A) }</summary>
    ForLoop,
    /// <summary>R(A) = closure(Protos[B])</summary>
    Closure,
    /// <summary>close upvalues for R(A..)</summary>
    Close,
    /// <summary>R(A+1) = R(B); R(A) = R(B)[RK(C)]</summary>
    Self,
    /// <summary>R(A+3..A+2+C) = R(A)(R(A+1), R(A+2)); if R(A+3) ~= nil then R(A+2) = R(A+3) else pc++</summary>
    TForLoop,
    /// <summary>return R(A)(R(A+1..A+B-1)): B-1 arguments; the call replaces the current frame (tail-call spike).</summary>
    TailCall,
}

/// <summary>An IR instruction; also the runtime's "struct" instruction format. B holds Bx/sBx where an op takes one.</summary>
public readonly struct Instr(OpCode op, int a, int b, int c) : IEquatable<Instr>
{
    public readonly OpCode Op = op;
    public readonly int A = a;
    public readonly int B = b;
    public readonly int C = c;

    public const int RkConstant = 256;

    public static bool IsK(int rk) => rk >= RkConstant;

    public bool Equals(Instr other) => Op == other.Op && A == other.A && B == other.B && C == other.C;

    public override bool Equals(object? obj) => obj is Instr i && Equals(i);

    public override int GetHashCode() => ((int)Op * 31 + A) * 31 + B * 7 + C;

    public override string ToString()
    {
        static string Rk(int x) => IsK(x) ? "K" + (x - RkConstant) : "R" + x;
        return Op switch
        {
            OpCode.Move or OpCode.Unm or OpCode.Not or OpCode.Len => $"{Op} R{A} R{B}",
            OpCode.LoadK or OpCode.GetGlobal or OpCode.SetGlobal => $"{Op} R{A} K{B}",
            OpCode.GetUpval or OpCode.SetUpval => $"{Op} R{A} U{B}",
            OpCode.GetTable => $"{Op} R{A} R{B} {Rk(C)}",
            OpCode.SetTable => $"{Op} R{A} {Rk(B)} {Rk(C)}",
            OpCode.Add or OpCode.Sub or OpCode.Mul or OpCode.Div or OpCode.Mod or OpCode.Pow => $"{Op} R{A} {Rk(B)} {Rk(C)}",
            OpCode.Eq or OpCode.Lt or OpCode.Le => $"{Op} {A} {Rk(B)} {Rk(C)}",
            OpCode.Jmp => $"{Op} {B:+0;-0}",
            OpCode.ForPrep or OpCode.ForLoop => $"{Op} R{A} {B:+0;-0}",
            OpCode.Closure => $"{Op} R{A} P{B}",
            OpCode.Close => $"{Op} R{A}",
            OpCode.Self => $"{Op} R{A} R{B} {Rk(C)}",
            OpCode.TForLoop => $"{Op} R{A} {C}",
            _ => $"{Op} {A} {B} {C}",
        };
    }
}

public readonly struct UpvalDesc(bool inStack, int index)
{
    /// <summary>True: captures the enclosing function's register <see cref="Index"/>; false: its upvalue <see cref="Index"/>.</summary>
    public readonly bool InStack = inStack;
    public readonly int Index = index;
}

/// <summary>A compiled function.</summary>
public sealed class Proto
{
    public string Name { get; set; } = "?";
    public int NumParams { get; set; }
    public int MaxStack { get; set; }
    public Instr[] Code { get; set; } = [];
    /// <summary>Each entry is a <see cref="double"/> or a <see cref="string"/>.</summary>
    public object[] Constants { get; set; } = [];
    public Proto[] Protos { get; set; } = [];
    public UpvalDesc[] Upvals { get; set; } = [];

    /// <summary>The packed 32-bit encoding of <see cref="Code"/> (set by <see cref="Packed.EncodeAll"/>).</summary>
    public uint[] PackedCode { get; set; } = [];

    /// <summary>The stack-based lowering (set by <see cref="StackLowering.LowerAll"/>).</summary>
    public StackInstr[] StackCode { get; set; } = [];

    /// <summary>Operand-stack depth the stack lowering needs above the registers.</summary>
    public int MaxOperands { get; set; }

    public string Dump()
    {
        var sb = new StringBuilder();
        Dump(sb, "");
        return sb.ToString();
    }

    private void Dump(StringBuilder sb, string indent)
    {
        sb.Append(indent).Append("function ").Append(Name).Append(" params=").Append(NumParams).Append(" stack=").Append(MaxStack)
          .Append(" upvals=").Append(Upvals.Length).Append('\n');
        for (var i = 0; i < Code.Length; i++) sb.Append(indent).Append("  ").Append(i.ToString("D3")).Append(' ').Append(Code[i]).Append('\n');
        if (Constants.Length > 0)
            sb.Append(indent).Append("  K: ").Append(string.Join(", ", Constants.Select(k => k is string s ? "\"" + s + "\"" : ((double)k).ToString("R", System.Globalization.CultureInfo.InvariantCulture)))).Append('\n');
        foreach (var p in Protos) p.Dump(sb, indent + "  ");
    }
}
