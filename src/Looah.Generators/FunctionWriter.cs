using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Looah.Frontend.Ir;

namespace Looah.Generators;

/// <summary>
/// Turns one Lua function into a C# method (add-build-time-lua D3). The method does what the code of
/// <c>Looah.IlTier</c>'s <c>Emitter</c> does for a thread without a hook, which explains its parts: each instruction is a
/// call of its helper in <c>CompiledOps</c>, or C# on numbers, and each jump a <c>goto</c>.
/// </summary>
/// <remarks>
/// The method's locals: <c>t</c>, the thread; <c>b</c>, the frame's base; <c>r</c>, register 0, taken again after everything
/// that can move the stack; <c>c</c>, the running function, if an instruction needs it; <c>x</c>, what the last helper
/// returned. Label <c>L5</c> is instruction 5, and <c>S5</c> its slow path.
/// </remarks>
internal sealed class FunctionWriter
{
    // Aliases for the file, with names that no type of a host has: a plain one could clash.
    private const string Ops = "__Ops", Unsafe = "__Unsafe", Value = "__Value", Thread = "__Thread", Function = "__Function", Result = "__Result";

    // The .NET JIT doesn't optimize a method over its DEFAULT_MIN_OPTS_* limits (compiler.h): 60,000 bytes of IL, 2,000
    // blocks, 8,000 uses of locals. What is counted here is no less than what the C# compiler gives, which a test checks.
    private const int MaxSize = 59_000, MaxBlocks = 1_950, MaxReferences = 7_900;

    private readonly Proto _proto;
    private readonly uint[] _code;
    private readonly List<string>[] _statements;
    private readonly List<(int Pc, List<string> Statements)> _slow = new();
    private readonly HashSet<int> _labels = new();
    private readonly Dictionary<int, int> _sites = new();

    // Where a saved frame can go on: the start, the targets of jumps back, and what follows an instruction that can leave.
    private readonly bool[] _entries;

    private List<string> _current = new();
    private bool _exits;
    private int _size = 40;
    private int _blocks = 4;
    private int _references = 10;

    private FunctionWriter(Proto proto)
    {
        _proto = proto;
        _code = proto.Code.ToArray();
        _statements = new List<string>[_code.Length];
        _entries = new bool[_code.Length];
        _entries[0] = true;
    }

    /// <summary>The usings that a file with functions needs.</summary>
    public static readonly string[] Usings =
    {
        $"using {Ops} = {RuntimeNames.CompiledOps};",
        $"using {Unsafe} = global::System.Runtime.CompilerServices.Unsafe;",
        $"using {Value} = {RuntimeNames.Value};",
        $"using {Thread} = {RuntimeNames.Thread};",
        $"using {Function} = {RuntimeNames.Function};",
        $"using {Result} = {RuntimeNames.CompiledResult};",
    };

    /// <summary>
    /// Writes function <paramref name="index"/> of a script, or returns null for one that the .NET JIT wouldn't optimize:
    /// it would run slower than in the interpreter.
    /// </summary>
    public static GeneratedFunction? Write(Proto proto, int index)
    {
        var writer = new FunctionWriter(proto);
        return writer.Statements() ? writer.Print(index) : null;
    }

    private bool Statements()
    {
        for (var pc = 0; pc < _code.Length; pc++)
        {
            _statements[pc] = _current = new List<string>();
            Instruction(pc, _code[pc]);
            if (Frontend.Ir.Instruction.HasDataWord(_code[pc]))
            {
                pc++;   // the batch number: not an instruction, and nothing jumps to it
            }

            if (_size > MaxSize)
            {
                return false;
            }
        }

        foreach (var (pc, statements) in _slow)
        {
            _current = statements;
            Slow(pc, _code[pc]);
        }

        for (var pc = 1; pc < _entries.Length; pc++)
        {
            if (_entries[pc])
            {
                _labels.Add(pc);

                // Its place in the switch: where the entries are sparse, the C# compiler makes a tree of comparisons.
                _size += 24;
                _blocks++;
            }
        }

        _blocks += _labels.Count + _slow.Count;
        return _size <= MaxSize && _blocks <= MaxBlocks && _references <= MaxReferences;
    }

    private GeneratedFunction Print(int index)
    {
        var text = new StringBuilder();
        void Line(string line) => text.Append(line).Append('\n');

        Line($"public {Result} F{Number(index)}({Thread} t)");
        Line("{");
        Line($"    int b = {Ops}.Base(t){(_exits ? ", x" : "")};");
        Line($"    ref {Value} r = ref {Ops}.Registers(t, b);");
        if (_code.Any(i => Frontend.Ir.Instruction.GetOp(i)
            is OpCode.GetGlobal or OpCode.SetGlobal or OpCode.GetUpval or OpCode.SetUpval or OpCode.Closure))
        {
            Line($"    {Function} c = {Ops}.Closure(t);");
        }

        Line($"    if ({Ops}.Pc(t) != 0) goto Enter;");
        for (var pc = 0; pc < _code.Length; pc++)
        {
            Block(_labels.Contains(pc) ? "L" + Number(pc) : null, _statements[pc]);
        }

        foreach (var (pc, statements) in _slow)
        {
            Block("S" + Number(pc), statements);
        }

        if (_exits)
        {
            Line($"Exit: return ({Result})x;");
        }

        Line("Enter:");
        Line($"    switch ({Ops}.Pc(t))");
        Line("    {");
        for (var pc = 1; pc < _entries.Length; pc++)
        {
            if (_entries[pc])
            {
                Line($"        case {Number(pc)}: goto L{Number(pc)};");
            }
        }

        Line($"        default: return {Ops}.BadEntry(t);");
        Line("    }");
        Line("}");
        return new GeneratedFunction(index, text.ToString(), _sites.Count, Entries());

        void Block(string? label, List<string>? statements)
        {
            if (label is not null)
            {
                Line(label + ":");
            }

            foreach (var statement in statements ?? new List<string>())
            {
                Line("    " + statement);
            }
        }
    }

    private string Entries()
    {
        var bits = new byte[(_entries.Length + 7) / 8];
        for (var pc = 0; pc < _entries.Length; pc++)
        {
            bits[pc >> 3] |= (byte)(_entries[pc] ? 1 << (pc & 7) : 0);
        }

        return string.Join(", ", bits.Select(b => Number(b)));
    }

    private void Instruction(int pc, uint i)
    {
        var a = Frontend.Ir.Instruction.GetA(i);
        var b = Frontend.Ir.Instruction.GetB(i);
        var c = Frontend.Ir.Instruction.GetC(i);
        var bx = Frontend.Ir.Instruction.GetBx(i);
        switch (Frontend.Ir.Instruction.GetOp(i))
        {
            case OpCode.Move:
                Do(Call("Move", Register(a), Register(b)));
                break;

            case OpCode.LoadK when _proto.Constants[bx] is LuaConstant.Number number:
                Do(Call("LoadNumber", Register(a), Literal(number.Value)));
                break;

            case OpCode.LoadK:
                Do(Call("Move", Register(a), Constant(bx)));
                break;

            case OpCode.LoadBool:
                Do(Call("LoadBool", Register(a), b != 0 ? "true" : "false"));
                if (c != 0)
                {
                    Goto(pc + 2);
                }

                break;

            case OpCode.LoadNil:
                Do(Call("LoadNil", Register(a), Int(b - a + 1)));
                break;

            case OpCode.GetUpval:
                Do(Call("GetUpvalue", Register(a), Local("c"), Int(b)));
                break;

            case OpCode.SetUpval:
                Do(Call("SetUpvalue", Register(a), Local("c"), Int(b)));
                break;

            case OpCode.GetGlobal:
                if (TakeSite(pc))
                {
                    UnlessSlow(pc, Call("GetGlobal", Register(a), Local("c"), Constant(bx), Site(pc)));
                }

                break;

            case OpCode.SetGlobal:
                if (TakeSite(pc))
                {
                    UnlessSlow(pc, Call("SetGlobal", Local("t"), Register(a), Local("c"), Constant(bx), Site(pc)));
                }

                break;

            case OpCode.GetTable:
                Index(pc, a, b, c);
                break;

            case OpCode.Self:
                Do(Call("Move", Register(a + 1), Register(b)));
                Index(pc, a, b, c);
                break;

            case OpCode.SetTable when !IsStringConstant(b):
                UnlessSlow(pc, Call("SetTable", Register(a), RK(b), RK(c)));
                break;

            case OpCode.SetTable:
                if (TakeSite(pc))
                {
                    UnlessSlow(pc, Call("SetField", Local("t"), Register(a), Site(pc), RK(c)));
                }

                break;

            case OpCode.NewTable:
                Do(Call("NewTable", Local("t"), Register(a), Word(i)));
                break;

            case OpCode.Add:
                Arithmetic(pc, a, b, c, (x, y) => $"{x} + {y}");
                break;

            case OpCode.Sub:
                Arithmetic(pc, a, b, c, (x, y) => $"{x} - {y}");
                break;

            case OpCode.Mul:
                Arithmetic(pc, a, b, c, (x, y) => $"{x} * {y}");
                break;

            case OpCode.Div:
                Arithmetic(pc, a, b, c, (x, y) => $"{x} / {y}");
                break;

            case var op and (OpCode.Mod or OpCode.Pow or OpCode.BAnd or OpCode.BOr or OpCode.BXor or OpCode.Shl or OpCode.Shr or OpCode.Sar):
                Arithmetic(pc, a, b, c, (x, y) => Call(op.ToString(), x, y));
                break;

            case OpCode.Unm:
                UnlessSlow(pc, Call("IsNumber", Register(b)));
                Do(Call("LoadNumber", Register(a), "-" + Operand(b)));
                break;

            case OpCode.BNot:
                UnlessSlow(pc, Call("IsNumber", Register(b)));
                Do(Call("LoadNumber", Register(a), Call("BNot", Operand(b))));
                break;

            case OpCode.Not:
                Do(Call("Not", Register(a), Register(b)));
                break;

            case OpCode.Len:
                UnlessSlow(pc, Call("Length", Register(a), Register(b)));
                break;

            case OpCode.Concat:
                Leaving(pc, i, "Concat");
                break;

            case OpCode.Jmp:
                if (a != 0)
                {
                    Close(a - 1);
                }

                Jump(pc, i, null);
                break;

            case OpCode.Eq when IsPlainConstant(b) != IsPlainConstant(c):
            {
                var (value, constant) = IsPlainConstant(b) ? (c, b) : (b, c);
                var equal = _proto.Constants[Frontend.Ir.Instruction.ConstantIndex(constant)] is LuaConstant.Nil
                    ? Call("IsNil", RK(value))
                    : Call("EqualConstant", RK(value), RK(constant));
                GotoIf(a != 0 ? "!" + equal : equal, pc + 2);
                break;
            }

            // Skips the jump after it when the result isn't A. A comparison with NaN is false.
            case OpCode.Eq:
                Compare(pc, b, c, (x, y) => a != 0 ? $"{x} != {y}" : $"{x} == {y}");
                break;

            case OpCode.Lt:
                Compare(pc, b, c, (x, y) => a != 0 ? $"!({x} < {y})" : $"{x} < {y}");
                break;

            case OpCode.Le:
                Compare(pc, b, c, (x, y) => a != 0 ? $"!({x} <= {y})" : $"{x} <= {y}");
                break;

            case OpCode.Test:
                GotoIf((c != 0 ? "!" : "") + Call("IsTruthy", Register(a)), pc + 2);
                break;

            case OpCode.TestSet:
                GotoIf((c != 0 ? "!" : "") + Call("IsTruthy", Register(b)), pc + 2);
                Do(Call("Move", Register(a), Register(b)));
                break;

            case OpCode.Call:
                LeaveUnlessReturned(pc + 1, Call("Call", Local("t"), Int(a), Int(b), Int(c), Int(pc + 1)));
                break;

            case OpCode.TailCall:
                LeaveUnlessReturned(pc + 1, Call("TailCall", Local("t"), Int(a), Int(b), Int(pc + 1), "false"));
                break;

            case OpCode.Return:
                Do("return " + Call("Return", Local("t"), Int(a), Int(b)));
                break;

            case OpCode.ForPrep:
                Do(Call("ForPrep", Local("t"), Int(a), Int(pc + 1)));
                Jump(pc, i, null);
                break;

            case OpCode.ForLoop:
                Jump(pc, i, Call("ForLoop", Register(a)));
                break;

            case OpCode.TForLoop:
            {
                var body = Frontend.Ir.Instruction.TargetOf(_code[pc + 1], pc + 1);
                LeaveIfLarger(body, pc + 2, Call("ForIn", Local("t"), Word(i), Int(pc + 1), Int(body)));
                GotoIf(Local("x") + " != 0", body);
                Goto(pc + 2);
                break;
            }

            case OpCode.SetList:
                Do(Call("SetList", Local("t"), Int(a), Int(b), Int(c != 0 ? c : (int)_code[pc + 1])));
                break;

            case OpCode.Close:
                Close(a);
                break;

            case OpCode.Closure:
                Do(Call("NewClosure", Local("t"), Local("c"), Local("b"), Register(a), Int(bx)));
                break;

            case OpCode.VarArg:
                Do(Call("VarArg", Local("t"), Int(a), Int(b), Int(pc + 1)));
                Reload();
                break;

            default:
                throw new System.Diagnostics.UnreachableException($"Unknown opcode {Frontend.Ir.Instruction.GetOp(i)}.");
        }
    }

    // What an instruction does when its fast path didn't apply, and then the way back to the next instruction.
    private void Slow(int pc, uint i)
    {
        if (Frontend.Ir.Instruction.IsTest(Frontend.Ir.Instruction.GetOp(i)))
        {
            LeaveIfLarger(pc + 1, pc + 2, Call("CompareSlow", Local("t"), Word(i), Int(pc + 1), "false"));
            GotoIf(Local("x") + (Frontend.Ir.Instruction.GetA(i) != 0 ? " == 0" : " != 0"), pc + 2);
            Goto(pc + 1);
            return;
        }

        Helper(pc, i);
        Goto(pc + 1);
    }

    // Calls the helper that does all of an instruction.
    private void Helper(int pc, uint i)
    {
        var hasSite = _sites.ContainsKey(pc);
        Leaving(pc, i, Frontend.Ir.Instruction.GetOp(i) switch
        {
            OpCode.GetGlobal => "GetGlobalSlow",
            OpCode.SetGlobal => "SetGlobalSlow",
            OpCode.GetTable or OpCode.Self => hasSite ? "GetFieldSlow" : "IndexSlow",
            OpCode.SetTable => hasSite ? "SetFieldSlow" : "SetTableSlow",
            OpCode.Len => "LengthSlow",
            OpCode.BAnd or OpCode.BOr or OpCode.BXor or OpCode.Shl or OpCode.Shr or OpCode.Sar or OpCode.BNot => "BitsSlow",
            _ => "ArithSlow",
        });
    }

    // Calls a helper that takes the instruction, and its site if it has one, and leaves if it says so.
    private void Leaving(int pc, uint i, string helper) => LeaveUnlessReturned(pc + 1, _sites.TryGetValue(pc, out var site)
        ? Call(helper, Local("t"), Word(i), Int(pc + 1), Local("this"), Int(site))
        : Call(helper, Local("t"), Word(i), Int(pc + 1)));

    // The result of the call ends this function unless it is CompiledResult.Returned, which is 0. The frame goes on at next.
    private void LeaveUnlessReturned(int next, string call)
    {
        _entries[next] = true;
        Do($"{Local("x")} = (int){call}");
        Exit(Local("x") + " != 0");
    }

    // The same for a helper that returns 0 or 1 for a test's result. The frame goes on at either place.
    private void LeaveIfLarger(int next, int other, string call)
    {
        _entries[next] = _entries[other] = true;
        Do($"{Local("x")} = {call}");
        Exit(Local("x") + " > 1");
    }

    private void Exit(string condition)
    {
        _exits = true;
        Branch($"if ({condition}) goto Exit");
        Reload();
    }

    private void Index(int pc, int a, int b, int c)
    {
        if (!IsStringConstant(c))
        {
            UnlessSlow(pc, Call("GetTable", Register(a), Register(b), RK(c)));
        }
        else if (TakeSite(pc))
        {
            UnlessSlow(pc, Call("GetField", Register(a), Register(b), Site(pc)));
        }
    }

    // Gives the instruction a site. Returns false if the function has too many for another fast path, and the instruction is
    // a call of its helper, which looks at the site too.
    private bool TakeSite(int pc)
    {
        _sites[pc] = _sites.Count;
        if (_sites.Count <= CodeLimits.MaxInlineSites)
        {
            return true;
        }

        Helper(pc, _code[pc]);
        return false;
    }

    private void Arithmetic(int pc, int a, int b, int c, Func<string, string, string> operation)
    {
        if (TestNumbers(pc, b, c))
        {
            Do(Call("LoadNumber", Register(a), operation(Operand(b, other: c), Operand(c))));
        }
    }

    private void Compare(int pc, int b, int c, Func<string, string, string> skip)
    {
        if (TestNumbers(pc, b, c))
        {
            GotoIf(skip(Operand(b, other: c), Operand(c)), pc + 2);
        }
    }

    // Goes to the slow path unless both operands are numbers. Returns false if a constant already says so.
    private bool TestNumbers(int pc, int b, int c)
    {
        if (IsPlainConstant(b) || IsPlainConstant(c))
        {
            TakeSlow(pc);
            Branch($"goto S{Number(pc)}");
            return false;
        }

        foreach (var x in b == c ? new[] { b } : new[] { b, c })
        {
            if (!Frontend.Ir.Instruction.IsConstant(x))
            {
                UnlessSlow(pc, Call("IsNumber", Register(x)));
            }
        }

        return true;
    }

    // A constant that isn't a number.
    private bool IsPlainConstant(int rk) =>
        Frontend.Ir.Instruction.IsConstant(rk) && _proto.Constants[Frontend.Ir.Instruction.ConstantIndex(rk)] is not LuaConstant.Number;

    private bool IsStringConstant(int rk) =>
        Frontend.Ir.Instruction.IsConstant(rk) && _proto.Constants[Frontend.Ir.Instruction.ConstantIndex(rk)] is LuaConstant.String;

    // The number that an operand, tested before, holds. If the other one is a constant too, this one is read at run time:
    // the C# compiler would work out the result, whose NaN could have another sign than the processor gives it.
    private string Operand(int rk, int other = 0) =>
        Frontend.Ir.Instruction.IsConstant(rk) && !Frontend.Ir.Instruction.IsConstant(other)
            ? Literal(((LuaConstant.Number)_proto.Constants[Frontend.Ir.Instruction.ConstantIndex(rk)]).Value)
            : Call("Number", RK(rk));

    // ---- Statements ----

    private void Do(string statement) => _current.Add(statement + ";");

    private void Branch(string statement)
    {
        _size += 12;    // the comparison too
        _blocks++;
        Do(statement);
    }

    private void Goto(int target)
    {
        _labels.Add(target);
        Branch("goto L" + Number(target));
    }

    private void GotoIf(string condition, int target)
    {
        _labels.Add(target);
        Branch($"if ({condition}) goto L{Number(target)}");
    }

    // The jump of an instruction with an sBx. The interpreter enters at the target of one that goes back.
    private void Jump(int pc, uint i, string? condition)
    {
        var target = Frontend.Ir.Instruction.TargetOf(i, pc);
        _entries[target] |= target <= pc;
        if (condition is null)
        {
            Goto(target);
        }
        else
        {
            GotoIf(condition, target);
        }
    }

    private void UnlessSlow(int pc, string condition)
    {
        TakeSlow(pc);
        Branch($"if (!{condition}) goto S{Number(pc)}");
    }

    private void TakeSlow(int pc)
    {
        if (_slow.Count == 0 || _slow[_slow.Count - 1].Pc != pc)
        {
            _slow.Add((pc, new List<string>()));
        }
    }

    private void Reload() => Do($"{Local("r")} = ref {Call("Registers", Local("t"), Local("b"))}");

    private void Close(int register) => Do(Call("Close", Local("t"), $"{Local("b")} + {Int(register)}"));

    // ---- Expressions ----

    private string Call(string helper, params string[] arguments)
    {
        _size += 6;
        return $"{Ops}.{helper}({string.Join(", ", arguments)})";
    }

    private string Local(string name)
    {
        _size += 2;
        _references++;
        return name;
    }

    // The verifier has bounded every register by the frame's size, and the frame has that many slots (engine R12).
    private string Register(int register)
    {
        var first = "ref " + Local("r");
        if (register == 0)
        {
            return first;
        }

        _size += 5;
        return $"ref {Unsafe}.Add({first}, {Int(register)})";
    }

    private string Constant(int index) => "ref " + Call("Constant", Local("this"), Int(index));

    // The instruction's own site.
    private string Site(int pc) => "ref " + Call("Site", Local("this"), Int(_sites[pc]));

    private string RK(int x) =>
        Frontend.Ir.Instruction.IsConstant(x) ? Constant(Frontend.Ir.Instruction.ConstantIndex(x)) : Register(x);

    private string Int(int value)
    {
        _size += 5;
        return Number(value);
    }

    private string Word(uint value)
    {
        _size += 5;
        return "0x" + value.ToString("X8", CultureInfo.InvariantCulture) + "u";
    }

    // Integers as they are, which reads well, and others by their bits, since not every .NET prints and reads them alike.
    private string Literal(double value)
    {
        _size += 14;
        var bits = BitConverter.DoubleToInt64Bits(value);
        return Math.Abs(value) < 1e15 && value == Math.Truncate(value) && bits != long.MinValue
            ? ((long)value).ToString(CultureInfo.InvariantCulture) + "d"
            : $"global::System.BitConverter.Int64BitsToDouble({(bits < 0 ? "unchecked((long)" : "")}0x{bits.ToString("X16", CultureInfo.InvariantCulture)}{(bits < 0 ? ")" : "")})";
    }

    private static string Number(int value) => CodeWriter.Number(value);
}
