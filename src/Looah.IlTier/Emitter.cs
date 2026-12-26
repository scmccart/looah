using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Looah.Frontend.Ir;
using IL = System.Reflection.Emit.OpCodes;
using OpCode = Looah.Frontend.Ir.OpCode;

namespace Looah;

/// <summary>
/// Turns one Lua function into a <see cref="DynamicMethod"/>. Each instruction becomes a call of its helper in
/// <see cref="CompiledOps"/> with constant operands, or a few IL instructions on numbers, and each jump a branch
/// (add-il-tier D7). It reads only what never changes in a <see cref="LuaProto"/>, so it can run on any thread (engine R8).
/// </summary>
/// <remarks>
/// The method's arguments are the function's constants, which the delegate is bound to, and the thread. Its locals:
/// the frame's base; a reference to register 0, taken again after everything that can move the stack; and the closure, if
/// an instruction needs it.
/// </remarks>
[RequiresDynamicCode("Compiles Lua functions with DynamicMethod.")]
internal sealed class Emitter
{
    private static readonly int ValueSize = Unsafe.SizeOf<LuaValue>();

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods)]
    private static readonly Type Ops = typeof(CompiledOps);

    private readonly LuaProto _proto;
    private readonly DynamicMethod _method;
    private readonly CountingIL _il;
    private readonly LocalBuilder _base;
    private readonly LocalBuilder _registers;
    private readonly LocalBuilder _closure;
    private readonly Label[] _labels;
    private readonly Label _exit;
    private readonly bool[] _entries;

    // The slow paths, put after the function's code so that the fast paths follow each other.
    private readonly List<(Label Start, int Pc)> _slow = [];

    private Emitter(LuaProto proto)
    {
        _proto = proto;
        _method = new DynamicMethod(
            "lua:" + proto.LineDefined, typeof(CompiledResult), [typeof(LuaValue[]), typeof(LuaThread)], typeof(Emitter).Module, skipVisibility: true);
        _il = new CountingIL(_method.GetILGenerator((proto.Code.Length * 48) + 128));
        _base = _il.DeclareLocal(typeof(int));
        _registers = _il.DeclareLocal(typeof(LuaValue).MakeByRefType());
        _closure = _il.DeclareLocal(typeof(LuaClosure));
        _labels = new Label[proto.Code.Length];
        for (var i = 0; i < _labels.Length; i++)
        {
            _labels[i] = _il.DefineLabel();
        }

        _exit = _il.DefineLabel();
        _entries = FindEntries(proto.Code);
    }

    /// <summary>
    /// Compiles <paramref name="proto"/>. The .NET JIT runs in here too, so that the engine's thread doesn't wait for it
    /// when another thread calls this. Returns null for a function that comes out too large for the JIT to optimize.
    /// </summary>
    public static CompiledFunction? Compile(LuaProto proto, out bool[] entries)
    {
        var emitter = new Emitter(proto);
        emitter.Emit();
        entries = emitter._entries;
        if (!emitter._il.IsOptimizable)
        {
            return null;
        }

        var function = (CompiledFunction)emitter._method.CreateDelegate(typeof(CompiledFunction), proto.Constants);
        RuntimeHelpers.PrepareDelegate(function);   // or the JIT would run at the first call
        return function;
    }

    // Where a saved frame can go on (add-il-tier D2): the start, the targets of jumps back, and what follows an instruction
    // that can leave. There a block starts in any case, so an entry costs a place in the switch.
    private static bool[] FindEntries(uint[] code)
    {
        var entries = new bool[code.Length];
        entries[0] = true;
        for (var pc = 0; pc < code.Length; pc++)
        {
            var i = code[pc];
            switch (Instruction.GetOp(i))
            {
                case OpCode.GetGlobal or OpCode.SetGlobal or OpCode.GetTable or OpCode.SetTable or OpCode.Self
                    or OpCode.Add or OpCode.Sub or OpCode.Mul or OpCode.Div or OpCode.Mod or OpCode.Pow or OpCode.Unm
                    or OpCode.Len or OpCode.Concat or OpCode.Call or OpCode.TailCall:
                    entries[pc + 1] = true;
                    break;
                case OpCode.Eq or OpCode.Lt or OpCode.Le:
                    entries[pc + 1] = true;
                    entries[pc + 2] = true;
                    break;
                case OpCode.TForLoop:
                    entries[Interpreter.TakeJump(code, pc + 1)] = true;
                    entries[pc + 2] = true;
                    break;
                case OpCode.Jmp or OpCode.ForLoop when Instruction.GetSBx(i) < 0:
                    entries[pc + 1 + Instruction.GetSBx(i)] = true;
                    break;
            }

            if (Instruction.HasDataWord(i))
            {
                pc++;
            }
        }

        return entries;
    }

    private void Emit()
    {
        var code = _proto.Code;
        _il.Emit(IL.Ldarg_1);
        Call(nameof(CompiledOps.Base));
        _il.Emit(IL.Stloc, _base);
        Reload();
        if (code.Any(i => Instruction.GetOp(i)
            is OpCode.GetGlobal or OpCode.SetGlobal or OpCode.GetUpval or OpCode.SetUpval or OpCode.Closure))
        {
            _il.Emit(IL.Ldarg_1);
            Call(nameof(CompiledOps.Closure));
            _il.Emit(IL.Stloc, _closure);
        }

        EmitEntries();
        for (var pc = 0; pc < code.Length; pc++)
        {
            _il.MarkLabel(_labels[pc]);
            EmitInstruction(pc, code[pc]);
            if (Instruction.HasDataWord(code[pc]))
            {
                pc++;   // the batch number: not an instruction, and nothing jumps to it
                _il.MarkLabel(_labels[pc]);
            }
        }

        foreach (var (start, pc) in _slow)
        {
            _il.MarkLabel(start);
            EmitSlow(pc, code[pc]);
        }

        // With the result on the IL stack.
        _il.MarkLabel(_exit);
        _il.Emit(IL.Ret);
    }

    private void EmitEntries()
    {
        if (!_entries.AsSpan(1).Contains(true))
        {
            return;
        }

        // A call enters at 0, so that is tested first.
        _il.Emit(IL.Ldarg_1);
        Call(nameof(CompiledOps.Pc));
        _il.Emit(IL.Brfalse, _labels[0]);
        _il.Emit(IL.Ldarg_1);
        Call(nameof(CompiledOps.Pc));
        var bad = _il.DefineLabel();
        _il.Emit(IL.Switch, [.. _entries.Select((entry, pc) => entry ? _labels[pc] : bad)]);
        _il.MarkLabel(bad);
        _il.Emit(IL.Ldarg_1);
        Call(nameof(CompiledOps.BadEntry));
        _il.Emit(IL.Ret);
    }

    private void EmitInstruction(int pc, uint i)
    {
        var a = Instruction.GetA(i);
        var b = Instruction.GetB(i);
        var c = Instruction.GetC(i);
        switch (Instruction.GetOp(i))
        {
            case OpCode.Move:
                Register(a);
                Register(b);
                Call(nameof(CompiledOps.Move));
                break;

            case OpCode.LoadK:
                Register(a);
                if (_proto.Constants[Instruction.GetBx(i)].TryGetNumber(out var number))
                {
                    _il.Emit(IL.Ldc_R8, number);
                    Call(nameof(CompiledOps.LoadNumber));
                }
                else
                {
                    Constant(Instruction.GetBx(i));
                    Call(nameof(CompiledOps.Move));
                }

                break;

            case OpCode.LoadBool:
                Register(a);
                Int(b != 0 ? 1 : 0);
                Call(nameof(CompiledOps.LoadBool));
                if (c != 0)
                {
                    _il.Emit(IL.Br, _labels[pc + 2]);
                }

                break;

            case OpCode.LoadNil:
                Register(a);
                Int(b - a + 1);
                Call(nameof(CompiledOps.LoadNil));
                break;

            case OpCode.GetUpval:
                Upvalue(a, b, nameof(CompiledOps.GetUpvalue));
                break;

            case OpCode.SetUpval:
                Upvalue(a, b, nameof(CompiledOps.SetUpvalue));
                break;

            case OpCode.GetGlobal:
                Global(pc, a, Instruction.GetBx(i), nameof(CompiledOps.GetGlobal));
                break;

            case OpCode.SetGlobal:
                Global(pc, a, Instruction.GetBx(i), nameof(CompiledOps.SetGlobal));
                break;

            case OpCode.GetTable:
                Index(pc, a, b, c);
                break;

            case OpCode.Self:
                Register(a + 1);
                Register(b);
                Call(nameof(CompiledOps.Move));
                Index(pc, a, b, c);
                break;

            case OpCode.SetTable:
                Register(a);
                RK(b);
                RK(c);
                Call(nameof(CompiledOps.SetTable));
                _il.Emit(IL.Brfalse, Slow(pc));
                break;

            case OpCode.NewTable:
                _il.Emit(IL.Ldarg_1);
                Register(a);
                Int((int)i);
                Call(nameof(CompiledOps.NewTable));
                break;

            case OpCode.Add:
                Arithmetic(pc, a, b, c, IL.Add);
                break;

            case OpCode.Sub:
                Arithmetic(pc, a, b, c, IL.Sub);
                break;

            case OpCode.Mul:
                Arithmetic(pc, a, b, c, IL.Mul);
                break;

            case OpCode.Div:
                Arithmetic(pc, a, b, c, IL.Div);
                break;

            case OpCode.Mod:
                Arithmetic(pc, a, b, c, IL.Call, nameof(CompiledOps.Mod));
                break;

            case OpCode.Pow:
                Arithmetic(pc, a, b, c, IL.Call, nameof(CompiledOps.Pow));
                break;

            case OpCode.Unm:
                Register(b);
                Call(nameof(CompiledOps.IsNumber));
                _il.Emit(IL.Brfalse, Slow(pc));
                Register(a);
                Number(b);
                _il.Emit(IL.Neg);
                Call(nameof(CompiledOps.LoadNumber));
                break;

            case OpCode.Not:
                Register(a);
                Register(b);
                Call(nameof(CompiledOps.Not));
                break;

            case OpCode.Len:
                Register(a);
                Register(b);
                Call(nameof(CompiledOps.Length));
                _il.Emit(IL.Brfalse, Slow(pc));
                break;

            case OpCode.Concat:
                Leaving(pc, i, nameof(CompiledOps.Concat));
                break;

            case OpCode.Jmp:
                if (a != 0)
                {
                    Close(a - 1);
                }

                _il.Emit(IL.Br, _labels[pc + 1 + Instruction.GetSBx(i)]);
                break;

            case OpCode.Eq when IsPlainConstant(b) != IsPlainConstant(c):
                RK(IsPlainConstant(b) ? c : b);
                RK(IsPlainConstant(b) ? b : c);
                Call(nameof(CompiledOps.EqualConstant));
                _il.Emit(a != 0 ? IL.Brfalse : IL.Brtrue, _labels[pc + 2]);
                break;

            // Skips the jump after it when the result isn't A. The unordered forms make a comparison with NaN false.
            case OpCode.Eq:
                Compare(pc, b, c, a != 0 ? IL.Bne_Un : IL.Beq);
                break;

            case OpCode.Lt:
                Compare(pc, b, c, a != 0 ? IL.Bge_Un : IL.Blt);
                break;

            case OpCode.Le:
                Compare(pc, b, c, a != 0 ? IL.Bgt_Un : IL.Ble);
                break;

            case OpCode.Test:
                Register(a);
                Call(nameof(CompiledOps.IsTruthy));
                _il.Emit(c != 0 ? IL.Brfalse : IL.Brtrue, _labels[pc + 2]);
                break;

            case OpCode.TestSet:
                Register(b);
                Call(nameof(CompiledOps.IsTruthy));
                _il.Emit(c != 0 ? IL.Brfalse : IL.Brtrue, _labels[pc + 2]);
                Register(a);
                Register(b);
                Call(nameof(CompiledOps.Move));
                break;

            case OpCode.Call:
                _il.Emit(IL.Ldarg_1);
                Int(a);
                Int(b);
                Int(c);
                Int(pc + 1);
                Call(nameof(CompiledOps.Call));
                LeaveUnlessReturned();
                break;

            case OpCode.TailCall:
                _il.Emit(IL.Ldarg_1);
                Int(a);
                Int(b);
                Int(pc + 1);
                Call(nameof(CompiledOps.TailCall));
                LeaveUnlessReturned();
                break;

            case OpCode.Return:
                _il.Emit(IL.Ldarg_1);
                Int(a);
                Int(b);
                Call(nameof(CompiledOps.Return));
                _il.Emit(IL.Ret);
                break;

            case OpCode.ForPrep:
                _il.Emit(IL.Ldarg_1);
                Int(a);
                Int(pc + 1);
                Call(nameof(CompiledOps.ForPrep));
                _il.Emit(IL.Br, _labels[pc + 1 + Instruction.GetSBx(i)]);
                break;

            case OpCode.ForLoop:
                Register(a);
                Call(nameof(CompiledOps.ForLoop));
                _il.Emit(IL.Brtrue, _labels[pc + 1 + Instruction.GetSBx(i)]);
                break;

            case OpCode.TForLoop:
            {
                var body = Interpreter.TakeJump(_proto.Code, pc + 1);
                _il.Emit(IL.Ldarg_1);
                Int((int)i);
                Int(pc + 1);
                Int(body);
                Call(nameof(CompiledOps.ForIn));
                LeaveIfLarger();
                _il.Emit(IL.Brtrue, _labels[body]);
                _il.Emit(IL.Br, _labels[pc + 2]);
                break;
            }

            case OpCode.SetList:
                _il.Emit(IL.Ldarg_1);
                Int(a);
                Int(b);
                Int(c != 0 ? c : (int)_proto.Code[pc + 1]);
                Call(nameof(CompiledOps.SetList));
                break;

            case OpCode.Close:
                Close(a);
                break;

            case OpCode.Closure:
                _il.Emit(IL.Ldarg_1);
                _il.Emit(IL.Ldloc, _closure);
                _il.Emit(IL.Ldloc, _base);
                Register(a);
                Int(Instruction.GetBx(i));
                Call(nameof(CompiledOps.NewClosure));
                break;

            case OpCode.VarArg:
                _il.Emit(IL.Ldarg_1);
                Int(a);
                Int(b);
                Int(pc + 1);
                Call(nameof(CompiledOps.VarArg));
                Reload();
                break;

            case OpCode.BAnd or OpCode.BOr or OpCode.BXor or OpCode.Shl or OpCode.Shr or OpCode.Sar or OpCode.BNot:
                _il.Emit(IL.Ldarg_1);
                Int((int)i);
                Int(pc + 1);
                _il.Emit(IL.Ldloc, _registers);
                _il.Emit(IL.Ldarg_0);
                Call(nameof(CompiledOps.Bits));
                break;

            default:
                throw new System.Diagnostics.UnreachableException($"Unknown opcode {Instruction.GetOp(i)}.");
        }
    }

    // What an instruction does when its fast path didn't apply, and then the way back to the next instruction.
    private void EmitSlow(int pc, uint i)
    {
        var op = Instruction.GetOp(i);
        if (op is OpCode.Eq or OpCode.Lt or OpCode.Le)
        {
            _il.Emit(IL.Ldarg_1);
            Int((int)i);
            Int(pc + 1);
            Call(nameof(CompiledOps.CompareSlow));
            LeaveIfLarger();
            _il.Emit(Instruction.GetA(i) != 0 ? IL.Brfalse : IL.Brtrue, _labels[pc + 2]);
        }
        else
        {
            Leaving(pc, i, op switch
            {
                OpCode.GetGlobal => nameof(CompiledOps.GetGlobalSlow),
                OpCode.SetGlobal => nameof(CompiledOps.SetGlobalSlow),
                OpCode.GetTable or OpCode.Self => nameof(CompiledOps.IndexSlow),
                OpCode.SetTable => nameof(CompiledOps.SetTableSlow),
                OpCode.Len => nameof(CompiledOps.LengthSlow),
                _ => nameof(CompiledOps.ArithSlow),
            });
        }

        _il.Emit(IL.Br, _labels[pc + 1]);
    }

    private Label Slow(int pc)
    {
        var label = _il.DefineLabel();
        _slow.Add((label, pc));
        return label;
    }

    // Calls a helper that takes the instruction, and leaves if it says so.
    private void Leaving(int pc, uint i, string helper)
    {
        _il.Emit(IL.Ldarg_1);
        Int((int)i);
        Int(pc + 1);
        Call(helper);
        LeaveUnlessReturned();
    }

    // The CompiledResult on the IL stack ends this function unless it is Returned, which is 0.
    private void LeaveUnlessReturned()
    {
        _il.Emit(IL.Dup);
        _il.Emit(IL.Brtrue, _exit);
        _il.Emit(IL.Pop);
        Reload();
    }

    // The same for a helper that returns 0 or 1 for a test's result, which stays on the IL stack.
    private void LeaveIfLarger()
    {
        _il.Emit(IL.Dup);
        Int(1);
        _il.Emit(IL.Bgt, _exit);
        Reload();
    }

    private void Upvalue(int a, int index, string helper)
    {
        Register(a);
        _il.Emit(IL.Ldloc, _closure);
        Int(index);
        Call(helper);
    }

    private void Global(int pc, int a, int name, string helper)
    {
        Register(a);
        _il.Emit(IL.Ldloc, _closure);
        Constant(name);
        Call(helper);
        _il.Emit(IL.Brfalse, Slow(pc));
    }

    private void Index(int pc, int a, int b, int c)
    {
        Register(a);
        Register(b);
        RK(c);
        Call(Instruction.IsConstant(c) && _proto.Constants[Instruction.ConstantIndex(c)].IsString
            ? nameof(CompiledOps.GetField)
            : nameof(CompiledOps.GetTable));
        _il.Emit(IL.Brfalse, Slow(pc));
    }

    private void Arithmetic(int pc, int a, int b, int c, System.Reflection.Emit.OpCode instruction, string? helper = null)
    {
        if (!TestNumbers(pc, b, c))
        {
            return;
        }

        Register(a);
        Number(b);
        Number(c);
        if (helper is null)
        {
            _il.Emit(instruction);
        }
        else
        {
            Call(helper);
        }

        Call(nameof(CompiledOps.LoadNumber));
    }

    private void Compare(int pc, int b, int c, System.Reflection.Emit.OpCode skip)
    {
        if (TestNumbers(pc, b, c))
        {
            Number(b);
            Number(c);
            _il.Emit(skip, _labels[pc + 2]);
        }
    }

    // Goes to the slow path unless both operands are numbers. Returns false if a constant already says so.
    private bool TestNumbers(int pc, int b, int c)
    {
        var slow = Slow(pc);
        if (IsPlainConstant(b) || IsPlainConstant(c))
        {
            _il.Emit(IL.Br, slow);
            return false;
        }

        foreach (var x in b == c ? [b] : (int[])[b, c])
        {
            if (!Instruction.IsConstant(x))
            {
                Register(x);
                Call(nameof(CompiledOps.IsNumber));
                _il.Emit(IL.Brfalse, slow);
            }
        }

        return true;
    }

    // A constant that isn't a number.
    private bool IsPlainConstant(int rk) =>
        Instruction.IsConstant(rk) && !_proto.Constants[Instruction.ConstantIndex(rk)].IsNumber;

    // The number that an operand, tested before, holds.
    private void Number(int rk)
    {
        if (Instruction.IsConstant(rk))
        {
            _il.Emit(IL.Ldc_R8, _proto.Constants[Instruction.ConstantIndex(rk)].AsNumber());
            return;
        }

        Register(rk);
        Call(nameof(CompiledOps.Number));
    }

    private void Close(int register)
    {
        _il.Emit(IL.Ldarg_1);
        _il.Emit(IL.Ldloc, _base);
        Int(register);
        _il.Emit(IL.Add);
        Call(nameof(CompiledOps.Close));
    }

    // The verifier has bounded every register by the frame's size, and the frame has that many slots (engine R12).
    private void Register(int register)
    {
        _il.Emit(IL.Ldloc, _registers);
        if (register != 0)
        {
            Int(register * ValueSize);
            _il.Emit(IL.Add);
        }
    }

    private void Constant(int index)
    {
        _il.Emit(IL.Ldarg_0);
        Int(index);
        Call(nameof(CompiledOps.Constant));
    }

    private void RK(int x)
    {
        if (Instruction.IsConstant(x))
        {
            Constant(Instruction.ConstantIndex(x));
        }
        else
        {
            Register(x);
        }
    }

    private void Reload()
    {
        _il.Emit(IL.Ldarg_1);
        _il.Emit(IL.Ldloc, _base);
        Call(nameof(CompiledOps.Registers));
        _il.Emit(IL.Stloc, _registers);
    }

    private void Int(int value) => _il.Emit(IL.Ldc_I4, value);

    private void Call(string helper) =>
        _il.Emit(IL.Call, Ops.GetMethod(helper) ?? throw new MissingMethodException(nameof(CompiledOps), helper));
}
