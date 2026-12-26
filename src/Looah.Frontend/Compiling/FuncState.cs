using Looah.Frontend.Diagnostics;
using Looah.Frontend.Ir;
using Looah.Frontend.Syntax;

namespace Looah.Frontend.Compiling;

/// <summary>
/// One function being compiled: its code so far, constants, registers and pending jumps, and the operations on
/// <see cref="ExpDesc"/> that turn expressions into instructions. The algorithms are Lua 5.1's (jump lists patched
/// in place, relocatable results, constant folding as far as PUC-Rio goes), so the IR matches PUC-Rio's bytecode.
/// </summary>
internal sealed class FuncState
{
    /// <summary>The most registers a function may use (MAXSTACK).</summary>
    public const int MaxStack = 250;

    /// <summary>Marks an open result count.</summary>
    public const int MultipleReturns = -1;

    private const int NoRegister = Instruction.MaxA;

    private readonly List<uint> _code = [];
    private readonly List<int> _lines = [];
    private readonly List<LuaConstant> _constants = [];
    private readonly Dictionary<ConstantKey, int> _constantIndex = [];
    private readonly List<Proto> _protos = [];
    private readonly int[] _startPc;
    private readonly int[] _endPc;
    private readonly int[] _labelPcs;   // each label's position, by id
    private readonly int[] _gotoPcs;    // the pc of each goto's JMP, by id
    private int[] _actVar = new int[16];   // grows up to the 200-local limit
    private Dictionary<string, int>? _nameConstants;
    private readonly bool _chunkHasDirectives;
    private int _lastTarget = -1;

    public FuncState(FunctionNode node, bool chunkHasDirectives)
    {
        Node = node;
        _chunkHasDirectives = chunkHasDirectives;
        _startPc = new int[node.LocalNames.Length];
        _endPc = new int[node.LocalNames.Length];
        _labelPcs = node.LabelCount == 0 ? [] : new int[node.LabelCount];
        _gotoPcs = node.Gotos.Length == 0 ? [] : new int[node.Gotos.Length];
        MaxStackSize = 2;   // registers 0 and 1 are always valid
    }

    public FunctionNode Node { get; }

    /// <summary>The line the next instruction gets: PUC-Rio's <c>lastline</c>, set by the compiler as it walks the tree.</summary>
    public int Line { get; set; }

    /// <summary>The first free register.</summary>
    public int FreeReg { get; set; }

    /// <summary>The number of active locals, which occupy the registers below it.</summary>
    public int NActVars { get; private set; }

    public int MaxStackSize { get; private set; }

    /// <summary>Jumps to the next instruction, patched when it is emitted.</summary>
    public int Jpc { get; private set; } = ExpDesc.NoJump;

    public int Pc => _code.Count;

    public BlockState? Block { get; set; }

    public int ProtoCount => _protos.Count;

    public Proto Build()
    {
        var locals = new LocalVarInfo[Node.LocalNames.Length];
        for (var i = 0; i < locals.Length; i++)
        {
            locals[i] = new LocalVarInfo(Node.LocalNames[i], _startPc[i], _endPc[i]);
        }

        // Without directives the lines go up from the first to the last. LuaJIT gives the smallest and largest.
        var (first, last) = (Node.LineDefined, Node.LastLineDefined);
        if (Node is { HasDirectives: true, IsMain: false })
        {
            (first, last) = (Math.Min(first, last), Math.Max(first, last));
            foreach (var line in _lines)
            {
                (first, last) = (Math.Min(first, line), Math.Max(last, line));
            }
        }

        return new Proto(
            Node.Source, Node.IsMain, first, last, Node.NumParams, Node.Varargs, MaxStackSize,
            [.. _code], [.. _lines], [.. _constants], [.. _protos], [.. Node.Upvalues], locals);
    }

    public void AddProto(Proto proto)
    {
        if (_protos.Count >= Instruction.MaxBx)
        {
            throw Overflow(LuaDiagnosticKind.ConstantTableOverflow);
        }

        _protos.Add(proto);
    }

    // ---- Locals ----

    public void ActivateLocals(int firstLocal, int count)
    {
        if (NActVars + count > _actVar.Length)
        {
            Array.Resize(ref _actVar, Math.Max(_actVar.Length * 2, NActVars + count));
        }

        for (var i = 0; i < count; i++)
        {
            _actVar[NActVars + i] = firstLocal + i;
            _startPc[firstLocal + i] = Pc;
        }

        NActVars += count;
    }

    /// <summary>Moves the start of the most recently activated local to the current instruction.</summary>
    public void RestartLastLocal() => _startPc[_actVar[NActVars - 1]] = Pc;

    public void RemoveVars(int toLevel)
    {
        while (NActVars > toLevel)
        {
            _endPc[_actVar[--NActVars]] = Pc;
        }
    }

    // ---- Emitting ----

    public int Code(uint instruction)
    {
        DischargeJpc();
        _code.Add(instruction);
        _lines.Add(Line);
        return _code.Count - 1;
    }

    public int CodeAbc(OpCode op, int a, int b, int c) => Code(Instruction.CreateAbc(op, a, b, c));

    public int CodeABx(OpCode op, int a, int bx) => Code(Instruction.CreateABx(op, a, bx));

    public int CodeAsBx(OpCode op, int a, int sbx) => Code(Instruction.CreateAsBx(op, a, sbx));

    public uint GetCode(int pc) => _code[pc];

    public void SetCode(int pc, uint instruction) => _code[pc] = instruction;

    /// <summary>Gives the last instruction another line.</summary>
    public void FixLine(int line) => _lines[_lines.Count - 1] = line;

    public void Nil(int from, int n)
    {
        if (Pc > _lastTarget)
        {
            if (Pc == 0)
            {
                if (from >= NActVars)
                {
                    return;   // registers are nil at the start of a function
                }
            }
            else
            {
                var previous = _code[Pc - 1];
                if (Instruction.GetOp(previous) == OpCode.LoadNil)
                {
                    var pfrom = Instruction.GetA(previous);
                    var pto = Instruction.GetB(previous);
                    if (pfrom <= from && from <= pto + 1)
                    {
                        if (from + n - 1 > pto)
                        {
                            _code[Pc - 1] = Instruction.WithB(previous, from + n - 1);
                        }

                        return;
                    }
                }
            }
        }

        CodeAbc(OpCode.LoadNil, from, from + n - 1, 0);
    }

    public int Jump()
    {
        var jpc = Jpc;
        Jpc = ExpDesc.NoJump;
        var j = CodeAsBx(OpCode.Jmp, 0, ExpDesc.NoJump);
        Concat(ref j, jpc);
        return j;
    }

    /// <summary>
    /// Emits a <c>goto</c>'s JMP, whose A closes upvalues when it isn't 0 (add-luajit-extensions D2). Unlike
    /// <see cref="Jump"/>, it doesn't take over the pending jumps to here: they are patched to land on it, so that only
    /// this JMP ever has a close level, and the JMP after a test never does.
    /// </summary>
    /// <param name="id">The goto's id in <see cref="FunctionNode.Gotos"/>.</param>
    public void Goto(int id) => _gotoPcs[id] = CodeAsBx(OpCode.Jmp, Node.Gotos[id].Close, ExpDesc.NoJump);

    /// <summary>Puts consecutive labels at the current position, a jump target that no LOADNIL merges across.</summary>
    public void Label(int firstId, int count) => _labelPcs.AsSpan(firstId, count).Fill(GetLabel());

    /// <summary>Points every <c>goto</c>'s JMP at its label, once the function's code is complete.</summary>
    public void PatchGotos()
    {
        for (var i = 0; i < _gotoPcs.Length; i++)
        {
            FixJump(_gotoPcs[i], _labelPcs[Node.Gotos[i].Label]);
        }
    }

    /// <summary>
    /// Leaves a chain with <c>?.</c> if the value in <paramref name="register"/> is nil, adding the jump to
    /// <paramref name="exits"/>. Equality with nil runs no metamethod: 5.1 looks for one only for two values of a type.
    /// </summary>
    public void ExitIfNil(int register, ref int exits)
    {
        Prepend(ref exits, JumpOnNil(register, isNil: true));
    }

    /// <summary>Points the jumps of a chain with <c>?.</c> here.</summary>
    public void PatchExits(int exits)
    {
        if (exits != ExpDesc.NoJump)
        {
            PatchToHere(exits);
        }
    }

    /// <summary>
    /// Ends a chain with <c>?.</c>, whose <paramref name="exits"/> jump with nil in the register its value goes to. If it
    /// ends in a call, how many results it gives is still open.
    /// </summary>
    public void EndSafeChain(ref ExpDesc e, int exits)
    {
        if (e.Kind == ExpKind.Call)
        {
            e.Kind = ExpKind.SafeCall;
            e.Aux = exits;
        }
        else
        {
            ToNextRegister(ref e);
            PatchToHere(exits);
        }
    }

    // Tests a register, which is freed for what comes after the jump if it is a temporary one. The runtime's
    // LuaErrors.LastSetter recognises these two instructions, to name variables in errors: change them together.
    private int JumpOnNil(int register, bool isNil)
    {
        var nil = ExpDesc.Of(ExpKind.Nil);
        var operand = ToRK(ref nil);
        FreeExp(ref nil);
        return CondJump(OpCode.Eq, isNil ? 1 : 0, register, operand);
    }

    public void Ret(int first, int nret) => CodeAbc(OpCode.Return, first, nret + 1, 0);

    private int CondJump(OpCode op, int a, int b, int c)
    {
        CodeAbc(op, a, b, c);
        return Jump();
    }

    private void FixJump(int pc, int dest)
    {
        var offset = dest - (pc + 1);
        if (Math.Abs(offset) > Instruction.MaxSBx)
        {
            throw Overflow(LuaDiagnosticKind.ControlStructureTooLong);
        }

        _code[pc] = Instruction.WithSBx(_code[pc], offset);
    }

    /// <summary>Marks the current position as a jump target, which stops <see cref="Nil"/> merging across it.</summary>
    public int GetLabel()
    {
        _lastTarget = Pc;
        return Pc;
    }

    private int GetJump(int pc)
    {
        var offset = Instruction.GetSBx(_code[pc]);
        return offset == ExpDesc.NoJump ? ExpDesc.NoJump : pc + 1 + offset;
    }

    private int JumpControl(int pc) => pc >= 1 && IsTest(Instruction.GetOp(_code[pc - 1])) ? pc - 1 : pc;

    private static bool IsTest(OpCode op) =>
        op is OpCode.Eq or OpCode.Lt or OpCode.Le or OpCode.Test or OpCode.TestSet or OpCode.TForLoop;

    private bool NeedValue(int list)
    {
        for (; list != ExpDesc.NoJump; list = GetJump(list))
        {
            if (Instruction.GetOp(_code[JumpControl(list)]) != OpCode.TestSet)
            {
                return true;
            }
        }

        return false;
    }

    private bool PatchTestReg(int node, int reg)
    {
        var index = JumpControl(node);
        var i = _code[index];
        if (Instruction.GetOp(i) != OpCode.TestSet)
        {
            return false;
        }

        _code[index] = reg != NoRegister && reg != Instruction.GetB(i)
            ? Instruction.WithA(i, reg)
            : Instruction.CreateAbc(OpCode.Test, Instruction.GetB(i), 0, Instruction.GetC(i));
        return true;
    }

    private void RemoveValues(int list)
    {
        for (; list != ExpDesc.NoJump; list = GetJump(list))
        {
            PatchTestReg(list, NoRegister);
        }
    }

    private void PatchListAux(int list, int valueTarget, int reg, int defaultTarget)
    {
        while (list != ExpDesc.NoJump)
        {
            var next = GetJump(list);
            FixJump(list, PatchTestReg(list, reg) ? valueTarget : defaultTarget);
            list = next;
        }
    }

    private void DischargeJpc()
    {
        PatchListAux(Jpc, Pc, NoRegister, Pc);
        Jpc = ExpDesc.NoJump;
    }

    public void PatchList(int list, int target)
    {
        if (target == Pc)
        {
            PatchToHere(list);
        }
        else
        {
            PatchListAux(list, target, NoRegister, target);
        }
    }

    public void PatchToHere(int list)
    {
        GetLabel();
        var jpc = Jpc;
        Concat(ref jpc, list);
        Jpc = jpc;
    }

    /// <summary>
    /// Adds a jump to a list, in front: a construct that adds one for each of its parts then doesn't walk its list again
    /// each time, as PUC-Rio does, which would take time quadratic in the source. The order in a list is not observable.
    /// </summary>
    public void Prepend(ref int list, int jump)
    {
        Concat(ref jump, list);
        list = jump;
    }

    private void Concat(ref int l1, int l2)
    {
        if (l2 == ExpDesc.NoJump)
        {
            return;
        }

        if (l1 == ExpDesc.NoJump)
        {
            l1 = l2;
            return;
        }

        var list = l1;
        int next;
        while ((next = GetJump(list)) != ExpDesc.NoJump)
        {
            list = next;
        }

        FixJump(list, l2);
    }

    // ---- Registers ----

    public void CheckStack(int n)
    {
        var newStack = FreeReg + n;
        if (newStack > MaxStackSize)
        {
            if (newStack >= MaxStack)
            {
                throw Overflow(LuaDiagnosticKind.FunctionTooComplex);
            }

            MaxStackSize = newStack;
        }
    }

    public void ReserveRegs(int n)
    {
        CheckStack(n);
        FreeReg += n;
    }

    private void FreeRegister(int reg)
    {
        if (!Instruction.IsConstant(reg) && reg >= NActVars)
        {
            FreeReg--;
        }
    }

    public void FreeExp(ref ExpDesc e)
    {
        if (e.Kind == ExpKind.NonRelocatable)
        {
            FreeRegister(e.Info);
        }
    }

    // ---- Constants ----

    private int AddConstant(ConstantKey key, LuaConstant value)
    {
        if (_constantIndex.TryGetValue(key, out var index))
        {
            return index;
        }

        if (_constants.Count >= Instruction.MaxBx)
        {
            throw Overflow(LuaDiagnosticKind.ConstantTableOverflow);
        }

        _constants.Add(value);
        _constantIndex.Add(key, _constants.Count - 1);
        return _constants.Count - 1;
    }

    public int StringConstant(byte[] bytes)
    {
        var key = ConstantKey.ForString(bytes);
        return _constantIndex.TryGetValue(key, out var index) ? index : AddConstant(key, new LuaConstant.String(bytes));
    }

    /// <summary>The constant for a name, encoded once per function: names are interned, so they key a cache by reference.</summary>
    public int NameConstant(string name)
    {
        _nameConstants ??= new Dictionary<string, int>(StringComparer.Ordinal);
        if (!_nameConstants.TryGetValue(name, out var index))
        {
            index = StringConstant(ByteText.NameBytes(name));
            _nameConstants.Add(name, index);
        }

        return index;
    }

    public int NumberConstant(double value)
    {
        var key = ConstantKey.ForNumber(value);
        return _constantIndex.TryGetValue(key, out var index) ? index : AddConstant(key, new LuaConstant.Number(value));
    }

    private int BoolConstant(bool value) => AddConstant(ConstantKey.ForBool(value), value ? LuaConstant.True : LuaConstant.False);

    private int NilConstant() => AddConstant(ConstantKey.ForNil(), LuaConstant.NilValue);

    // ---- Expressions ----

    public void SetReturns(ref ExpDesc e, int nresults)
    {
        if (e.Kind == ExpKind.Call)
        {
            _code[e.Info] = Instruction.WithC(_code[e.Info], nresults + 1);
        }
        else if (e.Kind == ExpKind.Vararg)
        {
            _code[e.Info] = Instruction.WithA(Instruction.WithB(_code[e.Info], nresults + 1), FreeReg);
            ReserveRegs(1);
        }
        else if (e.Kind == ExpKind.SafeCall && nresults != MultipleReturns)   // as an open last operand it gives one
        {
            _code[e.Info] = Instruction.WithC(_code[e.Info], nresults + 1);
            if (nresults <= 1)
            {
                PatchToHere(e.Aux);
                return;
            }

            // The first result's register is nil already where the exits come from; the others aren't.
            var first = Instruction.GetA(_code[e.Info]);
            CheckStack(nresults - 1);
            var end = Jump();
            PatchToHere(e.Aux);
            Nil(first, nresults);
            PatchToHere(end);
        }
    }

    public void SetMultipleReturns(ref ExpDesc e) => SetReturns(ref e, MultipleReturns);

    public void SetOneReturn(ref ExpDesc e)
    {
        if (e.Kind == ExpKind.Call)
        {
            e.Kind = ExpKind.NonRelocatable;
            e.Info = Instruction.GetA(_code[e.Info]);
        }
        else if (e.Kind == ExpKind.SafeCall)
        {
            e.Kind = ExpKind.NonRelocatable;
            e.Info = Instruction.GetA(_code[e.Info]);
            PatchToHere(e.Aux);
        }
        else if (e.Kind == ExpKind.Vararg)
        {
            _code[e.Info] = Instruction.WithB(_code[e.Info], 2);
            e.Kind = ExpKind.Relocatable;
        }
    }

    public void DischargeVars(ref ExpDesc e)
    {
        switch (e.Kind)
        {
            case ExpKind.Local:
                e.Kind = ExpKind.NonRelocatable;
                break;
            case ExpKind.Upvalue:
                e.Info = CodeAbc(OpCode.GetUpval, 0, e.Info, 0);
                e.Kind = ExpKind.Relocatable;
                break;
            case ExpKind.Global:
                e.Info = CodeABx(OpCode.GetGlobal, 0, e.Info);
                e.Kind = ExpKind.Relocatable;
                break;
            case ExpKind.Indexed:
                FreeRegister(e.Aux);
                FreeRegister(e.Info);
                e.Info = CodeAbc(OpCode.GetTable, 0, e.Info, e.Aux);
                e.Kind = ExpKind.Relocatable;
                break;
            case ExpKind.Vararg:
            case ExpKind.Call:
            case ExpKind.SafeCall:
                SetOneReturn(ref e);
                break;
        }
    }

    private int CodeLabel(int a, int b, int jump)
    {
        GetLabel();
        return CodeAbc(OpCode.LoadBool, a, b, jump);
    }

    private void DischargeToRegister(ref ExpDesc e, int reg)
    {
        DischargeVars(ref e);
        switch (e.Kind)
        {
            case ExpKind.Nil:
                Nil(reg, 1);
                break;
            case ExpKind.False:
            case ExpKind.True:
                CodeAbc(OpCode.LoadBool, reg, e.Kind == ExpKind.True ? 1 : 0, 0);
                break;
            case ExpKind.Constant:
                CodeABx(OpCode.LoadK, reg, e.Info);
                break;
            case ExpKind.Number:
                CodeABx(OpCode.LoadK, reg, NumberConstant(e.Number));
                break;
            case ExpKind.Relocatable:
                _code[e.Info] = Instruction.WithA(_code[e.Info], reg);
                break;
            case ExpKind.NonRelocatable:
                if (reg != e.Info)
                {
                    CodeAbc(OpCode.Move, reg, e.Info, 0);
                }

                break;
            case ExpKind.Void:
            case ExpKind.Jump:
                return;   // nothing to do
            default:
                throw new System.Diagnostics.UnreachableException(e.Kind.ToString());   // variables were discharged
        }

        e.Info = reg;
        e.Kind = ExpKind.NonRelocatable;
    }

    private void DischargeToAnyRegister(ref ExpDesc e)
    {
        if (e.Kind != ExpKind.NonRelocatable)
        {
            ReserveRegs(1);
            DischargeToRegister(ref e, FreeReg - 1);
        }
    }

    public void ToRegister(ref ExpDesc e, int reg)
    {
        DischargeToRegister(ref e, reg);
        if (e.Kind == ExpKind.Jump)
        {
            Concat(ref e.True, e.Info);
        }

        if (e.HasJumps)
        {
            var loadFalse = ExpDesc.NoJump;
            var loadTrue = ExpDesc.NoJump;
            if (NeedValue(e.True) || NeedValue(e.False))
            {
                var fj = e.Kind == ExpKind.Jump ? ExpDesc.NoJump : Jump();
                loadFalse = CodeLabel(reg, 0, 1);
                loadTrue = CodeLabel(reg, 1, 0);
                PatchToHere(fj);
            }

            var final = GetLabel();
            PatchListAux(e.False, final, reg, loadFalse);
            PatchListAux(e.True, final, reg, loadTrue);
        }

        e.False = e.True = ExpDesc.NoJump;
        e.Info = reg;
        e.Kind = ExpKind.NonRelocatable;
    }

    public void ToNextRegister(ref ExpDesc e)
    {
        DischargeVars(ref e);
        FreeExp(ref e);
        ReserveRegs(1);
        ToRegister(ref e, FreeReg - 1);
    }

    public int ToAnyRegister(ref ExpDesc e)
    {
        DischargeVars(ref e);
        if (e.Kind == ExpKind.NonRelocatable)
        {
            if (!e.HasJumps)
            {
                return e.Info;
            }

            if (e.Info >= NActVars)
            {
                ToRegister(ref e, e.Info);
                return e.Info;
            }
        }

        ToNextRegister(ref e);
        return e.Info;
    }

    public void ToValue(ref ExpDesc e)
    {
        if (e.HasJumps)
        {
            ToAnyRegister(ref e);
        }
        else
        {
            DischargeVars(ref e);
        }
    }

    /// <summary>Makes an RK operand: a constant if one fits, otherwise a register.</summary>
    public int ToRK(ref ExpDesc e)
    {
        ToValue(ref e);
        switch (e.Kind)
        {
            case ExpKind.Number:
            case ExpKind.True:
            case ExpKind.False:
            case ExpKind.Nil:
                if (_constants.Count <= Instruction.MaxRKConstant)
                {
                    e.Info = e.Kind switch
                    {
                        ExpKind.Nil => NilConstant(),
                        ExpKind.Number => NumberConstant(e.Number),
                        _ => BoolConstant(e.Kind == ExpKind.True),
                    };
                    e.Kind = ExpKind.Constant;
                    return Instruction.RKConstant(e.Info);
                }

                break;
            case ExpKind.Constant:
                if (e.Info <= Instruction.MaxRKConstant)
                {
                    return Instruction.RKConstant(e.Info);
                }

                break;
        }

        return ToAnyRegister(ref e);
    }

    public void StoreVar(in ExpDesc target, ref ExpDesc value)
    {
        switch (target.Kind)
        {
            case ExpKind.Local:
                FreeExp(ref value);
                ToRegister(ref value, target.Info);
                return;
            case ExpKind.Upvalue:
                CodeAbc(OpCode.SetUpval, ToAnyRegister(ref value), target.Info, 0);
                break;
            case ExpKind.Global:
                CodeABx(OpCode.SetGlobal, ToAnyRegister(ref value), target.Info);
                break;
            case ExpKind.Indexed:
                CodeAbc(OpCode.SetTable, target.Info, target.Aux, ToRK(ref value));
                break;
            default:
                throw new System.Diagnostics.UnreachableException();
        }

        FreeExp(ref value);
    }

    /// <summary>
    /// The value of a variable that is about to be stored to, as an operand. A field is read into a new register, so its
    /// table and key stay where <see cref="StoreVar"/> needs them; anything else is as in <c>a = a op b</c>.
    /// </summary>
    public ExpDesc OldValue(in ExpDesc target) => target.Kind == ExpKind.Indexed
        ? ExpDesc.Of(ExpKind.Relocatable, CodeAbc(OpCode.GetTable, 0, target.Info, target.Aux))
        : target;

    public void Self(ref ExpDesc e, ref ExpDesc key)
    {
        ToAnyRegister(ref e);
        FreeExp(ref e);
        var func = FreeReg;
        ReserveRegs(2);
        CodeAbc(OpCode.Self, func, e.Info, ToRK(ref key));
        FreeExp(ref key);
        e.Info = func;
        e.Kind = ExpKind.NonRelocatable;
    }

    private void InvertJump(ref ExpDesc e)
    {
        var pc = JumpControl(e.Info);
        var i = _code[pc];
        _code[pc] = Instruction.WithA(i, Instruction.GetA(i) == 0 ? 1 : 0);
    }

    private int JumpOnCondition(ref ExpDesc e, bool cond)
    {
        if (e.Kind == ExpKind.Relocatable)
        {
            var ie = _code[e.Info];
            if (Instruction.GetOp(ie) == OpCode.Not)
            {
                _code.RemoveAt(_code.Count - 1);   // drop the NOT and test its operand instead
                _lines.RemoveAt(_lines.Count - 1);
                return CondJump(OpCode.Test, Instruction.GetB(ie), 0, cond ? 0 : 1);
            }
        }

        DischargeToAnyRegister(ref e);
        FreeExp(ref e);
        return CondJump(OpCode.TestSet, NoRegister, e.Info, cond ? 1 : 0);
    }

    public void GoIfTrue(ref ExpDesc e)
    {
        int pc;
        DischargeVars(ref e);
        switch (e.Kind)
        {
            case ExpKind.Constant:
            case ExpKind.Number:
            case ExpKind.True:
                pc = ExpDesc.NoJump;   // always true; PUC-Rio 5.1.5 has no shortcut for always false
                break;
            case ExpKind.Jump:
                InvertJump(ref e);
                pc = e.Info;
                break;
            case ExpKind.Nil:
            case ExpKind.False:
            case ExpKind.Relocatable:
            case ExpKind.NonRelocatable:
                pc = JumpOnCondition(ref e, cond: false);
                break;
            default:
                throw new System.Diagnostics.UnreachableException(e.Kind.ToString());   // variables were discharged
        }

        Prepend(ref e.False, pc);
        PatchToHere(e.True);
        e.True = ExpDesc.NoJump;
    }

    public void GoIfFalse(ref ExpDesc e)
    {
        int pc;
        DischargeVars(ref e);
        switch (e.Kind)
        {
            case ExpKind.Nil:
            case ExpKind.False:
                pc = ExpDesc.NoJump;   // always false; PUC-Rio 5.1.5 has no shortcut for always true
                break;
            case ExpKind.Jump:
                pc = e.Info;
                break;
            case ExpKind.True:
            case ExpKind.Constant:
            case ExpKind.Number:
            case ExpKind.Relocatable:
            case ExpKind.NonRelocatable:
                pc = JumpOnCondition(ref e, cond: true);
                break;
            default:
                throw new System.Diagnostics.UnreachableException(e.Kind.ToString());   // variables were discharged
        }

        Prepend(ref e.True, pc);
        PatchToHere(e.False);
        e.False = ExpDesc.NoJump;
    }

    private void CodeNot(ref ExpDesc e)
    {
        DischargeVars(ref e);
        switch (e.Kind)
        {
            case ExpKind.Nil:
            case ExpKind.False:
                e.Kind = ExpKind.True;
                break;
            case ExpKind.Constant:
            case ExpKind.Number:
            case ExpKind.True:
                e.Kind = ExpKind.False;
                break;
            case ExpKind.Jump:
                InvertJump(ref e);
                break;
            case ExpKind.Relocatable:
            case ExpKind.NonRelocatable:
                DischargeToAnyRegister(ref e);
                FreeExp(ref e);
                e.Info = CodeAbc(OpCode.Not, 0, e.Info, 0);
                e.Kind = ExpKind.Relocatable;
                break;
            default:
                throw new System.Diagnostics.UnreachableException();
        }

        (e.False, e.True) = (e.True, e.False);
        RemoveValues(e.False);
        RemoveValues(e.True);
    }

    public void Indexed(ref ExpDesc table, ref ExpDesc key)
    {
        table.Aux = ToRK(ref key);
        table.Kind = ExpKind.Indexed;
    }

    private static bool ConstantFolding(OpCode op, ref ExpDesc e1, in ExpDesc e2)
    {
        if (!e1.IsNumeral || !e2.IsNumeral)
        {
            return false;
        }

        var v1 = e1.Number;
        var v2 = e2.Number;
        double r;
        switch (op)
        {
            case OpCode.Add: r = v1 + v2; break;
            case OpCode.Sub: r = v1 - v2; break;
            case OpCode.Mul: r = v1 * v2; break;
            case OpCode.Div:
                if (v2 == 0)
                {
                    return false;   // keep division by zero for run time
                }

                r = v1 / v2;
                break;
            case OpCode.Mod:
                if (v2 == 0)
                {
                    return false;
                }

                r = LuaArithmetic.Mod(v1, v2);
                break;
            case OpCode.Pow: r = LuaArithmetic.Pow(v1, v2); break;
            case OpCode.Unm: r = -v1; break;
            case OpCode.BAnd: r = LuaArithmetic.BAnd(v1, v2); break;
            case OpCode.BOr: r = LuaArithmetic.BOr(v1, v2); break;
            case OpCode.BXor: r = LuaArithmetic.BXor(v1, v2); break;
            case OpCode.Shl: r = LuaArithmetic.Shl(v1, v2); break;
            case OpCode.Shr: r = LuaArithmetic.Shr(v1, v2); break;
            case OpCode.Sar: r = LuaArithmetic.Sar(v1, v2); break;
            case OpCode.BNot: r = LuaArithmetic.BNot(v1); break;
            case OpCode.Len: return false;   // # is not folded
            default: throw new System.Diagnostics.UnreachableException(op.ToString());
        }

        if (double.IsNaN(r))
        {
            return false;
        }

        e1.Number = r;
        return true;
    }

    private void CodeArith(OpCode op, ref ExpDesc e1, ref ExpDesc e2)
    {
        if (ConstantFolding(op, ref e1, in e2))
        {
            return;
        }

        var o2 = op is not (OpCode.Unm or OpCode.Len or OpCode.BNot) ? ToRK(ref e2) : 0;
        var o1 = ToRK(ref e1);
        if (o1 > o2)
        {
            FreeExp(ref e1);
            FreeExp(ref e2);
        }
        else
        {
            FreeExp(ref e2);
            FreeExp(ref e1);
        }

        e1.Info = CodeAbc(op, 0, o1, o2);
        e1.Kind = ExpKind.Relocatable;
    }

    private void CodeCompare(OpCode op, bool cond, ref ExpDesc e1, ref ExpDesc e2)
    {
        var o1 = ToRK(ref e1);
        var o2 = ToRK(ref e2);
        FreeExp(ref e2);
        FreeExp(ref e1);
        if (!cond && op != OpCode.Eq)
        {
            (o1, o2) = (o2, o1);   // a > b is b < a
            cond = true;
        }

        e1.Info = CondJump(op, cond ? 1 : 0, o1, o2);
        e1.Kind = ExpKind.Jump;
    }

    public void Prefix(UnaryOp op, ref ExpDesc e)
    {
        var e2 = ExpDesc.OfNumber(0);
        switch (op)
        {
            case UnaryOp.Minus:
            case UnaryOp.BNot:
                if (!e.IsNumeral)
                {
                    ToAnyRegister(ref e);   // no folding on non-numeric constants
                }

                CodeArith(op == UnaryOp.Minus ? OpCode.Unm : OpCode.BNot, ref e, ref e2);
                break;
            case UnaryOp.Not:
                CodeNot(ref e);
                break;
            case UnaryOp.Len:
                ToAnyRegister(ref e);
                CodeArith(OpCode.Len, ref e, ref e2);
                break;
            default:
                throw new System.Diagnostics.UnreachableException();
        }
    }

    public void Infix(BinaryOp op, ref ExpDesc v)
    {
        switch (op)
        {
            case BinaryOp.And:
                GoIfTrue(ref v);
                break;
            case BinaryOp.Or:
                GoIfFalse(ref v);
                break;
            case BinaryOp.Concat:
                ToNextRegister(ref v);   // operands of a concatenation sit in consecutive registers
                break;
            case BinaryOp.Add:
            case BinaryOp.Sub:
            case BinaryOp.Mul:
            case BinaryOp.Div:
            case BinaryOp.Mod:
            case BinaryOp.Pow:
            case BinaryOp.BAnd:
            case BinaryOp.BOr:
            case BinaryOp.BXor:
            case BinaryOp.Shl:
            case BinaryOp.Shr:
            case BinaryOp.Sar:
                if (!v.IsNumeral)
                {
                    ToRK(ref v);
                }

                break;
            case BinaryOp.Eq:
            case BinaryOp.Ne:
            case BinaryOp.Lt:
            case BinaryOp.Le:
            case BinaryOp.Gt:
            case BinaryOp.Ge:
                ToRK(ref v);
                break;
            case BinaryOp.Coalesce:
                // The left value stays in its register if it isn't nil; if it is, the right one goes there too.
                ToNextRegister(ref v);
                v.Aux = JumpOnNil(v.Info, isNil: false);
                FreeExp(ref v);
                break;
            default:
                throw new System.Diagnostics.UnreachableException(op.ToString());
        }
    }

    public void Postfix(BinaryOp op, ref ExpDesc e1, ref ExpDesc e2)
    {
        switch (op)
        {
            case BinaryOp.And:
                DischargeVars(ref e2);
                Concat(ref e2.False, e1.False);
                e1 = e2;
                break;
            case BinaryOp.Or:
                DischargeVars(ref e2);
                Concat(ref e2.True, e1.True);
                e1 = e2;
                break;
            case BinaryOp.Concat:
                ToValue(ref e2);
                if (e2.Kind == ExpKind.Relocatable && Instruction.GetOp(_code[e2.Info]) == OpCode.Concat)
                {
                    FreeExp(ref e1);
                    _code[e2.Info] = Instruction.WithB(_code[e2.Info], e1.Info);
                    e1.Kind = ExpKind.Relocatable;
                    e1.Info = e2.Info;
                }
                else
                {
                    ToNextRegister(ref e2);
                    CodeArith(OpCode.Concat, ref e1, ref e2);
                }

                break;
            case BinaryOp.Coalesce:
                ToNextRegister(ref e2);
                PatchToHere(e1.Aux);
                e1 = e2;
                break;
            case BinaryOp.BAnd: CodeArith(OpCode.BAnd, ref e1, ref e2); break;
            case BinaryOp.BOr: CodeArith(OpCode.BOr, ref e1, ref e2); break;
            case BinaryOp.BXor: CodeArith(OpCode.BXor, ref e1, ref e2); break;
            case BinaryOp.Shl: CodeArith(OpCode.Shl, ref e1, ref e2); break;
            case BinaryOp.Shr: CodeArith(OpCode.Shr, ref e1, ref e2); break;
            case BinaryOp.Sar: CodeArith(OpCode.Sar, ref e1, ref e2); break;
            case BinaryOp.Add: CodeArith(OpCode.Add, ref e1, ref e2); break;
            case BinaryOp.Sub: CodeArith(OpCode.Sub, ref e1, ref e2); break;
            case BinaryOp.Mul: CodeArith(OpCode.Mul, ref e1, ref e2); break;
            case BinaryOp.Div: CodeArith(OpCode.Div, ref e1, ref e2); break;
            case BinaryOp.Mod: CodeArith(OpCode.Mod, ref e1, ref e2); break;
            case BinaryOp.Pow: CodeArith(OpCode.Pow, ref e1, ref e2); break;
            case BinaryOp.Eq: CodeCompare(OpCode.Eq, true, ref e1, ref e2); break;
            case BinaryOp.Ne: CodeCompare(OpCode.Eq, false, ref e1, ref e2); break;
            case BinaryOp.Lt: CodeCompare(OpCode.Lt, true, ref e1, ref e2); break;
            case BinaryOp.Le: CodeCompare(OpCode.Le, true, ref e1, ref e2); break;
            case BinaryOp.Gt: CodeCompare(OpCode.Lt, false, ref e1, ref e2); break;
            case BinaryOp.Ge: CodeCompare(OpCode.Le, false, ref e1, ref e2); break;
            default: throw new System.Diagnostics.UnreachableException();
        }
    }

    public void SetList(int baseReg, int count, int toStore)
    {
        var c = ((count - 1) / Instruction.FieldsPerFlush) + 1;
        var b = toStore == MultipleReturns ? 0 : toStore;
        if (c <= Instruction.MaxC)
        {
            CodeAbc(OpCode.SetList, baseReg, b, c);
        }
        else
        {
            CodeAbc(OpCode.SetList, baseReg, b, 0);
            Code((uint)c);
        }

        FreeReg = baseReg + 1;
    }

    // These limits are found while generating code, after parsing, so the token PUC-Rio would quote is not known: the
    // message names none, and the line is that of the code being generated.
    public CompileError Overflow(LuaDiagnosticKind kind) =>
        new(new LuaDiagnostic.Fixed(kind, Node.Source, Line, 0, null) { PhysicalLine = _chunkHasDirectives ? 0 : Line });

    /// <summary>A block being compiled.</summary>
    internal sealed class BlockState(BlockState? previous, int nactvar, bool hasUpval, bool isBreakable)
    {
        public BlockState? Previous { get; } = previous;

        public int NActVar { get; } = nactvar;

        public bool HasUpval { get; } = hasUpval;

        public bool IsBreakable { get; } = isBreakable;

        public int BreakList = ExpDesc.NoJump;
    }

    /// <summary>Constant identity as Lua 5.1 sees it: numbers compare with <c>==</c>, so 0 and -0 share a constant.</summary>
    internal readonly struct ConstantKey : IEquatable<ConstantKey>
    {
        private readonly byte _kind;
        private readonly double _number;
        private readonly byte[]? _bytes;

        private ConstantKey(byte kind, double number, byte[]? bytes)
        {
            _kind = kind;
            _number = number;
            _bytes = bytes;
        }

        public static ConstantKey ForNil() => new(0, 0, null);

        public static ConstantKey ForBool(bool value) => new(1, value ? 1 : 0, null);

        public static ConstantKey ForNumber(double value) => new(2, value, null);

        public static ConstantKey ForString(byte[] bytes) => new(3, 0, bytes);

        public bool Equals(ConstantKey other) =>
            _kind == other._kind
            && (_kind == 3 ? _bytes.AsSpan().SequenceEqual(other._bytes) : _number == other._number);

        public override bool Equals(object? obj) => obj is ConstantKey k && Equals(k);

        public override int GetHashCode()
        {
            if (_kind == 3)
            {
                return ByteText.Hash(_bytes);
            }

            return _kind ^ ByteText.Hash(_number);
        }
    }
}
