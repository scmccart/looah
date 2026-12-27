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
/// The method's arguments are the function's <see cref="CompiledData"/>, which the delegate is bound to, and the thread. Its locals:
/// the frame's base; a reference to register 0, taken again after everything that can move the stack; what the last helper
/// returned; and the closure, if an instruction needs it.
/// <para>
/// Code for threads with a count hook also counts (compile-under-count-hook D2 and D3). A segment, instructions that run
/// from the first to the last without a jump in or out, takes its length from the countdown at its start. Whoever can see
/// the countdown must find it exact, so what always calls such code ends a segment, and a slow path in the middle of one
/// gives the rest back first.
/// </para>
/// </remarks>
[RequiresDynamicCode("Compiles Lua functions with DynamicMethod.")]
internal sealed class Emitter
{
    private static readonly int ValueSize = Unsafe.SizeOf<LuaValue>();

    private static readonly Dictionary<string, MethodInfo> Ops =
        typeof(CompiledOps).GetMethods(BindingFlags.Public | BindingFlags.Static).ToDictionary(m => m.Name);

    private readonly LuaProto _proto;
    private readonly DynamicMethod _method;
    private readonly CountingIL _il;
    private readonly LocalBuilder _base;
    private readonly LocalBuilder _registers;
    private readonly LocalBuilder _closure;

    // What a helper returned, while it is tested. One local, where a dup would make a new one for the JIT each time.
    private readonly LocalBuilder _result;

    // Where to go to run from a pc on. In code that counts, the rest of its segment is paid for there.
    private readonly Label[] _labels;
    private readonly Label _exit;

    // Code that counts: for each pc, how many instructions its segment has from there on, and whether it is the first.
    // Null in other code.
    private readonly int[]? _rest;
    private readonly bool[] _heads = [];

    // Code that counts: where an instruction in the middle of its segment starts, once it is paid for.
    private readonly Label[] _paid = [];

    // Code that counts: where to leave when a segment, or the rest of one, can't be paid for.
    private readonly List<(Label Start, int Pc)> _due = [];

    private static readonly FieldInfo Countdown =
        typeof(LuaThread).GetField(nameof(LuaThread.HookCountdown), BindingFlags.NonPublic | BindingFlags.Instance)!;

    // Where a saved frame can go on (add-il-tier D2): the start, the targets of jumps back, and what follows an instruction
    // that can leave. There a block starts in any case, so an entry costs a place in the switch.
    private readonly bool[] _entries;

    // The slow paths, put after the function's code so that the fast paths follow each other.
    private readonly List<(Label Start, int Pc)> _slow = [];

    // How many instructions of a function have the fast path for a field or a global. The JIT keeps the first 1,024 locals
    // in registers, its own among them, and every fast path adds some. With all 700 globals that fit in a function, its
    // frame took 13 KB, which it clears at each call.
    private const int MaxInlineSites = 128;

    // The index of the FieldSite of each instruction that has one, by pc.
    private readonly Dictionary<int, int> _sites = [];

    private Emitter(LuaProto proto, bool counting)
    {
        _proto = proto;
        if (counting)
        {
            (_heads, _rest) = Segments(proto.Code);
        }

        _method = new DynamicMethod(
            "lua:" + proto.LineDefined, typeof(CompiledResult), [typeof(CompiledData), typeof(LuaThread)], typeof(Emitter).Module, skipVisibility: true);
        _il = new CountingIL(_method.GetILGenerator((proto.Code.Length * 48) + 128));
        _base = _il.DeclareLocal(typeof(int));
        _registers = _il.DeclareLocal(typeof(LuaValue).MakeByRefType());
        _closure = _il.DeclareLocal(typeof(LuaClosure));
        _result = _il.DeclareLocal(typeof(int));
        _labels = Labels();
        if (counting)
        {
            _paid = Labels();
        }

        _exit = _il.DefineLabel();
        _entries = new bool[proto.Code.Length];

        Label[] Labels() => [.. proto.Code.Select(_ => _il.DefineLabel())];
    }

    // Divides a function into segments (compile-under-count-hook D2). What remains of its segment is 0 for a word that needs no
    // code: a batch number after SETLIST, and a JMP after a test, which goes on past it, that nothing else jumps to.
    private static (bool[] Heads, int[] Remaining) Segments(uint[] code)
    {
        // One more, for what "follows" the last instruction.
        var heads = new bool[code.Length + 1];
        heads[0] = heads[^1] = true;
        for (var pc = 0; pc < code.Length; pc = Next(pc))
        {
            var i = code[pc];
            switch (Instruction.GetOp(i))
            {
                case OpCode.Jmp or OpCode.ForPrep or OpCode.ForLoop:
                    heads[Interpreter.TakeJump(code, pc)] = true;
                    break;

                case var op when Instruction.IsTest(op):
                    heads[pc + 2] = heads[Interpreter.TakeJump(code, pc + 1)] = true;
                    pc++;   // the JMP
                    continue;

                case OpCode.LoadBool when Instruction.GetC(i) != 0:
                    heads[pc + 2] = true;
                    break;

                // These always call what can call, throw or charge memory.
                case OpCode.Call or OpCode.TailCall or OpCode.Return or OpCode.Concat or OpCode.NewTable or OpCode.SetList
                    or OpCode.Closure or OpCode.VarArg:
                    break;

                default:
                    continue;
            }

            heads[Next(pc)] = true;
        }

        // From each head on, to a test or the next head: the first of n instructions has n, the last 1.
        var remaining = new int[code.Length];
        for (var head = 0; head < code.Length;)
        {
            var length = 0;
            var end = head;
            bool test;
            do
            {
                length++;
                test = Instruction.IsTest(Instruction.GetOp(code[end]));
                end = Next(end);
            }
            while (!test && !heads[end]);

            for (var pc = head; pc < end; pc = Next(pc))
            {
                remaining[pc] = length--;
            }

            head = heads[end] ? end : end + 1;
        }

        return (heads, remaining);

        int Next(int pc) => Instruction.HasDataWord(code[pc]) ? pc + 2 : pc + 1;
    }

    /// <summary>
    /// Compiles <paramref name="proto"/>, for threads without a hook, or with a count hook if <paramref name="counting"/>.
    /// The .NET JIT runs in here too, so that the engine's thread doesn't wait for it when another thread calls this.
    /// Returns null for a function that comes out too large for the JIT to optimize.
    /// </summary>
    public static CompiledFunction? Compile(LuaProto proto, bool counting, out bool[] entries)
    {
        var emitter = new Emitter(proto, counting);
        emitter.Emit();
        entries = emitter._entries;
        if (!emitter._il.IsOptimizable)
        {
            return null;
        }

        var data = new CompiledData(proto.Constants, emitter._sites.Count);
        var function = (CompiledFunction)emitter._method.CreateDelegate(typeof(CompiledFunction), data);
        RuntimeHelpers.PrepareDelegate(function);   // or the JIT would run at the first call
        return function;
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

        // A call enters at 0. The other entries are known once the code is emitted.
        var elsewhere = _il.DefineLabel();
        _il.Emit(IL.Ldarg_1);
        Call(nameof(CompiledOps.Pc));
        _il.Emit(IL.Brtrue, elsewhere);
        _entries[0] = true;
        for (var pc = 0; pc < code.Length; pc++)
        {
            if (_rest is not null && _rest[pc] == 0)
            {
                continue;
            }

            var head = _rest is null || _heads[pc];
            _il.MarkLabel(head ? _labels[pc] : _paid[pc]);
            if (_rest is not null && head)
            {
                Pay(pc);
            }

            EmitInstruction(pc, code[pc]);
            if (_rest is not null && IsTest(code[pc]))
            {
                var next = PcAfterTest(pc);
                _entries[next] |= next <= pc + 1;   // as in Jump
                _il.Emit(IL.Br, _labels[next]);
            }

            if (Instruction.HasDataWord(code[pc]))
            {
                pc++;   // the batch number: not an instruction, and nothing jumps to it
            }
        }

        foreach (var (start, pc) in _slow)
        {
            _il.MarkLabel(start);
            EmitSlow(pc, code[pc]);
        }

        if (_rest is not null)
        {
            // What follows a slow path is an entry, so these are all the places in the middle that anything goes to.
            for (var pc = 0; pc < code.Length; pc++)
            {
                if (_entries[pc] && !_heads[pc])
                {
                    // A call, where Pay would add blocks, of which the JIT optimizes a limited number.
                    _il.MarkLabel(_labels[pc]);
                    CallWithThread(nameof(CompiledOps.PayRest), pc, _rest[pc]);
                    _il.Emit(IL.Stloc, _result);
                    _il.Emit(IL.Ldloc, _result);
                    _il.Emit(IL.Brfalse, _paid[pc]);
                    _il.Emit(IL.Br, _exit);
                }
            }

            foreach (var (start, pc) in _due)
            {
                _il.MarkLabel(start);
                CallWithThread(nameof(CompiledOps.Due), pc);
                _il.Emit(IL.Ret);
            }
        }

        _il.MarkLabel(_exit);
        _il.Emit(IL.Ldloc, _result);
        _il.Emit(IL.Ret);

        _il.MarkLabel(elsewhere);
        _il.Emit(IL.Ldarg_1);
        Call(nameof(CompiledOps.Pc));
        var bad = _il.DefineLabel();
        _il.Emit(IL.Switch, [.. _entries.Select((entry, pc) => entry ? _labels[pc] : bad)]);
        _il.MarkLabel(bad);
        _il.Emit(IL.Ldarg_1);
        Call(nameof(CompiledOps.BadEntry));
        _il.Emit(IL.Ret);
    }

    // Takes the rest of the segment from the countdown, or leaves if an event comes in it: when it would get to 0.
    private void Pay(int pc)
    {
        var due = _il.DefineLabel();
        _due.Add((due, pc));
        _il.Emit(IL.Ldarg_1);
        _il.Emit(IL.Ldfld, Countdown);
        Int(_rest![pc]);
        _il.Emit(IL.Ble, due);
        AddToCountdown(-_rest[pc]);
    }

    private void AddToCountdown(int count)
    {
        _il.Emit(IL.Ldarg_1);
        _il.Emit(IL.Ldarg_1);
        _il.Emit(IL.Ldfld, Countdown);
        Int(count);
        _il.Emit(IL.Add);
        _il.Emit(IL.Stfld, Countdown);
    }

    // A test but for TFORLOOP, whose helper takes the JMP in any code.
    private static bool IsTest(uint i) => Instruction.GetOp(i) is var op && op != OpCode.TForLoop && Instruction.IsTest(op);

    // Where a test that didn't skip the JMP after it goes on. In the hooked loop it takes the JMP, which then isn't an
    // instruction to count (compile-under-count-hook D4).
    private int PcAfterTest(int pc) => _rest is null ? pc + 1 : Interpreter.TakeJump(_proto.Code, pc + 1);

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
                Global(pc, a, Instruction.GetBx(i), store: false);
                break;

            case OpCode.SetGlobal:
                Global(pc, a, Instruction.GetBx(i), store: true);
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
                SetIndex(pc, a, b, c);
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
                Arithmetic(pc, a, b, c, null, nameof(CompiledOps.Mod));
                break;

            case OpCode.Pow:
                Arithmetic(pc, a, b, c, null, nameof(CompiledOps.Pow));
                break;

            case OpCode.Unm:
                Unary(pc, a, b, () => _il.Emit(IL.Neg));
                break;

            case OpCode.BNot:
                Unary(pc, a, b, () => Call(nameof(CompiledOps.BNot)));
                break;

            case OpCode.BAnd:
                Arithmetic(pc, a, b, c, null, nameof(CompiledOps.BAnd));
                break;

            case OpCode.BOr:
                Arithmetic(pc, a, b, c, null, nameof(CompiledOps.BOr));
                break;

            case OpCode.BXor:
                Arithmetic(pc, a, b, c, null, nameof(CompiledOps.BXor));
                break;

            case OpCode.Shl:
                Arithmetic(pc, a, b, c, null, nameof(CompiledOps.Shl));
                break;

            case OpCode.Shr:
                Arithmetic(pc, a, b, c, null, nameof(CompiledOps.Shr));
                break;

            case OpCode.Sar:
                Arithmetic(pc, a, b, c, null, nameof(CompiledOps.Sar));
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

                Jump(IL.Br, pc, i);
                break;

            case OpCode.Eq when IsPlainConstant(b) != IsPlainConstant(c):
            {
                var (value, constant) = IsPlainConstant(b) ? (c, b) : (b, c);
                RK(value);
                if (_proto.Constants[Instruction.ConstantIndex(constant)].IsNil)
                {
                    Call(nameof(CompiledOps.IsNil));
                }
                else
                {
                    RK(constant);
                    Call(nameof(CompiledOps.EqualConstant));
                }

                _il.Emit(a != 0 ? IL.Brfalse : IL.Brtrue, _labels[pc + 2]);
                break;
            }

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
                CallWithThread(_rest is null ? nameof(CompiledOps.Call) : nameof(CompiledOps.CallCounting), a, b, c, pc + 1);
                LeaveUnlessReturned(pc + 1);
                break;

            case OpCode.TailCall:
                CallWithThread(nameof(CompiledOps.TailCall), a, b, pc + 1, _rest is null ? 0 : 1);
                LeaveUnlessReturned(pc + 1);
                break;

            case OpCode.Return:
                CallWithThread(nameof(CompiledOps.Return), a, b);
                _il.Emit(IL.Ret);
                break;

            case OpCode.ForPrep:
                CallWithThread(nameof(CompiledOps.ForPrep), a, pc + 1);
                Jump(IL.Br, pc, i);
                break;

            case OpCode.ForLoop:
                Register(a);
                Call(nameof(CompiledOps.ForLoop));
                Jump(IL.Brtrue, pc, i);
                break;

            case OpCode.TForLoop:
            {
                var body = Interpreter.TakeJump(_proto.Code, pc + 1);
                CallWithThread(nameof(CompiledOps.ForIn), (int)i, pc + 1, body);
                LeaveIfLarger(body, pc + 2);
                _il.Emit(IL.Brtrue, _labels[body]);
                _il.Emit(IL.Br, _labels[pc + 2]);
                break;
            }

            case OpCode.SetList:
                CallWithThread(nameof(CompiledOps.SetList), a, b, c != 0 ? c : (int)_proto.Code[pc + 1]);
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
                CallWithThread(nameof(CompiledOps.VarArg), a, b, pc + 1);
                Reload();
                break;

            default:
                throw new System.Diagnostics.UnreachableException($"Unknown opcode {Instruction.GetOp(i)}.");
        }
    }

    // What an instruction does when its fast path didn't apply, and then the way back to the next instruction.
    private void EmitSlow(int pc, uint i)
    {
        if (IsTest(i))
        {
            CallWithThread(nameof(CompiledOps.CompareSlow), (int)i, pc + 1, _rest is null ? 0 : 1);
            LeaveIfLarger(PcAfterTest(pc), pc + 2);
            _il.Emit(Instruction.GetA(i) != 0 ? IL.Brfalse : IL.Brtrue, _labels[pc + 2]);
            _il.Emit(IL.Br, _labels[PcAfterTest(pc)]);
            return;
        }

        if (_rest is not null && _rest[pc] > 1)
        {
            AddToCountdown(_rest[pc] - 1);   // what comes next pays for itself again
        }

        EmitHelper(pc, i);
        _il.Emit(IL.Br, _labels[pc + 1]);
    }

    // Calls the helper that does all of an instruction.
    private void EmitHelper(int pc, uint i)
    {
        var hasSite = _sites.ContainsKey(pc);
        Leaving(pc, i, Instruction.GetOp(i) switch
        {
            OpCode.GetGlobal => nameof(CompiledOps.GetGlobalSlow),
            OpCode.SetGlobal => nameof(CompiledOps.SetGlobalSlow),
            OpCode.GetTable or OpCode.Self => hasSite ? nameof(CompiledOps.GetFieldSlow) : nameof(CompiledOps.IndexSlow),
            OpCode.SetTable => hasSite ? nameof(CompiledOps.SetFieldSlow)
                : _rest is null ? nameof(CompiledOps.SetTableSlow)
                : nameof(CompiledOps.SetTableSlowCounting),
            OpCode.Len => nameof(CompiledOps.LengthSlow),
            OpCode.BAnd or OpCode.BOr or OpCode.BXor or OpCode.Shl or OpCode.Shr or OpCode.Sar or OpCode.BNot =>
                nameof(CompiledOps.BitsSlow),
            _ => nameof(CompiledOps.ArithSlow),
        });
    }

    private Label Slow(int pc)
    {
        var label = _il.DefineLabel();
        _slow.Add((label, pc));
        return label;
    }

    // Calls a helper that takes the instruction, and its site if it has one, and leaves if it says so.
    private void Leaving(int pc, uint i, string helper)
    {
        _il.Emit(IL.Ldarg_1);
        Int((int)i);
        Int(pc + 1);
        if (_sites.TryGetValue(pc, out var site))
        {
            _il.Emit(IL.Ldarg_0);
            Int(site);
        }

        Call(helper);
        LeaveUnlessReturned(pc + 1);
    }

    // The jump of an instruction with an sBx. The interpreter enters at the target of one that goes back.
    private void Jump(System.Reflection.Emit.OpCode op, int pc, uint i)
    {
        var target = pc + 1 + Instruction.GetSBx(i);
        _entries[target] |= target <= pc;
        _il.Emit(op, _labels[target]);
    }

    // The CompiledResult on the IL stack ends this function unless it is Returned, which is 0. The frame goes on at next.
    private void LeaveUnlessReturned(int next)
    {
        _entries[next] = true;
        _il.Emit(IL.Stloc, _result);
        _il.Emit(IL.Ldloc, _result);
        _il.Emit(IL.Brtrue, _exit);
        Reload();
    }

    // The same for a helper that returns 0 or 1 for a test's result, which stays on the IL stack. The frame goes on at
    // either place.
    private void LeaveIfLarger(int next, int other)
    {
        _entries[next] = _entries[other] = true;
        _il.Emit(IL.Stloc, _result);
        _il.Emit(IL.Ldloc, _result);
        Int(1);
        _il.Emit(IL.Bgt, _exit);
        Reload();
        _il.Emit(IL.Ldloc, _result);
    }

    private void Upvalue(int a, int index, string helper)
    {
        Register(a);
        _il.Emit(IL.Ldloc, _closure);
        Int(index);
        Call(helper);
    }

    private void Global(int pc, int a, int name, bool store)
    {
        if (!TakeSite(pc))
        {
            return;
        }

        if (store)
        {
            _il.Emit(IL.Ldarg_1);
        }

        Register(a);
        _il.Emit(IL.Ldloc, _closure);
        Constant(name);
        Site(pc);
        Call(store ? nameof(CompiledOps.SetGlobal) : nameof(CompiledOps.GetGlobal));
        _il.Emit(IL.Brfalse, Slow(pc));
    }

    private void Index(int pc, int a, int b, int c)
    {
        var named = IsStringConstant(c);
        if (named && !TakeSite(pc))
        {
            return;
        }

        Register(a);
        Register(b);
        SiteOrKey(pc, named, c);
        Call(named ? nameof(CompiledOps.GetField) : nameof(CompiledOps.GetTable));
        _il.Emit(IL.Brfalse, Slow(pc));
    }

    private void SetIndex(int pc, int a, int b, int c)
    {
        var named = IsStringConstant(b);
        if (named && !TakeSite(pc))
        {
            return;
        }

        if (named)
        {
            _il.Emit(IL.Ldarg_1);
        }

        Register(a);
        SiteOrKey(pc, named, b);
        RK(c);
        Call(named ? nameof(CompiledOps.SetField) : _rest is null ? nameof(CompiledOps.SetTable) : nameof(CompiledOps.SetItem));
        _il.Emit(IL.Brfalse, Slow(pc));
    }

    private void SiteOrKey(int pc, bool named, int key)
    {
        if (named)
        {
            Site(pc);
        }
        else
        {
            RK(key);
        }
    }

    // Gives the instruction a FieldSite. Returns false if the function has too many for another fast path, and the
    // instruction is a call of its helper, which looks at the site too.
    private bool TakeSite(int pc)
    {
        _sites[pc] = _sites.Count;
        if (_sites.Count <= MaxInlineSites)
        {
            return true;
        }

        if (_rest is null)
        {
            EmitHelper(pc, _proto.Code[pc]);
        }
        else
        {
            _il.Emit(IL.Br, Slow(pc));   // as any slow path, for the countdown
        }

        return false;
    }

    private void Unary(int pc, int a, int b, Action operation)
    {
        Register(b);
        Call(nameof(CompiledOps.IsNumber));
        _il.Emit(IL.Brfalse, Slow(pc));
        Register(a);
        Number(b);
        operation();
        Call(nameof(CompiledOps.LoadNumber));
    }

    // Emits the instruction, or a call of the helper, on the operands' numbers.
    private void Arithmetic(int pc, int a, int b, int c, System.Reflection.Emit.OpCode? instruction, string helper = "")
    {
        if (!TestNumbers(pc, b, c))
        {
            return;
        }

        Register(a);
        Number(b);
        Number(c);
        if (instruction is { } operation)
        {
            _il.Emit(operation);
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

    private bool IsStringConstant(int rk) =>
        Instruction.IsConstant(rk) && _proto.Constants[Instruction.ConstantIndex(rk)].IsString;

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

    // The instruction's own FieldSite.
    private void Site(int pc)
    {
        _il.Emit(IL.Ldarg_0);
        Int(_sites[pc]);
        Call(nameof(CompiledOps.Site));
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

    private void Call(string helper) => _il.Emit(IL.Call, Ops[helper]);

    // Calls a helper that takes the thread and then integers.
    private void CallWithThread(string helper, params ReadOnlySpan<int> arguments)
    {
        _il.Emit(IL.Ldarg_1);
        foreach (var argument in arguments)
        {
            Int(argument);
        }

        Call(helper);
    }
}
