namespace MiniVm.Frontend;

public enum StackOp : byte
{
    PushR, PushK, PushNil, PushTrue, PushFalse, PushU, PushG,
    PopR, PopU, PopG,
    GetTable, SetTable, NewTable,
    Add, Sub, Mul, Div, Mod, Pow, Unm, Not, Len, Concat,
    Eq, Lt, Le,
    Jmp, JmpIf, JmpIfNot,
    Call, Return, TailCall,
    ForPrep, ForLoop,
    Closure, Close,
}

/// <summary>A stack-machine instruction: operands come from and results go to the operand stack above the registers.</summary>
public readonly struct StackInstr(StackOp op, int a, int b = 0)
{
    public readonly StackOp Op = op;
    public readonly int A = a;
    public readonly int B = b;

    public override string ToString() => $"{Op} {A} {B}";
}

/// <summary>
/// Register IR → stack bytecode (design D2), a mechanical lowering: locals stay in register
/// slots, every operand is pushed, every result popped into its register. This is how a
/// straightforward stack VM would execute the same program, without its own optimiser.
/// </summary>
public static class StackLowering
{
    public static void LowerAll(Proto p)
    {
        try
        {
            Lower(p);
        }
        catch (NotSupportedException)
        {
            // Method calls and generic for came with the table spike; the stack lowering is not extended to them.
            p.StackCode = [];
        }

        foreach (var child in p.Protos) LowerAll(child);
    }

    private static void Lower(Proto p)
    {
        var code = new List<StackInstr>();
        var map = new int[p.Code.Length + 1];
        var jumps = new List<(int At, int IrTarget)>();
        var depth = 0;
        var maxDepth = 2;

        void E(StackOp op, int a = 0, int b = 0, int delta = 0)
        {
            code.Add(new StackInstr(op, a, b));
            depth += delta;
            if (depth > maxDepth) maxDepth = depth;
        }

        void PushRk(int rk)
        {
            if (Instr.IsK(rk)) E(StackOp.PushK, rk - Instr.RkConstant, 0, 1);
            else E(StackOp.PushR, rk, 0, 1);
        }

        void Jump(StackOp op, int irTarget, int a = 0)
        {
            jumps.Add((code.Count, irTarget));
            E(op, a, 0, op is StackOp.JmpIf or StackOp.JmpIfNot ? -1 : 0);
        }

        for (var pc = 0; pc < p.Code.Length; pc++)
        {
            map[pc] = code.Count;
            var i = p.Code[pc];
            switch (i.Op)
            {
                case OpCode.Move: E(StackOp.PushR, i.B, 0, 1); E(StackOp.PopR, i.A, 0, -1); break;
                case OpCode.LoadK: E(StackOp.PushK, i.B, 0, 1); E(StackOp.PopR, i.A, 0, -1); break;
                case OpCode.LoadBool:
                    E(i.B != 0 ? StackOp.PushTrue : StackOp.PushFalse, 0, 0, 1);
                    E(StackOp.PopR, i.A, 0, -1);
                    if (i.C != 0) Jump(StackOp.Jmp, pc + 2);
                    break;
                case OpCode.LoadNil:
                    for (var r = i.A; r <= i.A + i.B; r++) { E(StackOp.PushNil, 0, 0, 1); E(StackOp.PopR, r, 0, -1); }
                    break;
                case OpCode.GetUpval: E(StackOp.PushU, i.B, 0, 1); E(StackOp.PopR, i.A, 0, -1); break;
                case OpCode.SetUpval: E(StackOp.PushR, i.A, 0, 1); E(StackOp.PopU, i.B, 0, -1); break;
                case OpCode.GetGlobal: E(StackOp.PushG, i.B, 0, 1); E(StackOp.PopR, i.A, 0, -1); break;
                case OpCode.SetGlobal: E(StackOp.PushR, i.A, 0, 1); E(StackOp.PopG, i.B, 0, -1); break;
                case OpCode.GetTable:
                    E(StackOp.PushR, i.B, 0, 1); PushRk(i.C); E(StackOp.GetTable, 0, 0, -1); E(StackOp.PopR, i.A, 0, -1);
                    break;
                case OpCode.SetTable:
                    E(StackOp.PushR, i.A, 0, 1); PushRk(i.B); PushRk(i.C); E(StackOp.SetTable, 0, 0, -3);
                    break;
                case OpCode.NewTable: E(StackOp.NewTable, i.B, i.C, 1); E(StackOp.PopR, i.A, 0, -1); break;
                case OpCode.Add or OpCode.Sub or OpCode.Mul or OpCode.Div or OpCode.Mod or OpCode.Pow:
                    PushRk(i.B); PushRk(i.C);
                    E(StackOp.Add + (i.Op - OpCode.Add), 0, 0, -1);
                    E(StackOp.PopR, i.A, 0, -1);
                    break;
                case OpCode.Unm or OpCode.Not or OpCode.Len:
                    E(StackOp.PushR, i.B, 0, 1);
                    E(StackOp.Unm + (i.Op - OpCode.Unm));
                    E(StackOp.PopR, i.A, 0, -1);
                    break;
                case OpCode.Concat:
                    E(StackOp.PushR, i.B, 0, 1); E(StackOp.PushR, i.C, 0, 1); E(StackOp.Concat, 0, 0, -1); E(StackOp.PopR, i.A, 0, -1);
                    break;
                case OpCode.Jmp: Jump(StackOp.Jmp, pc + 1 + i.B); break;
                case OpCode.Eq or OpCode.Lt or OpCode.Le:
                {
                    var jmp = p.Code[pc + 1];
                    PushRk(i.B); PushRk(i.C);
                    E(StackOp.Eq + (i.Op - OpCode.Eq), 0, 0, -1);
                    Jump(i.A != 0 ? StackOp.JmpIf : StackOp.JmpIfNot, pc + 2 + jmp.B);
                    pc++;
                    map[pc] = code.Count;
                    break;
                }

                case OpCode.Test:
                {
                    var jmp = p.Code[pc + 1];
                    E(StackOp.PushR, i.A, 0, 1);
                    Jump(i.C != 0 ? StackOp.JmpIf : StackOp.JmpIfNot, pc + 2 + jmp.B);
                    pc++;
                    map[pc] = code.Count;
                    break;
                }

                case OpCode.Call:
                    for (var r = i.A; r < i.A + i.B; r++) E(StackOp.PushR, r, 0, 1);
                    E(StackOp.Call, i.B - 1, i.C - 1, -i.B + (i.C - 1));
                    for (var r = i.A + i.C - 2; r >= i.A; r--) E(StackOp.PopR, r, 0, -1);
                    break;
                case OpCode.Return when i.B == 0:
                    // After TailCall: a .NET callee left the frame's results on top of the stack.
                    E(StackOp.Return, -1, 0, 0);
                    break;
                case OpCode.Return:
                    for (var r = i.A; r < i.A + i.B - 1; r++) E(StackOp.PushR, r, 0, 1);
                    E(StackOp.Return, i.B - 1, 0, -(i.B - 1));
                    break;
                case OpCode.TailCall:
                    for (var r = i.A; r < i.A + i.B; r++) E(StackOp.PushR, r, 0, 1);
                    E(StackOp.TailCall, i.B - 1, 0, -i.B);
                    break;
                case OpCode.ForPrep: Jump(StackOp.ForPrep, pc + 1 + i.B, i.A); break;
                case OpCode.ForLoop: Jump(StackOp.ForLoop, pc + 1 + i.B, i.A); break;
                case OpCode.Closure: E(StackOp.Closure, i.B, 0, 1); E(StackOp.PopR, i.A, 0, -1); break;
                case OpCode.Close: E(StackOp.Close, i.A); break;
                default: throw new NotSupportedException(i.Op.ToString());
            }
        }

        map[p.Code.Length] = code.Count;
        foreach (var (at, target) in jumps)
        {
            var c = code[at];
            code[at] = new StackInstr(c.Op, c.A, map[target] - (at + 1));
        }

        p.StackCode = [.. code];
        p.MaxOperands = maxDepth + 1;
    }
}
