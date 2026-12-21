using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MiniVm.Frontend;

namespace MiniVm;

/// <summary>
/// Handler-table dispatch (design D3's alternative): one static method per opcode, called
/// through an array of managed function pointers. State the switch keeps in locals lives in
/// <see cref="Exec"/>, passed by reference. Packed code, non-reentrant frames.
/// </summary>
public static unsafe class HandlerInterpreter
{
    public ref struct Exec
    {
        public LuaEngine E;
        public LuaThread Th;
        public LuaTable Globals;
        public LuaClosure Cl;
        public RtProto P;
        public uint[] Code;
        public Value[] K;
        public Value[] Stack;
        public int Base;
        public int Pc;
        public int Depth;
        public int EntryDepth;
        public bool Done;
        public ref Value Regs;

        public void Rebase() => Regs = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(Stack), Base);

        public void Enter(LuaClosure cl, int @base)
        {
            Cl = cl;
            P = cl.Proto;
            Code = P.Packed;
            K = P.K;
            Base = @base;
            Rebase();
        }
    }

    private static readonly delegate* managed<ref Exec, uint, void>[] Table = Build();

    private static delegate* managed<ref Exec, uint, void>[] Build()
    {
        var t = new delegate* managed<ref Exec, uint, void>[64];
        for (var i = 0; i < t.Length; i++) t[i] = &Bad;
        t[(int)OpCode.Move] = &Move;
        t[(int)OpCode.LoadK] = &LoadK;
        t[(int)OpCode.LoadBool] = &LoadBool;
        t[(int)OpCode.LoadNil] = &LoadNil;
        t[(int)OpCode.GetUpval] = &GetUpval;
        t[(int)OpCode.SetUpval] = &SetUpval;
        t[(int)OpCode.GetGlobal] = &GetGlobal;
        t[(int)OpCode.SetGlobal] = &SetGlobal;
        t[(int)OpCode.GetTable] = &GetTable;
        t[(int)OpCode.SetTable] = &SetTable;
        t[(int)OpCode.NewTable] = &NewTable;
        t[(int)OpCode.Add] = &Add;
        t[(int)OpCode.Sub] = &Sub;
        t[(int)OpCode.Mul] = &Mul;
        t[(int)OpCode.Div] = &Div;
        t[(int)OpCode.Mod] = &ModOp;
        t[(int)OpCode.Pow] = &Pow;
        t[(int)OpCode.Unm] = &Unm;
        t[(int)OpCode.Not] = &Not;
        t[(int)OpCode.Len] = &Len;
        t[(int)OpCode.Concat] = &Concat;
        t[(int)OpCode.Jmp] = &Jmp;
        t[(int)OpCode.Eq] = &Eq;
        t[(int)OpCode.Lt] = &Lt;
        t[(int)OpCode.Le] = &Le;
        t[(int)OpCode.Test] = &Test;
        t[(int)OpCode.Call] = &Call;
        t[(int)OpCode.Return] = &Return;
        t[(int)OpCode.TailCall] = &TailCall;
        t[(int)OpCode.ForPrep] = &ForPrep;
        t[(int)OpCode.ForLoop] = &ForLoop;
        t[(int)OpCode.Closure] = &Closure;
        t[(int)OpCode.Close] = &Close;
        return t;
    }

    public static void Run(LuaEngine e, LuaClosure entry, int frameBase, int returnTo, int results)
    {
        var th = e.Thread;
        th.Frames[0] = new CallInfo { Closure = entry, Base = frameBase, ReturnTo = returnTo, Results = results };
        var x = new Exec { E = e, Th = th, Globals = e.Globals, Stack = th.Stack };
        x.Enter(entry, frameBase);
        var table = Table;
        while (!x.Done)
        {
            var w = x.Code![x.Pc++];
            table[w & 0x3F](ref x, w);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ref Value R(ref Exec x, int i) => ref Unsafe.Add(ref x.Regs, i);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ref Value Rk(ref Exec x, int i) => ref i >= Instr.RkConstant ? ref x.K[i - Instr.RkConstant] : ref Unsafe.Add(ref x.Regs, i);

    private static void Bad(ref Exec x, uint w) => throw new InvalidOperationException($"bad opcode {PackedCode.Op(w)}");

    private static void Move(ref Exec x, uint w) => R(ref x, PackedCode.A(w)) = R(ref x, PackedCode.B(w));

    private static void LoadK(ref Exec x, uint w) => R(ref x, PackedCode.A(w)) = x.K[PackedCode.Bx(w)];

    private static void LoadBool(ref Exec x, uint w)
    {
        R(ref x, PackedCode.A(w)) = Value.FromBool(PackedCode.B(w) != 0);
        if (PackedCode.C(w) != 0) x.Pc++;
    }

    private static void LoadNil(ref Exec x, uint w)
    {
        var a = PackedCode.A(w);
        for (var i = a + PackedCode.B(w); i >= a; i--) R(ref x, i) = default;
    }

    private static void GetUpval(ref Exec x, uint w) => R(ref x, PackedCode.A(w)) = x.Cl.Upvals[PackedCode.B(w)].Get();

    private static void SetUpval(ref Exec x, uint w) => x.Cl.Upvals[PackedCode.B(w)].Set(R(ref x, PackedCode.A(w)));

    private static void GetGlobal(ref Exec x, uint w) => R(ref x, PackedCode.A(w)) = x.Globals.Get(x.K[PackedCode.Bx(w)]);

    private static void SetGlobal(ref Exec x, uint w) => x.Globals.Set(x.K[PackedCode.Bx(w)], R(ref x, PackedCode.A(w)));

    private static void GetTable(ref Exec x, uint w)
    {
        ref readonly var t = ref R(ref x, PackedCode.B(w));
        ref readonly var key = ref Rk(ref x, PackedCode.C(w));
        Value v;
        if (t.Ref is LuaTable table)
        {
            v = table.Get(key);
            if (v.IsNil && table.Metatable is not null) v = Ops.Index(t, key);
        }
        else
        {
            v = Ops.Index(t, key);
        }

        R(ref x, PackedCode.A(w)) = v;
    }

    private static void SetTable(ref Exec x, uint w)
    {
        ref readonly var t = ref R(ref x, PackedCode.A(w));
        if (t.Ref is LuaTable { Metatable: null } table) table.Set(Rk(ref x, PackedCode.B(w)), Rk(ref x, PackedCode.C(w)));
        else Ops.NewIndex(t, Rk(ref x, PackedCode.B(w)), Rk(ref x, PackedCode.C(w)));
    }

    private static void NewTable(ref Exec x, uint w) => R(ref x, PackedCode.A(w)) = x.E.NewTable(PackedCode.B(w), PackedCode.C(w));

    private static void Add(ref Exec x, uint w)
    {
        ref readonly var b = ref Rk(ref x, PackedCode.B(w));
        ref readonly var c = ref Rk(ref x, PackedCode.C(w));
        R(ref x, PackedCode.A(w)) = b.IsNumber && c.IsNumber ? Value.FromNumber(b.Number + c.Number) : Ops.Arith(OpCode.Add, b, c);
    }

    private static void Sub(ref Exec x, uint w)
    {
        ref readonly var b = ref Rk(ref x, PackedCode.B(w));
        ref readonly var c = ref Rk(ref x, PackedCode.C(w));
        R(ref x, PackedCode.A(w)) = b.IsNumber && c.IsNumber ? Value.FromNumber(b.Number - c.Number) : Ops.Arith(OpCode.Sub, b, c);
    }

    private static void Mul(ref Exec x, uint w)
    {
        ref readonly var b = ref Rk(ref x, PackedCode.B(w));
        ref readonly var c = ref Rk(ref x, PackedCode.C(w));
        R(ref x, PackedCode.A(w)) = b.IsNumber && c.IsNumber ? Value.FromNumber(b.Number * c.Number) : Ops.Arith(OpCode.Mul, b, c);
    }

    private static void Div(ref Exec x, uint w)
    {
        ref readonly var b = ref Rk(ref x, PackedCode.B(w));
        ref readonly var c = ref Rk(ref x, PackedCode.C(w));
        R(ref x, PackedCode.A(w)) = b.IsNumber && c.IsNumber ? Value.FromNumber(b.Number / c.Number) : Ops.Arith(OpCode.Div, b, c);
    }

    private static void ModOp(ref Exec x, uint w)
    {
        ref readonly var b = ref Rk(ref x, PackedCode.B(w));
        ref readonly var c = ref Rk(ref x, PackedCode.C(w));
        R(ref x, PackedCode.A(w)) = b.IsNumber && c.IsNumber ? Value.FromNumber(Ops.Mod(b.Number, c.Number)) : Ops.Arith(OpCode.Mod, b, c);
    }

    private static void Pow(ref Exec x, uint w)
    {
        ref readonly var b = ref Rk(ref x, PackedCode.B(w));
        ref readonly var c = ref Rk(ref x, PackedCode.C(w));
        R(ref x, PackedCode.A(w)) = b.IsNumber && c.IsNumber ? Value.FromNumber(Math.Pow(b.Number, c.Number)) : Ops.Arith(OpCode.Pow, b, c);
    }

    private static void Unm(ref Exec x, uint w)
    {
        ref readonly var b = ref R(ref x, PackedCode.B(w));
        R(ref x, PackedCode.A(w)) = b.IsNumber ? Value.FromNumber(-b.Number) : Ops.Unm(b);
    }

    private static void Not(ref Exec x, uint w) => R(ref x, PackedCode.A(w)) = Value.FromBool(!R(ref x, PackedCode.B(w)).IsTruthy);

    private static void Len(ref Exec x, uint w) => R(ref x, PackedCode.A(w)) = Ops.Len(R(ref x, PackedCode.B(w)));

    private static void Concat(ref Exec x, uint w) =>
        R(ref x, PackedCode.A(w)) = Ops.Concat(R(ref x, PackedCode.B(w)), R(ref x, PackedCode.C(w)));

    private static void Jmp(ref Exec x, uint w) => x.Pc += PackedCode.SBx(w);

    private static void Eq(ref Exec x, uint w)
    {
        ref readonly var b = ref Rk(ref x, PackedCode.B(w));
        ref readonly var c = ref Rk(ref x, PackedCode.C(w));
        var r = b.IsNumber && c.IsNumber ? b.Number == c.Number : b.Equals(c);
        if (r != (PackedCode.A(w) != 0)) x.Pc++;
    }

    private static void Lt(ref Exec x, uint w)
    {
        ref readonly var b = ref Rk(ref x, PackedCode.B(w));
        ref readonly var c = ref Rk(ref x, PackedCode.C(w));
        var r = b.IsNumber && c.IsNumber ? b.Number < c.Number : Ops.Lt(b, c);
        if (r != (PackedCode.A(w) != 0)) x.Pc++;
    }

    private static void Le(ref Exec x, uint w)
    {
        ref readonly var b = ref Rk(ref x, PackedCode.B(w));
        ref readonly var c = ref Rk(ref x, PackedCode.C(w));
        var r = b.IsNumber && c.IsNumber ? b.Number <= c.Number : Ops.Le(b, c);
        if (r != (PackedCode.A(w) != 0)) x.Pc++;
    }

    private static void Test(ref Exec x, uint w)
    {
        if (R(ref x, PackedCode.A(w)).IsTruthy != (PackedCode.C(w) != 0)) x.Pc++;
    }

    private static void Call(ref Exec x, uint w)
    {
        var func = x.Base + PackedCode.A(w);
        var nargs = PackedCode.B(w) - 1;
        var nres = PackedCode.C(w) - 1;
        var fv = x.Stack[func];
        if (fv.Ref is LuaClosure callee)
        {
            var cp = callee.Proto;
            var nb = func + 1;
            if (nb + cp.FrameSize > x.Stack.Length)
            {
                x.Th.EnsureStack(nb + cp.FrameSize);
                x.Stack = x.Th.Stack;
            }

            for (var i = nargs; i < cp.NumParams; i++) x.Stack[nb + i] = default;
            x.Th.Frames[x.Depth].Pc = x.Pc;
            x.Depth++;
            x.Th.EnsureFrames(x.Depth);
            x.Th.Frames[x.Depth] = new CallInfo { Closure = callee, Base = nb, ReturnTo = func, Results = nres };
            x.Pc = 0;
            x.Enter(callee, nb);
        }
        else if (fv.Ref is NativeFunction nf)
        {
            Ops.CallNative(x.Th, nf, func, nargs, nres);
            x.Stack = x.Th.Stack;
            x.Rebase();
        }
        else
        {
            throw Ops.NotCallable(fv);
        }
    }

    /// <summary>Tail-call spike (design D2): a Lua callee replaces the frame; a .NET callee is called for the frame's results.</summary>
    private static void TailCall(ref Exec x, uint w)
    {
        var func = x.Base + PackedCode.A(w);
        var nargs = PackedCode.B(w) - 1;
        var fv = x.Stack[func];
        ref var ci = ref x.Th.Frames[x.Depth];
        if (fv.Ref is LuaClosure callee)
        {
            Ops.ReplaceFrame(x.Th, x.Base, func, nargs, callee.Proto);
            x.Stack = x.Th.Stack;
            ci.Closure = callee;
            ci.TailCalls++;
            x.Pc = 0;
            x.Enter(callee, x.Base);
        }
        else if (fv.Ref is NativeFunction nf)
        {
            Ops.TailNative(x.Th, nf, func, nargs, ci.Results);
            x.Stack = x.Th.Stack;
            x.Rebase();
        }
        else
        {
            throw Ops.NotCallable(fv);
        }
    }

    private static void Return(ref Exec x, uint w)
    {
        var a = PackedCode.A(w);
        var n = PackedCode.B(w) - 1;
        var th = x.Th;
        if (th.OpenUpvals is not null && th.OpenUpvals.Index >= x.Base) th.CloseUpvals(x.Base);
        ref var ci = ref th.Frames[x.Depth];
        var stack = x.Stack;
        if (n < 0) n = ci.Results;
        for (var i = 0; i < ci.Results; i++) stack[ci.ReturnTo + i] = i < n ? stack[x.Base + a + i] : default;
        if (x.Depth == x.EntryDepth)
        {
            x.Done = true;
            return;
        }

        x.Depth--;
        ref var caller = ref th.Frames[x.Depth];
        x.Pc = caller.Pc;
        x.Enter(caller.Closure, caller.Base);
    }

    private static void ForPrep(ref Exec x, uint w)
    {
        var a = PackedCode.A(w);
        ref var init = ref R(ref x, a);
        if (!init.IsNumber || !R(ref x, a + 1).IsNumber || !R(ref x, a + 2).IsNumber)
            throw new LuaException("'for' initial value, limit and step must be numbers");
        init = Value.FromNumber(init.Number - R(ref x, a + 2).Number);
        x.Pc += PackedCode.SBx(w);
    }

    private static void ForLoop(ref Exec x, uint w)
    {
        var a = PackedCode.A(w);
        ref var idx = ref R(ref x, a);
        var step = R(ref x, a + 2).Number;
        var i = idx.Number + step;
        var limit = R(ref x, a + 1).Number;
        if (step > 0 ? i <= limit : i >= limit)
        {
            x.Pc += PackedCode.SBx(w);
            idx = Value.FromNumber(i);
            R(ref x, a + 3) = idx;
        }
    }

    private static void Closure(ref Exec x, uint w) =>
        R(ref x, PackedCode.A(w)) = Ops.MakeClosure(x.Th, x.P.Protos[PackedCode.Bx(w)], x.Cl, x.Base);

    private static void Close(ref Exec x, uint w) => x.Th.CloseUpvals(x.Base + PackedCode.A(w));
}
