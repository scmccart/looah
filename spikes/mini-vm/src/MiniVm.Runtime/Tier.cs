using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MiniVm.Frontend;

namespace MiniVm;

/// <summary>
/// Whether the host allows the compiled tier (tiered IL compiler spike, design D5): a trimming feature switch,
/// <c>Looah.IlTier</c>, on by default. Install the tier only under
/// <c>if (RuntimeFeature.IsDynamicCodeSupported &amp;&amp; TierFeature.IsEnabled)</c>: under NativeAOT the first check is a
/// constant false, so the branch and every reference to the tier are removed, and setting the switch to false in the
/// project does the same for trimmed JIT apps. (A <c>[FeatureGuard]</c> property combining the two would be neater,
/// but the trim analyzer rejects a guard body other than the bare <c>RuntimeFeature</c> check, IL4000.)
/// </summary>
public static class TierFeature
{
    [FeatureSwitchDefinition("Looah.IlTier")]
    public static bool IsEnabled => !AppContext.TryGetSwitch("Looah.IlTier", out var on) || on;
}

/// <summary>
/// What compiled code calls (design D1). Each operation is the interpreter's handler with the operands as
/// arguments; the JIT inlines the small ones into the compiled method, where the operands are constants, which is
/// what removes decode and dispatch. Registers arrive as <c>ref</c>s: into the stack (shared-stack variant) or to
/// IL locals (locals variant). The helpers compiled code calls out of line are marked
/// <see cref="MethodImplOptions.AggressiveOptimization"/>: the dynamic methods are compiled fully optimized at once, and
/// Tier-0 helpers otherwise held compiled code back for its first several calls (the warm-up curves in RESULTS-iltier.md).
/// </summary>
public static class TierOps
{
    // ---- frame access ----

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref Value Regs(LuaThread th, int @base) => ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(th.Stack), @base);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Base(LuaThread th) => th.Frames[th.Depth].Base;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static LuaClosure Closure(LuaThread th) => th.Frames[th.Depth].Closure;

    // ---- loads and stores ----

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void LoadBool(ref Value dst, bool b) => dst = Value.FromBool(b);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void GetUpval(LuaClosure cl, int i, ref Value dst) => dst = cl.Upvals[i].Get();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetUpval(LuaClosure cl, int i, in Value src) => cl.Upvals[i].Set(src);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void GetGlobal(LuaEngine e, in Value key, ref Value dst) => dst = e.Globals.Get(key);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetGlobal(LuaEngine e, in Value key, in Value src) => e.Globals.Set(key, src);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void GetTable(ref Value dst, in Value t, in Value key) => dst = Resumable.Index(t, key);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetTable(in Value t, in Value key, in Value val)
    {
        if (t.Ref is LuaTable { Metatable: null } table) table.Set(key, val);
        else Ops.NewIndex(t, key, val);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void NewTable(LuaEngine e, ref Value dst, int narr, int nhash) => dst = e.NewTable(narr, nhash);

    /// <summary>R(A+1) = R(B); R(A) = R(B)[key]. R(B) is read first: it may be R(A+1).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Self(ref Value a, ref Value a1, in Value obj, in Value key)
    {
        var o = obj;
        var kk = key;
        a1 = o;
        a = Resumable.Index(o, kk);
    }

    // ---- arithmetic ----

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Add(ref Value dst, in Value b, in Value c)
    {
        if (b.IsNumber && c.IsNumber) dst = Value.FromNumber(b.Number + c.Number);
        else dst = ArithSlow(OpCode.Add, b, c);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Sub(ref Value dst, in Value b, in Value c)
    {
        if (b.IsNumber && c.IsNumber) dst = Value.FromNumber(b.Number - c.Number);
        else dst = ArithSlow(OpCode.Sub, b, c);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Mul(ref Value dst, in Value b, in Value c)
    {
        if (b.IsNumber && c.IsNumber) dst = Value.FromNumber(b.Number * c.Number);
        else dst = ArithSlow(OpCode.Mul, b, c);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Div(ref Value dst, in Value b, in Value c)
    {
        if (b.IsNumber && c.IsNumber) dst = Value.FromNumber(b.Number / c.Number);
        else dst = ArithSlow(OpCode.Div, b, c);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Mod(ref Value dst, in Value b, in Value c)
    {
        if (b.IsNumber && c.IsNumber) dst = Value.FromNumber(Ops.Mod(b.Number, c.Number));
        else dst = ArithSlow(OpCode.Mod, b, c);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Pow(ref Value dst, in Value b, in Value c)
    {
        if (b.IsNumber && c.IsNumber) dst = Value.FromNumber(Math.Pow(b.Number, c.Number));
        else dst = ArithSlow(OpCode.Pow, b, c);
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Value ArithSlow(OpCode op, in Value b, in Value c) => Ops.Arith(op, b, c);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Unm(ref Value dst, in Value b) => dst = b.IsNumber ? Value.FromNumber(-b.Number) : Ops.Unm(b);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Not(ref Value dst, in Value b) => dst = Value.FromBool(!b.IsTruthy);

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void Len(ref Value dst, in Value b) => dst = Ops.Len(b);

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void Concat(ref Value dst, in Value b, in Value c) => dst = Ops.Concat(b, c);

    // ---- comparisons and tests ----

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool Eq(in Value b, in Value c) => b.IsNumber && c.IsNumber ? b.Number == c.Number : b.Equals(c);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool Lt(in Value b, in Value c) => b.IsNumber && c.IsNumber ? b.Number < c.Number : Ops.Lt(b, c);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool Le(in Value b, in Value c) => b.IsNumber && c.IsNumber ? b.Number <= c.Number : Ops.Le(b, c);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool Truthy(in Value v) => v.IsTruthy;

    // ---- numeric for ----

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ForPrep(ref Value init, in Value limit, in Value step)
    {
        if (!init.IsNumber || !limit.IsNumber || !step.IsNumber) throw new LuaException("'for' initial value, limit and step must be numbers");
        init = Value.FromNumber(init.Number - step.Number);
    }

    /// <summary>Steps the loop; true (and the visible copy updated) while it continues.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool ForLoop(ref Value idx, in Value limit, in Value step, ref Value visible)
    {
        var s = step.Number;
        var i = idx.Number + s;
        var l = limit.Number;
        if (s > 0 ? i <= l : i >= l)
        {
            idx = Value.FromNumber(i);
            visible = idx;
            return true;
        }

        return false;
    }

    /// <summary>Generic for over a native iterator (the subset's only kind), on stack registers.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static bool TForLoop(LuaThread th, int @base, int a, int nvars)
    {
        ref var regs = ref Regs(th, @base);
        if (Unsafe.Add(ref regs, a).Ref is not NativeFunction iter)
            throw new LuaException("generic for over a Lua function iterator is not in the subset");
        var results = th.NativeResults.AsSpan();
        var got = iter.Callback(MemoryMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref regs, a + 1), 2), results);
        for (var i = 0; i < nvars; i++) Unsafe.Add(ref regs, a + 3 + i) = i < got ? results[i] : default;
        ref readonly var first = ref Unsafe.Add(ref regs, a + 3);
        if (first.IsNil) return false;
        Unsafe.Add(ref regs, a + 2) = first;
        return true;
    }

    // ---- closures ----

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void MakeClosure(LuaThread th, LuaClosure cl, int protoIndex, int @base, ref Value dst) =>
        dst = Ops.MakeClosure(th, cl.Proto.Protos[protoIndex], cl, @base);

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void Close(LuaThread th, int level) => th.CloseUpvals(level);

    // ---- calls (design D2, D3) ----

    /// <summary>
    /// <c>CALL A B C</c> from compiled code, with the frame's registers in the stack. Saves <paramref name="resumePc"/>
    /// so the interpreter can continue this frame after a yield. Returns true if the callee yielded: the compiled
    /// code must return at once.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static bool Call(LuaEngine e, LuaThread th, int @base, int a, int b, int c, int resumePc)
    {
        th.Frames[th.Depth].Pc = resumePc;
        var func = @base + a;
        if (th.Stack[func].Ref is LuaClosure callee) return CallClosure(e, th, callee, func, b - 1, c - 1);
        return CallOther(e, th, func, b - 1, c - 1);
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static bool CallOther(LuaEngine e, LuaThread th, int func, int nargs, int nres)
    {
        var stack = th.Stack;
        var fv = stack[func];
        if (fv.Ref is PCallFunction)
        {
            if (nargs < 1) throw new LuaException("bad argument #1 to 'pcall' (value expected)");
            stack[func] = Value.True;
            func++;
            nargs--;
            nres = nres <= 0 ? 0 : nres - 1;
            fv = stack[func];
            if (fv.Ref is ContextFunction pcf) return CallContext(e, th, pcf, func, nargs, nres, protectedCall: true);
            if (fv.Ref is LuaClosure pcl) return CallProtected(e, th, pcl, func, nargs, nres);
            Resumable.ProtectedNative(th, fv, func, nargs, nres);
            return false;
        }

        switch (fv.Ref)
        {
            case NativeFunction nf:
                th.Top = func + 1 + nargs;
                Ops.CallNative(th, nf, func, nargs, nres);
                return false;
            case ContextFunction cf:
                return CallContext(e, th, cf, func, nargs, nres, protectedCall: false);
            default:
                throw Ops.NotCallable(fv);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static bool CallContext(LuaEngine e, LuaThread th, ContextFunction cf, int func, int nargs, int nres, bool protectedCall)
    {
        th.Top = func + 1 + nargs;
        var results = th.NativeResults.AsSpan();
        int got;
        try
        {
            var ctx = new LuaCallContext(e, th, th.Stack.AsSpan(func + 1, nargs), results);
            got = cf.Callback(ref ctx);
        }
        catch (Exception ex) when (protectedCall)
        {
            Resumable.SetProtectedError(th.Stack, func, nres, ex);
            return false;
        }

        if (got == LuaCallContext.YieldMarker)
        {
            th.PendingFunc = func;
            th.PendingResults = nres;
            th.PendingProtected = protectedCall;
            return true;
        }

        var stack = th.Stack;
        for (var i = 0; i < nres; i++) stack[func + i] = i < got ? results[i] : default;
        return false;
    }

    /// <summary>Pushes a Lua callee's frame exactly as the interpreter does; returns the compiled entry point, if any.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static CompiledFunction? Push(LuaEngine e, LuaThread th, LuaClosure callee, int func, int nargs, int nres, byte flags)
    {
        var cp = callee.Proto;
        var nb = func + 1;
        if (nb + cp.FrameSize > th.Stack.Length) th.EnsureStack(nb + cp.FrameSize);
        var stack = th.Stack;
        for (var i = nargs; i < cp.NumParams; i++) stack[nb + i] = default;
        var depth = th.Depth + 1;
        if (depth >= th.Frames.Length) th.EnsureFrames(depth);
        th.Frames[depth] = new CallInfo { Closure = callee, Base = nb, Pc = 0, ReturnTo = func, Results = nres, Flags = flags };
        th.Depth = depth;
        var jit = cp.Compiled;
        if (jit is null && e.Tier is { } tier && ++cp.Calls == tier.CallThreshold) jit = tier.Request(cp);
        return jit;
    }

    /// <summary>Runs the callee compiled, or in a nested interpreter loop that stops when it returns.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool CallClosure(LuaEngine e, LuaThread th, LuaClosure callee, int func, int nargs, int nres)
    {
        var jit = Push(e, th, callee, func, nargs, nres, 0);
        return jit is not null && StackOk(th.Depth) ? RunCompiled(e, th, jit) : Resumable.Run(e, th, th.Depth);
    }

    /// <summary>
    /// The trampoline (tail-call spike, design D3): runs the compiled frame at <c>th.Depth</c>, then whatever its tail
    /// calls put in that frame, compiled or interpreted, until the chain returns (false) or yields (true).
    /// </summary>
    public static bool RunCompiled(LuaEngine e, LuaThread th, CompiledFunction jit)
    {
        var depth = th.Depth;
        while (true)
        {
            var r = jit(e, th);
            if (r != CompiledResult.TailCall) return r == CompiledResult.Yielded;
            var cp = th.Frames[depth].Closure.Proto;
            var next = cp.Compiled;
            if (next is null && e.Tier is { } tier && ++cp.Calls == tier.CallThreshold) next = tier.Request(cp);
            if (next is null) return Resumable.Run(e, th, depth);
            jit = next;
        }
    }

    /// <summary>
    /// <c>TAILCALL A B</c> from compiled code: 2 when a Lua callee replaced the frame (the compiled function returns
    /// <see cref="CompiledResult.TailCall"/>), otherwise an ordinary call for the frame's results: 1 if it yielded, 0 to
    /// carry on to the <c>RETURN A 0</c> after it.
    /// </summary>
    /// <summary>
    /// Option (b) for measurement: a compiled Lua callee is called as an ordinary .NET call while the stack has room, so
    /// frames build up to the frame limit; anything else goes through <see cref="TailCall"/>.
    /// </summary>
    public static int TailCallDirect(LuaEngine e, LuaThread th, int @base, int a, int b, int resumePc)
    {
        var want = th.Frames[th.Depth].Results;
        if (want >= 0 && th.Stack[@base + a].Ref is LuaClosure { Proto.Compiled: not null } && StackOk(th.Depth))
            return Call(e, th, @base, a, b, want + 1, resumePc) ? 1 : 0;
        return TailCall(e, th, @base, a, b, resumePc);
    }

    public static int TailCall(LuaEngine e, LuaThread th, int @base, int a, int b, int resumePc)
    {
        var func = @base + a;
        if (th.Stack[func].Ref is LuaClosure callee)
        {
            Ops.ReplaceFrame(th, @base, func, b - 1, callee.Proto);
            ref var ci = ref th.Frames[th.Depth];
            ci.Closure = callee;
            ci.Pc = 0;
            ci.TailCalls++;
            return 2;
        }

        return Call(e, th, @base, a, b, th.Frames[th.Depth].Results + 1, resumePc) ? 1 : 0;
    }

    /// <summary><c>pcall</c> of a Lua function from compiled code: an error lands in the status slot, as in the interpreter.</summary>
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static bool CallProtected(LuaEngine e, LuaThread th, LuaClosure callee, int func, int nargs, int nres)
    {
        var jit = Push(e, th, callee, func, nargs, nres, CallInfo.ProtectedFlag);
        var depth = th.Depth;
        try
        {
            return jit is not null && StackOk(depth) ? RunCompiled(e, th, jit) : Resumable.Run(e, th, depth);
        }
        catch (Exception ex)
        {
            th.CloseUpvals(func + 1);
            Resumable.SetProtectedError(th.Stack, func, nres, ex);
            th.Depth = depth - 1;
            return false;
        }
    }

    /// <summary>
    /// Whether there is .NET stack for one more compiled frame, on compiled -> compiled calls. Probed every 8th
    /// frame depth: a chain of compiled calls starts from an interpreter entry, which probes every time, and passes a
    /// probe at least every 8 levels after that, far inside the probe's margin. When the stack runs low, deeper calls
    /// stay in one interpreter loop instead of nesting, and that loop keeps them (it probes on every call).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool StackOk(int depth) => (depth & 7) != 0 || RuntimeHelpers.TryEnsureSufficientExecutionStack();

    /// <summary><c>RETURN A B</c>: results from the stack to the caller's slot, then the frame is popped.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void Return(LuaThread th, int @base, int a, int n)
    {
        if (th.OpenUpvals is not null && th.OpenUpvals.Index >= @base) th.CloseUpvals(@base);
        ref var ci = ref th.Frames[th.Depth];
        var dst = ci.ReturnTo;
        var want = ci.Results;
        if (n < 0) n = want >= 0 ? want : th.TailResults; // RETURN A 0 after a tail call
        if (want < 0)
        {
            want = n;
            th.TransferCount = n;
        }

        var stack = th.Stack;
        for (var i = 0; i < want; i++) stack[dst + i] = i < n ? stack[@base + a + i] : default;
        th.Depth--;
    }
}
