using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MiniVm.Frontend;

namespace MiniVm;

/// <summary>An instruction encoding, read through static abstract members so the JIT specialises the interpreter per format.</summary>
public interface ICode<TWord>
    where TWord : struct
{
    static abstract TWord[] Of(RtProto p);

    static abstract OpCode Op(TWord w);

    static abstract int A(TWord w);

    static abstract int B(TWord w);

    static abstract int C(TWord w);

    static abstract int Bx(TWord w);

    static abstract int SBx(TWord w);
}

/// <summary>Packed 32-bit words (Lua 5.1 layout).</summary>
public struct PackedCode : ICode<uint>
{
    public static uint[] Of(RtProto p) => p.Packed;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static OpCode Op(uint w) => (OpCode)(w & 0x3F);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int A(uint w) => (int)((w >> 6) & 0xFF);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int B(uint w) => (int)(w >> 23);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int C(uint w) => (int)((w >> 14) & 0x1FF);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Bx(uint w) => (int)(w >> 14);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int SBx(uint w) => (int)(w >> 14) - Packed.SbxBias;
}

/// <summary>16-byte instruction structs: no decoding, four times the size.</summary>
public struct StructCode : ICode<Instr>
{
    public static Instr[] Of(RtProto p) => p.Code;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static OpCode Op(Instr w) => w.Op;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int A(Instr w) => w.A;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int B(Instr w) => w.B;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int C(Instr w) => w.C;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Bx(Instr w) => w.B;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int SBx(Instr w) => w.B;
}

public interface IFrameMode
{
    static abstract bool IsReentrant { get; }
}

/// <summary>Each Lua call recurses into the interpreter on the .NET stack.</summary>
public struct Reentrant : IFrameMode
{
    public static bool IsReentrant => true;
}

/// <summary>One loop; Lua→Lua calls push a <see cref="CallInfo"/> instead of recursing.</summary>
public struct NonReentrant : IFrameMode
{
    public static bool IsReentrant => false;
}

/// <summary>
/// The big-<c>switch</c> interpreter (design D3), generic over instruction encoding and frame
/// model. Hot state lives in locals; registers are reached through a <c>ref</c> to the frame
/// base and <see cref="Unsafe.Add{T}(ref T, int)"/>, which skips bounds checks without hiding
/// object references from the GC. The thread's stack is sized for the frame on entry.
/// </summary>
public static class SwitchInterpreter<TWord, TCode, TMode, TOps>
    where TWord : struct
    where TCode : struct, ICode<TWord>
    where TMode : struct, IFrameMode
    where TOps : struct, ITableOps
{
    public static void Run(LuaEngine e, LuaClosure entry, int frameBase, int returnTo, int results) =>
        Execute(e, entry, frameBase, returnTo, results, 0);

    private static void Execute(LuaEngine e, LuaClosure entry, int frameBase, int entryReturnTo, int entryResults, int depth)
    {
        var th = e.Thread;
        object globals = e.Globals;
        var cl = entry;
        var p = cl.Proto;
        var code = TCode.Of(p);
        var k = p.K;
        var stack = th.Stack;
        var @base = frameBase;
        var pc = 0;
        var entryDepth = depth;
        if (!TMode.IsReentrant)
        {
            th.EnsureFrames(depth);
            th.Frames[depth] = new CallInfo { Closure = cl, Base = @base, Pc = 0, ReturnTo = entryReturnTo, Results = entryResults };
        }

        ref var regs = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(stack), @base);

        while (true)
        {
            var w = code[pc++];
            switch (TCode.Op(w))
            {
                case OpCode.Move:
                    Unsafe.Add(ref regs, TCode.A(w)) = Unsafe.Add(ref regs, TCode.B(w));
                    break;
                case OpCode.LoadK:
                    Unsafe.Add(ref regs, TCode.A(w)) = k[TCode.Bx(w)];
                    break;
                case OpCode.LoadBool:
                    Unsafe.Add(ref regs, TCode.A(w)) = Value.FromBool(TCode.B(w) != 0);
                    if (TCode.C(w) != 0) pc++;
                    break;
                case OpCode.LoadNil:
                {
                    var a = TCode.A(w);
                    for (var i = a + TCode.B(w); i >= a; i--) Unsafe.Add(ref regs, i) = default;
                    break;
                }

                case OpCode.GetUpval:
                    Unsafe.Add(ref regs, TCode.A(w)) = cl.Upvals[TCode.B(w)].Get();
                    break;
                case OpCode.SetUpval:
                    cl.Upvals[TCode.B(w)].Set(Unsafe.Add(ref regs, TCode.A(w)));
                    break;
                case OpCode.GetGlobal:
                    Unsafe.Add(ref regs, TCode.A(w)) = TOps.Get(globals, k[TCode.Bx(w)]);
                    break;
                case OpCode.SetGlobal:
                    TOps.Set(globals, k[TCode.Bx(w)], Unsafe.Add(ref regs, TCode.A(w)));
                    break;
                case OpCode.GetTable:
                {
                    ref readonly var t = ref Unsafe.Add(ref regs, TCode.B(w));
                    var c = TCode.C(w);
                    ref readonly var key = ref c >= Instr.RkConstant ? ref k[c - Instr.RkConstant] : ref Unsafe.Add(ref regs, c);
                    Unsafe.Add(ref regs, TCode.A(w)) = Index(t, key);
                    break;
                }

                case OpCode.SetTable:
                {
                    var b = TCode.B(w);
                    var c = TCode.C(w);
                    ref readonly var key = ref b >= Instr.RkConstant ? ref k[b - Instr.RkConstant] : ref Unsafe.Add(ref regs, b);
                    ref readonly var val = ref c >= Instr.RkConstant ? ref k[c - Instr.RkConstant] : ref Unsafe.Add(ref regs, c);
                    ref readonly var t = ref Unsafe.Add(ref regs, TCode.A(w));
                    var tr = t.Ref;
                    if (TOps.Is(tr) && Unsafe.As<LuaTable>(tr!).Metatable is null) TOps.Set(tr!, key, val);
                    else Ops.NewIndex(t, key, val);
                    break;
                }

                case OpCode.NewTable:
                    Unsafe.Add(ref regs, TCode.A(w)) = TOps.New(e, TCode.B(w), TCode.C(w));
                    break;
                case OpCode.Self:
                {
                    var a = TCode.A(w);
                    var c = TCode.C(w);
                    var obj = Unsafe.Add(ref regs, TCode.B(w));
                    ref readonly var key = ref c >= Instr.RkConstant ? ref k[c - Instr.RkConstant] : ref Unsafe.Add(ref regs, c);
                    Unsafe.Add(ref regs, a + 1) = obj;
                    Unsafe.Add(ref regs, a) = Index(obj, key);
                    break;
                }

                case OpCode.TForLoop:
                {
                    var a = TCode.A(w);
                    if (Unsafe.Add(ref regs, a).Ref is not NativeFunction iter)
                        throw new LuaException("generic for over a Lua function iterator is not in the subset");
                    var results = th.NativeResults.AsSpan();
                    var nvars = TCode.C(w);
                    var got = iter.Callback(MemoryMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref regs, a + 1), 2), results);
                    for (var i = 0; i < nvars; i++) Unsafe.Add(ref regs, a + 3 + i) = i < got ? results[i] : default;
                    ref readonly var first = ref Unsafe.Add(ref regs, a + 3);
                    if (!first.IsNil) Unsafe.Add(ref regs, a + 2) = first;
                    else pc++;
                    break;
                }
                case OpCode.Add:
                case OpCode.Sub:
                case OpCode.Mul:
                case OpCode.Div:
                case OpCode.Mod:
                case OpCode.Pow:
                {
                    var b = TCode.B(w);
                    var c = TCode.C(w);
                    ref readonly var rb = ref b >= Instr.RkConstant ? ref k[b - Instr.RkConstant] : ref Unsafe.Add(ref regs, b);
                    ref readonly var rc = ref c >= Instr.RkConstant ? ref k[c - Instr.RkConstant] : ref Unsafe.Add(ref regs, c);
                    var op = TCode.Op(w);
                    if (rb.IsNumber && rc.IsNumber)
                    {
                        var x = rb.Number;
                        var y = rc.Number;
                        Unsafe.Add(ref regs, TCode.A(w)) = Value.FromNumber(op switch
                        {
                            OpCode.Add => x + y,
                            OpCode.Sub => x - y,
                            OpCode.Mul => x * y,
                            OpCode.Div => x / y,
                            OpCode.Mod => Ops.Mod(x, y),
                            _ => Math.Pow(x, y),
                        });
                    }
                    else
                    {
                        Unsafe.Add(ref regs, TCode.A(w)) = Ops.Arith(op, rb, rc);
                    }

                    break;
                }

                case OpCode.Unm:
                {
                    ref readonly var rb = ref Unsafe.Add(ref regs, TCode.B(w));
                    Unsafe.Add(ref regs, TCode.A(w)) = rb.IsNumber ? Value.FromNumber(-rb.Number) : Ops.Unm(rb);
                    break;
                }

                case OpCode.Not:
                    Unsafe.Add(ref regs, TCode.A(w)) = Value.FromBool(!Unsafe.Add(ref regs, TCode.B(w)).IsTruthy);
                    break;
                case OpCode.Len:
                    Unsafe.Add(ref regs, TCode.A(w)) = Ops.Len(Unsafe.Add(ref regs, TCode.B(w)));
                    break;
                case OpCode.Concat:
                    Unsafe.Add(ref regs, TCode.A(w)) = Ops.Concat(Unsafe.Add(ref regs, TCode.B(w)), Unsafe.Add(ref regs, TCode.C(w)));
                    break;
                case OpCode.Jmp:
                    pc += TCode.SBx(w);
                    break;
                case OpCode.Eq:
                case OpCode.Lt:
                case OpCode.Le:
                {
                    var b = TCode.B(w);
                    var c = TCode.C(w);
                    ref readonly var rb = ref b >= Instr.RkConstant ? ref k[b - Instr.RkConstant] : ref Unsafe.Add(ref regs, b);
                    ref readonly var rc = ref c >= Instr.RkConstant ? ref k[c - Instr.RkConstant] : ref Unsafe.Add(ref regs, c);
                    bool result;
                    var op = TCode.Op(w);
                    if (rb.IsNumber && rc.IsNumber)
                    {
                        var x = rb.Number;
                        var y = rc.Number;
                        result = op == OpCode.Eq ? x == y : op == OpCode.Lt ? x < y : x <= y;
                    }
                    else
                    {
                        result = op == OpCode.Eq ? rb.Equals(rc) : op == OpCode.Lt ? Ops.Lt(rb, rc) : Ops.Le(rb, rc);
                    }

                    if (result != (TCode.A(w) != 0)) pc++;
                    break;
                }

                case OpCode.Test:
                    if (Unsafe.Add(ref regs, TCode.A(w)).IsTruthy != (TCode.C(w) != 0)) pc++;
                    break;
                case OpCode.Call:
                {
                    var func = @base + TCode.A(w);
                    var nargs = TCode.B(w) - 1;
                    var nres = TCode.C(w) - 1;
                    var fv = stack[func];
                    if (fv.Ref is LuaClosure callee)
                    {
                        var cp = callee.Proto;
                        var nb = func + 1;
                        if (nb + cp.FrameSize > stack.Length)
                        {
                            th.EnsureStack(nb + cp.FrameSize);
                            stack = th.Stack;
                        }

                        for (var i = nargs; i < cp.NumParams; i++) stack[nb + i] = default;
                        if (TMode.IsReentrant)
                        {
                            if (depth + 1 >= th.MaxDepth || !RuntimeHelpers.TryEnsureSufficientExecutionStack())
                            {
                                e.ReentrantDepth = depth + 1;
                                throw new LuaException("stack overflow");
                            }

                            Execute(e, callee, nb, func, nres, depth + 1);
                            stack = th.Stack;
                            regs = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(stack), @base);
                        }
                        else
                        {
                            th.Frames[depth].Pc = pc;
                            depth++;
                            th.EnsureFrames(depth);
                            th.Frames[depth] = new CallInfo { Closure = callee, Base = nb, Pc = 0, ReturnTo = func, Results = nres };
                            cl = callee;
                            p = cp;
                            code = TCode.Of(p);
                            k = p.K;
                            @base = nb;
                            pc = 0;
                            regs = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(stack), @base);
                        }
                    }
                    else if (fv.Ref is NativeFunction nf)
                    {
                        Ops.CallNative(th, nf, func, nargs, nres);
                        stack = th.Stack;
                        regs = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(stack), @base);
                    }
                    else
                    {
                        throw Ops.NotCallable(fv);
                    }

                    break;
                }

                case OpCode.TailCall:
                {
                    var func = @base + TCode.A(w);
                    var nargs = TCode.B(w) - 1;
                    var fv = stack[func];
                    if (fv.Ref is LuaClosure callee)
                    {
                        // Replace the frame: same base, depth, ReturnTo and Results; a reentrant frame loops instead.
                        var cp = callee.Proto;
                        Ops.ReplaceFrame(th, @base, func, nargs, cp);
                        stack = th.Stack;
                        if (!TMode.IsReentrant)
                        {
                            ref var ci = ref th.Frames[depth];
                            ci.Closure = callee;
                            ci.Pc = 0;
                            ci.TailCalls++;
                        }

                        cl = callee;
                        p = cp;
                        code = TCode.Of(p);
                        k = p.K;
                        pc = 0;
                        regs = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(stack), @base);
                    }
                    else if (fv.Ref is NativeFunction nf)
                    {
                        // A .NET callee: an ordinary call for as many results as the frame wants; RETURN A 0 passes them on.
                        Ops.TailNative(th, nf, func, nargs, TMode.IsReentrant ? entryResults : th.Frames[depth].Results);
                        stack = th.Stack;
                        regs = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(stack), @base);
                    }
                    else
                    {
                        throw Ops.NotCallable(fv);
                    }

                    break;
                }

                case OpCode.Return:
                {
                    var a = TCode.A(w);
                    var n = TCode.B(w) - 1;
                    if (th.OpenUpvals is not null && th.OpenUpvals.Index >= @base) th.CloseUpvals(@base);
                    int dst, want;
                    if (TMode.IsReentrant)
                    {
                        dst = entryReturnTo;
                        want = entryResults;
                    }
                    else
                    {
                        ref var ci = ref th.Frames[depth];
                        dst = ci.ReturnTo;
                        want = ci.Results;
                    }

                    if (n < 0) n = want;
                    for (var i = 0; i < want; i++) stack[dst + i] = i < n ? stack[@base + a + i] : default;
                    if (TMode.IsReentrant || depth == entryDepth) return;
                    depth--;
                    ref var caller = ref th.Frames[depth];
                    cl = caller.Closure;
                    p = cl.Proto;
                    code = TCode.Of(p);
                    k = p.K;
                    @base = caller.Base;
                    pc = caller.Pc;
                    regs = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(stack), @base);
                    break;
                }

                case OpCode.ForPrep:
                {
                    var a = TCode.A(w);
                    ref var init = ref Unsafe.Add(ref regs, a);
                    ref readonly var limit = ref Unsafe.Add(ref regs, a + 1);
                    ref readonly var step = ref Unsafe.Add(ref regs, a + 2);
                    if (!init.IsNumber || !limit.IsNumber || !step.IsNumber) throw new LuaException("'for' initial value, limit and step must be numbers");
                    init = Value.FromNumber(init.Number - step.Number);
                    pc += TCode.SBx(w);
                    break;
                }

                case OpCode.ForLoop:
                {
                    var a = TCode.A(w);
                    ref var idx = ref Unsafe.Add(ref regs, a);
                    var step = Unsafe.Add(ref regs, a + 2).Number;
                    var i = idx.Number + step;
                    var limit = Unsafe.Add(ref regs, a + 1).Number;
                    if (step > 0 ? i <= limit : i >= limit)
                    {
                        pc += TCode.SBx(w);
                        idx = Value.FromNumber(i);
                        Unsafe.Add(ref regs, a + 3) = idx;
                    }

                    break;
                }

                case OpCode.Closure:
                    Unsafe.Add(ref regs, TCode.A(w)) = Ops.MakeClosure(th, p.Protos[TCode.Bx(w)], cl, @base);
                    break;
                case OpCode.Close:
                    th.CloseUpvals(@base + TCode.A(w));
                    break;
                default:
                    throw new InvalidOperationException($"bad opcode {TCode.Op(w)}");
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Value Index(in Value t, in Value key)
    {
        var r = t.Ref;
        if (TOps.Is(r))
        {
            var v = TOps.Get(r!, key);
            if (v.IsNil)
            {
                var table = Unsafe.As<LuaTable>(r!);
                if (table.Metatable is not null) v = Ops.IndexMiss(table, key);
            }

            return v;
        }

        return Ops.Index(t, key);
    }
}
