using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MiniVm.Frontend;

namespace MiniVm;

/// <summary>
/// The resumable interpreter (calls-and-coroutines spike): the chosen dispatch (packed words, one <c>switch</c>,
/// non-reentrant frames; D-017/D-018) restructured so that every entry starts from the thread's saved frame
/// state. That one property gives coroutines (a yield returns from the loop, a resume re-enters it), <c>pcall</c>
/// as a frame (an error unwinds the frame array to the protected frame and re-enters the loop), and
/// continuations for .NET functions that yield. Tables go through one virtual call (D-021).
/// </summary>
public static class Resumable
{
    /// <summary>
    /// Runs <paramref name="th"/> from its innermost frame until the frame at <paramref name="stopDepth"/> returns
    /// (false) or the coroutine yields (true). Lua errors unwind to the innermost <c>pcall</c> frame above
    /// <paramref name="stopDepth"/>; with none, the frames down to <paramref name="stopDepth"/> are dropped and
    /// the error propagates as a <see cref="LuaException"/>.
    /// </summary>
    public static bool Run(LuaEngine e, LuaThread th, int stopDepth, Exception? pending = null)
    {
        while (true)
        {
            // Errors are only rethrown after the catch block has finished. A throw from inside a catch nests the
            // exception dispatch on the stack, and with one Run per nested host call or resume that overflows.
            Exception? escaping = pending is null ? null : Unwind(th, stopDepth, pending);
            pending = null;
            if (escaping is null)
            {
                try
                {
                    return Execute(e, th, stopDepth);
                }
                catch (Exception ex)
                {
                    escaping = Unwind(th, stopDepth, ex);
                }
            }

            if (escaping is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(escaping);
        }
    }

    /// <summary>
    /// Unwinds to the innermost <c>pcall</c> frame above <paramref name="stopDepth"/> and returns null, or, with no such
    /// frame, drops the frames and returns the <see cref="LuaException"/> (with a traceback) for the caller to throw.
    /// </summary>
    private static Exception? Unwind(LuaThread th, int stopDepth, Exception ex)
    {
        var err = ex is LuaException le ? le.Value : Value.FromObject(ex);
        var d = th.Depth;
        while (d > stopDepth && (th.Frames[d].Flags & CallInfo.ProtectedFlag) == 0) d--;
        if (d <= stopDepth)
        {
            var trace = Traceback(th, stopDepth);
            if (stopDepth >= 0) th.CloseUpvals(th.Frames[stopDepth].Base);
            th.Depth = stopDepth - 1;
            if (ex is LuaException lex)
            {
                lex.LuaTraceback ??= trace;
                return lex;
            }

            return new LuaException(err, trace, ex);
        }

        // The protected frame d's caller (d - 1) continues with false, err.
        ref var ci = ref th.Frames[d];
        th.CloseUpvals(ci.Base);
        var status = ci.ReturnTo - 1;
        var stack = th.Stack;
        stack[status] = Value.False;
        for (var i = 1; i <= ci.Results; i++) stack[status + i] = i == 1 ? err : default;
        th.Depth = d - 1;
        return null;
    }

    private static string Traceback(LuaThread th, int stopDepth)
    {
        var sb = new System.Text.StringBuilder("stack traceback:");
        for (var d = th.Depth; d >= stopDepth && d >= 0; d--)
        {
            sb.Append("\n\tin function '").Append(th.Frames[d].Closure.Proto.Name).Append('\'');

            // As PUC-Rio 5.1: one line for each tail call that replaced this frame (tail-call spike, design D5).
            for (var t = 0; t < th.Frames[d].TailCalls; t++) sb.Append("\n\t(tail call): ?");
        }

        return sb.ToString();
    }

    private static bool Execute(LuaEngine e, LuaThread th, int stopDepth)
    {
        var globals = e.Globals;
        var depth = th.Depth;
        ref var frame = ref th.Frames[depth];
        var cl = frame.Closure;
        var p = cl.Proto;
        var code = p.Packed;
        var k = p.K;
        var stack = th.Stack;
        var @base = frame.Base;
        var pc = frame.Pc;
        ref var regs = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(stack), @base);

        // A frame entered at its start whose function is compiled runs compiled (tiered IL compiler spike). A frame
        // resumed mid-function (after a yield or a caught error) always continues here, from its saved pc.
        if (pc == 0 && p.Compiled is null && e.Tier is { } entryTier && ++p.Calls == entryTier.CallThreshold) entryTier.Request(p);
        while (pc == 0 && p.Compiled is { } entry && RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            var outcome = entry(e, th);
            if (outcome == CompiledResult.Yielded) return true;
            if (outcome == CompiledResult.TailCall)
            {
                // The frame now holds the tail-called function at pc 0: run it, compiled or here.
                cl = th.Frames[depth].Closure;
                p = cl.Proto;
                code = p.Packed;
                k = p.K;
                stack = th.Stack;
                regs = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(stack), @base);
                if (p.Compiled is null && e.Tier is { } tailTier && ++p.Calls == tailTier.CallThreshold) tailTier.Request(p);
                continue;
            }

            if (depth == stopDepth) return false;
            depth = th.Depth;
            ref var caller = ref th.Frames[depth];
            cl = caller.Closure;
            p = cl.Proto;
            code = p.Packed;
            k = p.K;
            stack = th.Stack;
            @base = caller.Base;
            pc = caller.Pc;
            regs = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(stack), @base);
        }

        while (true)
        {
            var w = code[pc++];
            switch (PackedCode.Op(w))
            {
                case OpCode.Move:
                    Unsafe.Add(ref regs, PackedCode.A(w)) = Unsafe.Add(ref regs, PackedCode.B(w));
                    break;
                case OpCode.LoadK:
                    Unsafe.Add(ref regs, PackedCode.A(w)) = k[PackedCode.Bx(w)];
                    break;
                case OpCode.LoadBool:
                    Unsafe.Add(ref regs, PackedCode.A(w)) = Value.FromBool(PackedCode.B(w) != 0);
                    if (PackedCode.C(w) != 0) pc++;
                    break;
                case OpCode.LoadNil:
                {
                    var a = PackedCode.A(w);
                    for (var i = a + PackedCode.B(w); i >= a; i--) Unsafe.Add(ref regs, i) = default;
                    break;
                }

                case OpCode.GetUpval:
                    Unsafe.Add(ref regs, PackedCode.A(w)) = cl.Upvals[PackedCode.B(w)].Get();
                    break;
                case OpCode.SetUpval:
                    cl.Upvals[PackedCode.B(w)].Set(Unsafe.Add(ref regs, PackedCode.A(w)));
                    break;
                case OpCode.GetGlobal:
                    Unsafe.Add(ref regs, PackedCode.A(w)) = globals.Get(k[PackedCode.Bx(w)]);
                    break;
                case OpCode.SetGlobal:
                    globals.Set(k[PackedCode.Bx(w)], Unsafe.Add(ref regs, PackedCode.A(w)));
                    break;
                case OpCode.GetTable:
                {
                    ref readonly var t = ref Unsafe.Add(ref regs, PackedCode.B(w));
                    var c = PackedCode.C(w);
                    ref readonly var key = ref c >= Instr.RkConstant ? ref k[c - Instr.RkConstant] : ref Unsafe.Add(ref regs, c);
                    Unsafe.Add(ref regs, PackedCode.A(w)) = Index(t, key);
                    break;
                }

                case OpCode.SetTable:
                {
                    var b = PackedCode.B(w);
                    var c = PackedCode.C(w);
                    ref readonly var key = ref b >= Instr.RkConstant ? ref k[b - Instr.RkConstant] : ref Unsafe.Add(ref regs, b);
                    ref readonly var val = ref c >= Instr.RkConstant ? ref k[c - Instr.RkConstant] : ref Unsafe.Add(ref regs, c);
                    ref readonly var t = ref Unsafe.Add(ref regs, PackedCode.A(w));
                    if (t.Ref is LuaTable { Metatable: null } table) table.Set(key, val);
                    else Ops.NewIndex(t, key, val);
                    break;
                }

                case OpCode.NewTable:
                    Unsafe.Add(ref regs, PackedCode.A(w)) = e.NewTable(PackedCode.B(w), PackedCode.C(w));
                    break;
                case OpCode.Self:
                {
                    var a = PackedCode.A(w);
                    var c = PackedCode.C(w);
                    var obj = Unsafe.Add(ref regs, PackedCode.B(w));
                    ref readonly var key = ref c >= Instr.RkConstant ? ref k[c - Instr.RkConstant] : ref Unsafe.Add(ref regs, c);
                    Unsafe.Add(ref regs, a + 1) = obj;
                    Unsafe.Add(ref regs, a) = Index(obj, key);
                    break;
                }

                case OpCode.TForLoop:
                {
                    var a = PackedCode.A(w);
                    if (Unsafe.Add(ref regs, a).Ref is not NativeFunction iter)
                        throw new LuaException("generic for over a Lua function iterator is not in the subset");
                    var results = th.NativeResults.AsSpan();
                    var nvars = PackedCode.C(w);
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
                    var b = PackedCode.B(w);
                    var c = PackedCode.C(w);
                    ref readonly var rb = ref b >= Instr.RkConstant ? ref k[b - Instr.RkConstant] : ref Unsafe.Add(ref regs, b);
                    ref readonly var rc = ref c >= Instr.RkConstant ? ref k[c - Instr.RkConstant] : ref Unsafe.Add(ref regs, c);
                    var op = PackedCode.Op(w);
                    if (rb.IsNumber && rc.IsNumber)
                    {
                        var x = rb.Number;
                        var y = rc.Number;
                        Unsafe.Add(ref regs, PackedCode.A(w)) = Value.FromNumber(op switch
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
                        Unsafe.Add(ref regs, PackedCode.A(w)) = Ops.Arith(op, rb, rc);
                    }

                    break;
                }

                case OpCode.Unm:
                {
                    ref readonly var rb = ref Unsafe.Add(ref regs, PackedCode.B(w));
                    Unsafe.Add(ref regs, PackedCode.A(w)) = rb.IsNumber ? Value.FromNumber(-rb.Number) : Ops.Unm(rb);
                    break;
                }

                case OpCode.Not:
                    Unsafe.Add(ref regs, PackedCode.A(w)) = Value.FromBool(!Unsafe.Add(ref regs, PackedCode.B(w)).IsTruthy);
                    break;
                case OpCode.Len:
                    Unsafe.Add(ref regs, PackedCode.A(w)) = Ops.Len(Unsafe.Add(ref regs, PackedCode.B(w)));
                    break;
                case OpCode.Concat:
                    Unsafe.Add(ref regs, PackedCode.A(w)) = e.Strings is { } sc
                        ? sc.Concat(Unsafe.Add(ref regs, PackedCode.B(w)), Unsafe.Add(ref regs, PackedCode.C(w)))
                        : Ops.Concat(Unsafe.Add(ref regs, PackedCode.B(w)), Unsafe.Add(ref regs, PackedCode.C(w)));
                    break;
                case OpCode.Jmp:
                    pc += PackedCode.SBx(w);
                    break;
                case OpCode.Eq:
                case OpCode.Lt:
                case OpCode.Le:
                {
                    var b = PackedCode.B(w);
                    var c = PackedCode.C(w);
                    ref readonly var rb = ref b >= Instr.RkConstant ? ref k[b - Instr.RkConstant] : ref Unsafe.Add(ref regs, b);
                    ref readonly var rc = ref c >= Instr.RkConstant ? ref k[c - Instr.RkConstant] : ref Unsafe.Add(ref regs, c);
                    bool result;
                    var op = PackedCode.Op(w);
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

                    if (result != (PackedCode.A(w) != 0)) pc++;
                    break;
                }

                case OpCode.Test:
                    if (Unsafe.Add(ref regs, PackedCode.A(w)).IsTruthy != (PackedCode.C(w) != 0)) pc++;
                    break;
                case OpCode.Call:
                {
                    var func = @base + PackedCode.A(w);
                    var nargs = PackedCode.B(w) - 1;
                    var nres = PackedCode.C(w) - 1;
                    var fv = stack[func];
                    byte flags = 0;
                    if (fv.Ref is not LuaClosure && fv.Ref is PCallFunction)
                    {
                        // pcall(f, ...): f runs in a protected frame one slot up; the status goes in pcall's slot.
                        if (nargs < 1) throw new LuaException("bad argument #1 to 'pcall' (value expected)");
                        stack[func] = Value.True;
                        func++;
                        nargs--;
                        nres = nres <= 0 ? 0 : nres - 1;
                        fv = stack[func];
                        flags = CallInfo.ProtectedFlag;
                        if (fv.Ref is ContextFunction pcf)
                        {
                            // A .NET function under pcall may still yield: the protection travels with the pending call.
                            th.Frames[depth].Pc = pc;
                            th.Top = func + 1 + nargs;
                            var pres = th.NativeResults.AsSpan();
                            int pgot;
                            try
                            {
                                var pctx = new LuaCallContext(e, th, stack.AsSpan(func + 1, nargs), pres);
                                pgot = pcf.Callback(ref pctx);
                            }
                            catch (Exception ex)
                            {
                                SetProtectedError(th.Stack, func, nres, ex);
                                break;
                            }

                            if (pgot == LuaCallContext.YieldMarker)
                            {
                                th.PendingFunc = func;
                                th.PendingResults = nres;
                                th.PendingProtected = true;
                                return true;
                            }

                            stack = th.Stack;
                            for (var i = 0; i < nres; i++) stack[func + i] = i < pgot ? pres[i] : default;
                            regs = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(stack), @base);
                            break;
                        }

                        if (fv.Ref is not LuaClosure)
                        {
                            th.Frames[depth].Pc = pc;
                            ProtectedNative(th, fv, func, nargs, nres);
                            stack = th.Stack;
                            regs = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(stack), @base);
                            break;
                        }
                    }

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
                        th.Frames[depth].Pc = pc;
                        depth++;
                        th.EnsureFrames(depth);
                        th.Frames[depth] = new CallInfo { Closure = callee, Base = nb, Pc = 0, ReturnTo = func, Results = nres, Flags = flags };
                        th.Depth = depth;
                        var jit = cp.Compiled;
                        if (jit is null && e.Tier is { } tier && ++cp.Calls == tier.CallThreshold) jit = tier.Request(cp);
                        // Interpreted -> compiled probes every time: once the stack is low the interpreter must keep the calls.
                        if (jit is not null && RuntimeHelpers.TryEnsureSufficientExecutionStack())
                        {
                            // Compiled callee: it pops its own frame (or yields, leaving it for a later resume).
                            if (TierOps.RunCompiled(e, th, jit)) return true;
                            depth--;
                            stack = th.Stack;
                            regs = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(stack), @base);
                            break;
                        }

                        cl = callee;
                        p = cp;
                        code = p.Packed;
                        k = p.K;
                        @base = nb;
                        pc = 0;
                        regs = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(stack), @base);
                    }
                    else if (fv.Ref is NativeFunction nf)
                    {
                        th.Top = func + 1 + nargs;
                        Ops.CallNative(th, nf, func, nargs, nres);
                        stack = th.Stack;
                        regs = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(stack), @base);
                    }
                    else if (fv.Ref is ContextFunction cf)
                    {
                        th.Frames[depth].Pc = pc;
                        th.Top = func + 1 + nargs;
                        var results = th.NativeResults.AsSpan();
                        var ctx = new LuaCallContext(e, th, stack.AsSpan(func + 1, nargs), results);
                        var got = cf.Callback(ref ctx);
                        if (got == LuaCallContext.YieldMarker)
                        {
                            th.PendingFunc = func;
                            th.PendingResults = nres;
                            th.PendingProtected = false;
                            return true;
                        }

                        Ops.Deliver(th, func, nres, results, got);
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
                    var func = @base + PackedCode.A(w);
                    var nargs = PackedCode.B(w) - 1;
                    var fv = stack[func];
                    if (fv.Ref is not LuaClosure callee)
                    {
                        // pcall, .NET and context functions: an ordinary CALL for as many results as the frame wants
                        // (all, for a host or coroutine entry frame), so yields and pcall work unchanged; the RETURN A 0
                        // after it passes the results on.
                        w = Packed.Encode(new Instr(OpCode.Call, PackedCode.A(w), PackedCode.B(w), th.Frames[depth].Results + 1));
                        goto case OpCode.Call;
                    }

                    // Replace the frame (design D2): same base, depth, ReturnTo, Results and pcall protection.
                    var cp = callee.Proto;
                    Ops.ReplaceFrame(th, @base, func, nargs, cp);
                    stack = th.Stack;
                    ref var tci = ref th.Frames[depth];
                    tci.Closure = callee;
                    tci.Pc = 0;
                    tci.TailCalls++;
                    var jit = cp.Compiled;
                    if (jit is null && e.Tier is { } tier && ++cp.Calls == tier.CallThreshold) jit = tier.Request(cp);
                    if (jit is not null && RuntimeHelpers.TryEnsureSufficientExecutionStack())
                    {
                        // A compiled callee runs the replaced frame and pops it, so carry on as after this frame's RETURN.
                        if (TierOps.RunCompiled(e, th, jit)) return true;
                        if (depth == stopDepth) return false;
                        depth--;
                        ref var back = ref th.Frames[depth];
                        cl = back.Closure;
                        p = cl.Proto;
                        code = p.Packed;
                        k = p.K;
                        @base = back.Base;
                        pc = back.Pc;
                        stack = th.Stack;
                        regs = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(stack), @base);
                        break;
                    }

                    cl = callee;
                    p = cp;
                    code = p.Packed;
                    k = p.K;
                    pc = 0;
                    regs = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(stack), @base);
                    break;
                }

                case OpCode.Return:
                {
                    var a = PackedCode.A(w);
                    var n = PackedCode.B(w) - 1;
                    if (th.OpenUpvals is not null && th.OpenUpvals.Index >= @base) th.CloseUpvals(@base);
                    ref var ci = ref th.Frames[depth];
                    var dst = ci.ReturnTo;
                    var want = ci.Results;
                    if (n < 0) n = want >= 0 ? want : th.TailResults;
                    if (want < 0)
                    {
                        want = n;
                        th.TransferCount = n;
                    }

                    for (var i = 0; i < want; i++) stack[dst + i] = i < n ? stack[@base + a + i] : default;
                    if (depth == stopDepth)
                    {
                        th.Depth = depth - 1;
                        return false;
                    }

                    depth--;
                    th.Depth = depth;
                    ref var caller = ref th.Frames[depth];
                    cl = caller.Closure;
                    p = cl.Proto;
                    code = p.Packed;
                    k = p.K;
                    @base = caller.Base;
                    pc = caller.Pc;
                    regs = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(stack), @base);
                    break;
                }

                case OpCode.ForPrep:
                {
                    var a = PackedCode.A(w);
                    ref var init = ref Unsafe.Add(ref regs, a);
                    ref readonly var limit = ref Unsafe.Add(ref regs, a + 1);
                    ref readonly var step = ref Unsafe.Add(ref regs, a + 2);
                    if (!init.IsNumber || !limit.IsNumber || !step.IsNumber) throw new LuaException("'for' initial value, limit and step must be numbers");
                    init = Value.FromNumber(init.Number - step.Number);
                    pc += PackedCode.SBx(w);
                    break;
                }

                case OpCode.ForLoop:
                {
                    var a = PackedCode.A(w);
                    ref var idx = ref Unsafe.Add(ref regs, a);
                    var step = Unsafe.Add(ref regs, a + 2).Number;
                    var i = idx.Number + step;
                    var limit = Unsafe.Add(ref regs, a + 1).Number;
                    if (step > 0 ? i <= limit : i >= limit)
                    {
                        pc += PackedCode.SBx(w);
                        idx = Value.FromNumber(i);
                        Unsafe.Add(ref regs, a + 3) = idx;
                        if (e.Tier is { } tier && ++p.BackEdges == tier.LoopThreshold && p.Compiled is null) tier.Request(p);
                    }

                    break;
                }

                case OpCode.Closure:
                    Unsafe.Add(ref regs, PackedCode.A(w)) = Ops.MakeClosure(th, p.Protos[PackedCode.Bx(w)], cl, @base);
                    break;
                case OpCode.Close:
                    th.CloseUpvals(@base + PackedCode.A(w));
                    break;
                default:
                    throw new InvalidOperationException($"bad opcode {PackedCode.Op(w)}");
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Value Index(in Value t, in Value key)
    {
        if (t.Ref is LuaTable table)
        {
            var v = table.Get(key);
            return v.IsNil && table.Metatable is not null ? Ops.IndexMiss(table, key) : v;
        }

        return Ops.Index(t, key);
    }

    /// <summary>A protected .NET call failed: its status slot (<c>func - 1</c>) becomes false and the error the first result.</summary>
    internal static void SetProtectedError(Value[] stack, int func, int nres, Exception ex)
    {
        stack[func - 1] = Value.False;
        for (var i = 0; i < nres; i++) stack[func + i] = i == 0 ? (ex is LuaException le ? le.Value : Value.FromObject(ex)) : default;
    }

    /// <summary><c>pcall</c> of a plain .NET function: a .NET try/catch is enough, since it cannot yield.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void ProtectedNative(LuaThread th, Value fv, int func, int nargs, int nres)
    {
        try
        {
            th.Top = func + 1 + nargs;
            if (fv.Ref is NativeFunction nf)
            {
                Ops.CallNative(th, nf, func, nargs, nres);
            }
            else
            {
                throw Ops.NotCallable(fv);
            }
        }
        catch (Exception ex)
        {
            SetProtectedError(th.Stack, func, nres, ex);
        }
    }
}
