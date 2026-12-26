using System.Globalization;
using System.Text;

namespace Looah.Frontend.Ir;

/// <summary>
/// Prints a prototype and its children as <c>luac -l -l</c> does, with what differs from Lua 5.1 made explicit:
/// <see cref="OpCode.Closure"/> has no pseudo-instructions, and each upvalue lists where it comes from. Machine
/// addresses are left out, so the text is deterministic.
/// </summary>
internal static class ProtoListing
{
    private static readonly string[] Names =
    [
        "MOVE", "LOADK", "LOADBOOL", "LOADNIL", "GETUPVAL", "GETGLOBAL", "GETTABLE", "SETGLOBAL", "SETUPVAL", "SETTABLE",
        "NEWTABLE", "SELF", "ADD", "SUB", "MUL", "DIV", "MOD", "POW", "UNM", "NOT", "LEN", "CONCAT", "JMP", "EQ", "LT",
        "LE", "TEST", "TESTSET", "CALL", "TAILCALL", "RETURN", "FORLOOP", "FORPREP", "TFORLOOP", "SETLIST", "CLOSE",
        "CLOSURE", "VARARG", "BAND", "BOR", "BXOR", "SHL", "SHR", "SAR", "BNOT",
    ];

    /// <summary>The name <c>luac</c> prints for an opcode.</summary>
    public static string NameOf(OpCode op) => Names[(int)op];

    /// <summary>Lists a prototype and, after it, each child in order.</summary>
    public static string Format(Proto proto)
    {
        var sb = new StringBuilder();
        Append(sb, proto);
        return sb.ToString();
    }

    private static void Append(StringBuilder sb, Proto f)
    {
        var source = f.Source;
        source = source.Length > 0 && (source[0] == '@' || source[0] == '=') ? source.Substring(1) : "(string)";
        sb.Append(f.LineDefined == 0 ? "main" : "function").Append(" <").Append(source).Append(':')
            .Append(I(f.LineDefined)).Append(',').Append(I(f.LastLineDefined)).Append("> (")
            .Append(Count(f.Code.Length, "instruction")).Append(")\n");
        sb.Append(I(f.NumParams)).Append(f.Varargs != VarargKind.None ? "+" : "").Append(" param").Append(f.NumParams == 1 ? "" : "s")
            .Append(", ").Append(Count(f.MaxStackSize, "slot")).Append(", ").Append(Count(f.Upvalues.Length, "upvalue"))
            .Append(", ").Append(Count(f.Locals.Length, "local")).Append(", ").Append(Count(f.Constants.Length, "constant"))
            .Append(", ").Append(Count(f.Protos.Length, "function")).Append('\n');

        var code = f.Code;
        for (var pc = 0; pc < code.Length; pc++)
        {
            var i = code[pc];
            var op = Instruction.GetOp(i);
            int a = Instruction.GetA(i), b = Instruction.GetB(i), c = Instruction.GetC(i);
            int bx = Instruction.GetBx(i), sbx = Instruction.GetSBx(i);
            sb.Append('\t').Append(I(pc + 1)).Append('\t').Append('[').Append(I(f.Lines[pc])).Append("]\t")
                .Append(NameOf(op).PadRight(9)).Append('\t');
            switch (Instruction.ModeOf(op))
            {
                case OpMode.Abc:
                    sb.Append(I(a));
                    if (op is not (OpCode.Close or OpCode.TForLoop))
                    {
                        sb.Append(' ').Append(I(RK(b)));
                    }

                    if (HasC(op))
                    {
                        sb.Append(' ').Append(I(RK(c)));
                    }

                    break;
                case OpMode.ABx:
                    sb.Append(I(a)).Append(' ').Append(I(op is OpCode.Closure ? bx : -1 - bx));
                    break;
                case OpMode.AsBx:
                    if (op != OpCode.Jmp || a != 0)
                    {
                        sb.Append(I(a)).Append(' ');   // a JMP's A, a goto's close level, as luac 5.2 lists it
                    }

                    sb.Append(I(sbx));
                    break;
                default:
                    throw new System.Diagnostics.UnreachableException();
            }

            switch (op)
            {
                case OpCode.LoadK:
                    sb.Append("\t; ").Append(f.Constants[bx]);
                    break;
                case OpCode.GetUpval:
                case OpCode.SetUpval:
                    sb.Append("\t; ").Append(f.Upvalues.Length > 0 ? f.Upvalues[b].Name : "-");
                    break;
                case OpCode.GetGlobal:
                case OpCode.SetGlobal:
                    sb.Append("\t; ").Append(ByteText.FromUtf8(((LuaConstant.String)f.Constants[bx]).Bytes));
                    break;
                case OpCode.GetTable:
                case OpCode.Self:
                    if (Instruction.IsConstant(c))
                    {
                        sb.Append("\t; ").Append(f.Constants[Instruction.ConstantIndex(c)]);
                    }

                    break;
                case OpCode.SetTable:
                case OpCode.Add:
                case OpCode.Sub:
                case OpCode.Mul:
                case OpCode.Div:
                case OpCode.Pow:
                case OpCode.Eq:
                case OpCode.Lt:
                case OpCode.Le:
                case OpCode.BAnd:
                case OpCode.BOr:
                case OpCode.BXor:
                case OpCode.Shl:
                case OpCode.Shr:
                case OpCode.Sar:
                    if (Instruction.IsConstant(b) || Instruction.IsConstant(c))
                    {
                        sb.Append("\t; ")
                            .Append(Instruction.IsConstant(b) ? f.Constants[Instruction.ConstantIndex(b)].ToString() : "-")
                            .Append(' ')
                            .Append(Instruction.IsConstant(c) ? f.Constants[Instruction.ConstantIndex(c)].ToString() : "-");
                    }

                    break;
                case OpCode.Jmp:
                case OpCode.ForLoop:
                case OpCode.ForPrep:
                    sb.Append("\t; to ").Append(I(sbx + pc + 2));
                    break;
                case OpCode.SetList:
                    sb.Append("\t; ").Append(I(Instruction.HasDataWord(i) ? (int)code[++pc] : c));
                    break;
            }

            sb.Append('\n');
        }

        sb.Append("constants (").Append(I(f.Constants.Length)).Append("):\n");
        for (var k = 0; k < f.Constants.Length; k++)
        {
            sb.Append('\t').Append(I(k + 1)).Append('\t').Append(f.Constants[k]).Append('\n');
        }

        sb.Append("locals (").Append(I(f.Locals.Length)).Append("):\n");
        for (var k = 0; k < f.Locals.Length; k++)
        {
            var l = f.Locals[k];
            sb.Append('\t').Append(I(k)).Append('\t').Append(l.Name).Append('\t').Append(I(l.StartPc + 1)).Append('\t')
                .Append(I(l.EndPc + 1)).Append('\n');
        }

        sb.Append("upvalues (").Append(I(f.Upvalues.Length)).Append("):\n");
        for (var k = 0; k < f.Upvalues.Length; k++)
        {
            var u = f.Upvalues[k];
            sb.Append('\t').Append(I(k)).Append('\t').Append(u.Name).Append('\t').Append(u.InStack ? "local " : "upvalue ")
                .Append(I(u.Index)).Append('\n');
        }

        foreach (var child in f.Protos)
        {
            sb.Append('\n');
            Append(sb, child);
        }
    }

    private static bool HasC(OpCode op) => op is not (OpCode.Move or OpCode.LoadNil or OpCode.GetUpval or OpCode.SetUpval
        or OpCode.Unm or OpCode.Not or OpCode.Len or OpCode.Return or OpCode.Close or OpCode.VarArg or OpCode.BNot);

    private static int RK(int x) => Instruction.IsConstant(x) ? -1 - Instruction.ConstantIndex(x) : x;

    private static string I(int x) => x.ToString(CultureInfo.InvariantCulture);

    private static string Count(int n, string what) => I(n) + " " + what + (n == 1 ? "" : "s");
}
