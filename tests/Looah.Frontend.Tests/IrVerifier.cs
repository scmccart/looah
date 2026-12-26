using Looah.Frontend.Ir;

namespace Looah.Frontend.Tests;

/// <summary>
/// Checks the invariants <see cref="OpCode"/> documents, on which the tiers' unchecked register access rests (design
/// D3, engine R12): registers below the frame size, indices inside their arrays, jumps inside the code, and open result
/// lists consumed by the next instruction.
/// </summary>
internal static class IrVerifier
{
    /// <summary>The problems found in a prototype and its children; empty if it is valid.</summary>
    public static List<string> Verify(Proto main)
    {
        var problems = new List<string>();
        Verify(main, null, "main", problems);
        return problems;
    }

    /// <summary>Fails if a prototype or a child breaks an invariant.</summary>
    public static void AssertValid(Proto main)
    {
        var problems = Verify(main);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    private static void Verify(Proto f, Proto? parent, string where, List<string> problems)
    {
        void Problem(int pc, string text) => problems.Add($"{where} pc {pc + 1}: {text}");

        var code = f.Code.ToArray();
        var n = code.Length;
        if (f.MaxStackSize is < 2 or > 250)
        {
            problems.Add($"{where}: MaxStackSize {f.MaxStackSize}");
        }

        if (f.Lines.Length != n)
        {
            problems.Add($"{where}: {f.Lines.Length} lines for {n} instructions");
        }

        if (n == 0 || Instruction.GetOp(code[n - 1]) != OpCode.Return)
        {
            problems.Add($"{where}: does not end with RETURN");
        }

        if (f.NumParams + (f.Varargs is VarargKind.VarargWithArgTable or VarargKind.VarargWithNilArg ? 1 : 0) > f.MaxStackSize)
        {
            problems.Add($"{where}: parameters exceed the frame");
        }

        foreach (var u in f.Upvalues)
        {
            if (parent is null)
            {
                problems.Add($"{where}: a main chunk has upvalue {u.Name}");
            }
            else if (u.InStack ? u.Index >= parent.MaxStackSize : u.Index >= parent.Upvalues.Length)
            {
                problems.Add($"{where}: upvalue {u.Name} comes from a missing {(u.InStack ? "register" : "upvalue")} {u.Index}");
            }
        }

        foreach (var l in f.Locals)
        {
            if (l.StartPc < 0 || l.StartPc > l.EndPc || l.EndPc > n)
            {
                problems.Add($"{where}: local {l.Name} has range {l.StartPc}..{l.EndPc}");
            }
        }

        var stack = f.MaxStackSize;
        for (var pc = 0; pc < n; pc++)
        {
            var i = code[pc];
            var op = Instruction.GetOp(i);
            if ((int)op >= Instruction.OpCodeCount)
            {
                Problem(pc, "unknown opcode " + (int)op);
                continue;
            }

            int a = Instruction.GetA(i), b = Instruction.GetB(i), c = Instruction.GetC(i);
            void Reg(int r, string what)
            {
                if (r < 0 || r >= stack)
                {
                    Problem(pc, $"{ProtoListing.NameOf(op)} {what} register {r} outside a frame of {stack}");
                }
            }

            void Range(int first, int last, string what)
            {
                for (var r = first; r <= last; r++)
                {
                    Reg(r, what);
                }
            }

            void RK(int x, string what)
            {
                if (Instruction.IsConstant(x))
                {
                    Const(Instruction.ConstantIndex(x));
                }
                else
                {
                    Reg(x, what);
                }
            }

            void Const(int k)
            {
                if (k >= f.Constants.Length)
                {
                    Problem(pc, $"constant {k} outside {f.Constants.Length}");
                }
            }

            void Target(int t)
            {
                if (t < 0 || t >= n)
                {
                    Problem(pc, $"jump to {t + 1} outside the code");
                }
            }

            void FollowedByJump()
            {
                if (pc + 1 >= n || Instruction.GetOp(code[pc + 1]) != OpCode.Jmp)
                {
                    Problem(pc, $"{ProtoListing.NameOf(op)} is not followed by JMP");
                }
                else if (Instruction.GetA(code[pc + 1]) != 0)
                {
                    // Tests take their JMP without running it, so it can't close (add-luajit-extensions D2).
                    Problem(pc, $"{ProtoListing.NameOf(op)} is followed by a JMP that closes upvalues");
                }
            }

            switch (op)
            {
                case OpCode.Move: Reg(a, "A"); Reg(b, "B"); break;
                case OpCode.LoadK: Reg(a, "A"); Const(Instruction.GetBx(i)); break;
                case OpCode.LoadBool:
                    Reg(a, "A");
                    if (c != 0)
                    {
                        Target(pc + 2);
                    }

                    break;
                case OpCode.LoadNil:
                    if (b < a)
                    {
                        Problem(pc, "LOADNIL B below A");
                    }

                    Range(a, b, "A..B");
                    break;
                case OpCode.GetUpval:
                case OpCode.SetUpval:
                    Reg(a, "A");
                    if (b >= f.Upvalues.Length)
                    {
                        Problem(pc, $"upvalue {b} outside {f.Upvalues.Length}");
                    }

                    break;
                case OpCode.GetGlobal:
                case OpCode.SetGlobal:
                {
                    Reg(a, "A");
                    var k = Instruction.GetBx(i);
                    Const(k);
                    if (k < f.Constants.Length && f.Constants[k] is not LuaConstant.String)
                    {
                        Problem(pc, "global name is not a string");
                    }

                    break;
                }

                case OpCode.GetTable: Reg(a, "A"); Reg(b, "B"); RK(c, "C"); break;
                case OpCode.SetTable: Reg(a, "A"); RK(b, "B"); RK(c, "C"); break;
                case OpCode.NewTable: Reg(a, "A"); break;
                case OpCode.Self: Range(a, a + 1, "A"); Reg(b, "B"); RK(c, "C"); break;
                case OpCode.Add:
                case OpCode.Sub:
                case OpCode.Mul:
                case OpCode.Div:
                case OpCode.Mod:
                case OpCode.Pow:
                case OpCode.BAnd:
                case OpCode.BOr:
                case OpCode.BXor:
                case OpCode.Shl:
                case OpCode.Shr:
                case OpCode.Sar:
                    Reg(a, "A"); RK(b, "B"); RK(c, "C");
                    break;
                case OpCode.BNot:
                case OpCode.Unm:
                case OpCode.Not:
                case OpCode.Len:
                    Reg(a, "A"); Reg(b, "B");
                    break;
                case OpCode.Concat:
                    Reg(a, "A");
                    if (b >= c)
                    {
                        Problem(pc, "CONCAT B not below C");
                    }

                    Range(b, c, "B..C");
                    break;
                case OpCode.Jmp:
                case OpCode.ForPrep:
                case OpCode.ForLoop:
                    if (op != OpCode.Jmp)
                    {
                        Range(a, a + 3, "A..A+3");
                    }
                    else if (a != 0)
                    {
                        Reg(a - 1, "A-1");   // a goto's close level
                    }

                    Target(pc + 1 + Instruction.GetSBx(i));
                    break;
                case OpCode.Eq:
                case OpCode.Lt:
                case OpCode.Le:
                    RK(b, "B"); RK(c, "C"); FollowedByJump();
                    break;
                case OpCode.Test: Reg(a, "A"); FollowedByJump(); break;
                case OpCode.TestSet: Reg(a, "A"); Reg(b, "B"); FollowedByJump(); break;
                case OpCode.Call:
                case OpCode.TailCall:
                    Reg(a, "A");
                    if (b > 0)
                    {
                        Range(a + 1, a + b - 1, "argument");
                    }

                    if (c > 1)
                    {
                        Range(a, a + c - 2, "result");
                    }

                    if (op == OpCode.TailCall && c != 0)
                    {
                        Problem(pc, "TAILCALL C is not 0");
                    }

                    break;
                case OpCode.Return:
                    if (b > 1)
                    {
                        Range(a, a + b - 2, "returned");
                    }

                    break;
                case OpCode.TForLoop:
                    if (c < 1)
                    {
                        Problem(pc, "TFORLOOP without variables");
                    }

                    Range(a, a + 2 + c, "A..A+2+C");
                    FollowedByJump();
                    break;
                case OpCode.SetList:
                    Range(a, a + b, "A..A+B");
                    if (c == 0)
                    {
                        pc++;   // the next word holds C
                        if (pc >= n)
                        {
                            Problem(pc - 1, "SETLIST C = 0 at the end of the code");
                        }
                    }

                    break;
                case OpCode.Close: Reg(a, "A"); break;
                case OpCode.Closure:
                {
                    Reg(a, "A");
                    var p = Instruction.GetBx(i);
                    if (p >= f.Protos.Length)
                    {
                        Problem(pc, $"prototype {p} outside {f.Protos.Length}");
                    }

                    break;
                }

                case OpCode.VarArg:
                    if (f.Varargs == VarargKind.None)
                    {
                        Problem(pc, "VARARG in a function without varargs");
                    }

                    if (b > 1)
                    {
                        Range(a, a + b - 2, "A");
                    }
                    else
                    {
                        Reg(a, "A");
                    }

                    break;
                default:
                    Problem(pc, "unhandled opcode");
                    break;
            }

            // A SETLIST with C = 0 has moved pc past its data word; these checks are about the instruction itself.
            var at = Instruction.HasDataWord(i) ? pc - 1 : pc;
            if (ProducesOpen(i) && !(at + 1 < n && ConsumesOpen(code[at + 1])))
            {
                Problem(at, $"{ProtoListing.NameOf(op)} leaves open results that the next instruction doesn't take");
            }

            if (ConsumesOpen(i) && !(at > 0 && ProducesOpen(code[at - 1]) && !IsSetListData(code, at - 1)))
            {
                Problem(at, $"{ProtoListing.NameOf(op)} takes open results that the previous instruction doesn't leave");
            }
        }

        for (var k = 0; k < f.Protos.Length; k++)
        {
            Verify(f.Protos[k], f, $"{where}/{k}", problems);
        }
    }

    private static bool ConsumesOpen(uint i) =>
        Instruction.GetOp(i) is OpCode.Call or OpCode.TailCall or OpCode.Return or OpCode.SetList && Instruction.GetB(i) == 0;

    private static bool ProducesOpen(uint i) => Instruction.GetOp(i) switch
    {
        OpCode.Call => Instruction.GetC(i) == 0,
        OpCode.TailCall => true,
        OpCode.VarArg => Instruction.GetB(i) == 0,
        _ => false,
    };

    private static bool IsSetListData(ReadOnlySpan<uint> code, int pc) => pc > 0 && Instruction.HasDataWord(code[pc - 1]);
}
