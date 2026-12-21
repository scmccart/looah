namespace MiniVm;

public enum ResumeResult
{
    /// <summary>The coroutine yielded; the results are the yielded values.</summary>
    Yielded,
    /// <summary>The coroutine's body returned; the results are its return values. It is now dead.</summary>
    Returned,
    /// <summary>The coroutine raised an error (the single result is the error value). It is now dead.</summary>
    Error,
}

/// <summary>
/// A call being set up on the current thread's stack (design D1): write the arguments into <see cref="Args"/>,
/// then <see cref="Invoke"/>. Nothing is allocated; the result span stays valid until the next call on the thread.
/// </summary>
public readonly ref struct LuaCall
{
    private readonly LuaEngine _engine;
    private readonly LuaThread _thread;
    private readonly int _func;
    private readonly int _nargs;

    internal LuaCall(LuaEngine engine, LuaThread thread, int func, int nargs)
    {
        _engine = engine;
        _thread = thread;
        _func = func;
        _nargs = nargs;
    }

    public Span<Value> Args => _thread.Stack.AsSpan(_func + 1, _nargs);

    public ReadOnlySpan<Value> Invoke() => _engine.InvokeAt(_thread, _func, _nargs);
}

public sealed partial class LuaEngine
{
    /// <summary>Most nested .NET-level entries (host calls into Lua, resumes) at once, like Lua 5.1's <c>LUAI_MAXCCALLS</c>.</summary>
    public const int MaxNativeNesting = 200;

    private int _nativeNesting;

    /// <summary>
    /// Guards each .NET-level re-entry: untrusted Lua could otherwise nest <c>coroutine.resume</c> (or callbacks that
    /// call back into Lua) until the .NET stack overflows, which kills the process. Both a count and the real stack are checked.
    /// </summary>
    private void EnterNative()
    {
        if (_nativeNesting >= MaxNativeNesting || !System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw new LuaException("C stack overflow");
        _nativeNesting++;
    }

    /// <summary>The running thread: the main thread, or the coroutine being resumed.</summary>
    public LuaThread Current { get; private set; }

    /// <summary>Rents stack slots on the current thread for a call to <paramref name="fn"/> with <paramref name="nargs"/> arguments.</summary>
    public LuaCall BeginCall(LuaFunction fn, int nargs)
    {
        if (Variant != Variant.Resumable) throw new InvalidOperationException("host calls need Variant.Resumable");
        var th = Current;
        var func = th.Top;
        th.EnsureStack(func + 2 + nargs);
        th.Stack[func] = Value.FromObject(fn);
        return new LuaCall(this, th, func, nargs);
    }

    /// <summary>Untyped .NET→Lua call: copies up to <c>results.Length</c> results and returns how many the function produced.</summary>
    public int Call(LuaFunction fn, ReadOnlySpan<Value> args, Span<Value> results)
    {
        var call = BeginCall(fn, args.Length);
        args.CopyTo(call.Args);
        var r = call.Invoke();
        var n = Math.Min(r.Length, results.Length);
        r[..n].CopyTo(results);
        results[n..].Clear();
        return r.Length;
    }

    internal ReadOnlySpan<Value> InvokeAt(LuaThread th, int func, int nargs)
    {
        var fv = th.Stack[func];
        var savedTop = th.Top;
        EnterNative();
        var nested = th.Depth >= 0;
        if (nested) th.NestLevel++;
        try
        {
            switch (fv.Ref)
            {
                case LuaClosure cl:
                {
                    var nb = func + 1;
                    th.EnsureStack(nb + cl.Proto.FrameSize + nargs);
                    var stack = th.Stack;
                    for (var i = nargs; i < cl.Proto.NumParams; i++) stack[nb + i] = default;
                    var depth = th.Depth + 1;
                    th.EnsureFrames(depth);
                    th.Frames[depth] = new CallInfo { Closure = cl, Base = nb, ReturnTo = func, Results = -1 };
                    th.Depth = depth;
                    Resumable.Run(this, th, depth);
                    return th.Stack.AsSpan(func, th.TransferCount);
                }

                case NativeFunction nf:
                {
                    var results = th.NativeResults.AsSpan();
                    results.Clear();
                    th.Top = func + 1 + nargs;
                    var got = nf.Callback(th.Stack.AsSpan(func + 1, nargs), results);
                    th.EnsureStack(func + got + 1);
                    results[..got].CopyTo(th.Stack.AsSpan(func));
                    return th.Stack.AsSpan(func, got);
                }

                case ContextFunction cf:
                {
                    var results = th.NativeResults.AsSpan();
                    th.Top = func + 1 + nargs;
                    th.NestLevel++;
                    int got;
                    try
                    {
                        var ctx = new LuaCallContext(this, th, th.Stack.AsSpan(func + 1, nargs), results);
                        got = cf.Callback(ref ctx);
                    }
                    finally
                    {
                        th.NestLevel--;
                    }

                    th.EnsureStack(func + got + 1);
                    results[..got].CopyTo(th.Stack.AsSpan(func));
                    return th.Stack.AsSpan(func, got);
                }

                default:
                    throw Ops.NotCallable(fv);
            }
        }
        finally
        {
            if (nested) th.NestLevel--;
            th.Top = savedTop;
            _nativeNesting--;
        }
    }

    /// <summary>A new suspended coroutine running <paramref name="body"/>, with a small stack that grows on demand.</summary>
    public const int CoroutineStack = 48;
    public const int CoroutineFrames = 8;

    public LuaThread NewCoroutine(LuaFunction body) => new(Thread.MaxDepth, CoroutineStack, CoroutineFrames) { Body = body, Status = CoStatus.Suspended };

    /// <summary>
    /// F4: a coroutine whose thread only its owner can reach (<c>coroutine.wrap</c>, a scheduler job), so the owner
    /// may hand it back with <see cref="ReleaseCoroutine"/> once it is dead. Comes from the pool when there is one.
    /// </summary>
    public LuaThread NewPoolableCoroutine(LuaFunction body)
    {
        var t = CoroutinePool?.Rent() ?? new LuaThread(Thread.MaxDepth, CoroutineStack, CoroutineFrames);
        t.Body = body;
        t.Status = CoStatus.Suspended;
        t.Poolable = true;
        return t;
    }

    /// <summary>F4: returns a dead poolable coroutine's thread to the pool, unless Lua code obtained it (<c>coroutine.running</c>).</summary>
    public void ReleaseCoroutine(LuaThread t)
    {
        if (CoroutinePool is not { } pool || !t.Poolable || t.Escaped || t.Status != CoStatus.Dead) return;
        t.Reset();
        pool.Return(t);
    }

    /// <summary>
    /// Resumes <paramref name="co"/> on the current .NET thread with <paramref name="args"/> (design D2). Copies up to
    /// <c>results.Length</c> values (yielded values, return values or the error value) and sets <paramref name="count"/>
    /// to how many there were.
    /// </summary>
    public ResumeResult Resume(LuaThread co, ReadOnlySpan<Value> args, Span<Value> results, out int count)
    {
        if (co.Status != CoStatus.Suspended)
        {
            if (results.Length > 0) results[0] = "cannot resume " + co.Status.ToString().ToLowerInvariant() + " coroutine"; // as PUC-Rio 5.1 names it
            count = 1;
            return ResumeResult.Error;
        }

        EnterNative();
        var prev = Current;
        prev.Status = CoStatus.Normal;
        co.Status = CoStatus.Running;
        co.Resumer = prev;
        Current = co;
        try
        {
            bool yielded;
            if (!co.Started)
            {
                co.Started = true;
                if (co.Body is not LuaClosure cl) throw new LuaException("coroutine body must be a Lua function");
                co.Body = null;
                co.EnsureStack(1 + cl.Proto.FrameSize + args.Length);
                var stack = co.Stack;
                stack[0] = Value.FromObject(cl);
                args.CopyTo(stack.AsSpan(1));
                for (var i = args.Length; i < cl.Proto.NumParams; i++) stack[1 + i] = default;
                co.Frames[0] = new CallInfo { Closure = cl, Base = 1, ReturnTo = 0, Results = -1 };
                co.Depth = 0;
                yielded = Resumable.Run(this, co, 0);
            }
            else
            {
                var func = co.PendingFunc;
                var want = co.PendingResults;
                yielded = false;
                var deliver = true;
                if (co.PendingContinuation is { } k)
                {
                    // Design D3: the continuation stands in for the .NET frame that yielded.
                    var state = co.PendingState;
                    co.PendingContinuation = null;
                    co.PendingState = null;
                    var res = co.NativeResults.AsSpan();
                    var ctx = new LuaCallContext(this, co, args, res);
                    int got;
                    try
                    {
                        got = k(ref ctx, state);
                    }
                    catch (Exception ex) when (co.PendingProtected)
                    {
                        // Called directly by pcall: the pcall gets false, err and Lua carries on.
                        Resumable.SetProtectedError(co.Stack, func, want, ex);
                        deliver = false;
                        got = 0;
                        yielded = Resumable.Run(this, co, 0);
                    }
                    catch (Exception ex)
                    {
                        // The continuation stands in for a frame, so its error unwinds like one (to a pcall, if any).
                        yielded = Resumable.Run(this, co, 0, ex);
                        deliver = false;
                        got = 0;
                    }

                    if (deliver && got == LuaCallContext.YieldMarker)
                    {
                        co.PendingFunc = func;
                        co.PendingResults = want;
                        yielded = true;
                        deliver = false;
                    }
                    else if (deliver)
                    {
                        for (var i = 0; i < want; i++) co.Stack[func + i] = i < got ? res[i] : default;
                    }
                }
                else
                {
                    for (var i = 0; i < want; i++) co.Stack[func + i] = i < args.Length ? args[i] : default;
                }

                if (deliver) yielded = Resumable.Run(this, co, 0);
            }

            if (yielded)
            {
                co.Status = CoStatus.Suspended;
                count = co.TransferCount;
                Copy(co.Transfer.AsSpan(0, count), results);
                return ResumeResult.Yielded;
            }

            co.Status = CoStatus.Dead;
            count = co.TransferCount;
            Copy(co.Stack.AsSpan(0, count), results);
            return ResumeResult.Returned;
        }
        catch (LuaException ex)
        {
            co.Status = CoStatus.Dead;
            if (results.Length > 0) results[0] = ex.Value;
            count = 1;
            return ResumeResult.Error;
        }
        finally
        {
            Current = prev;
            prev.Status = CoStatus.Running;
            co.Resumer = null;
            _nativeNesting--;
        }
    }

    private static void Copy(ReadOnlySpan<Value> from, Span<Value> to)
    {
        var n = Math.Min(from.Length, to.Length);
        from[..n].CopyTo(to);
    }
}

/// <summary>The coroutine library and <c>pcall</c>, registered on the resumable variant.</summary>
internal static class CoroutineLib
{
    public static void Open(LuaEngine e)
    {
        var g = e.Globals;
        g["pcall"] = new PCallFunction();
        var co = e.NewTable();
        co["create"] = new NativeFunction("create", (args, r) =>
        {
            if (args.Length == 0 || args[0].Ref is not LuaFunction f) throw new LuaException("bad argument #1 to 'create' (function expected)");
            r[0] = Value.FromObject(e.NewCoroutine(f));
            return 1;
        });
        co["resume"] = new NativeFunction("resume", (args, r) =>
        {
            if (args.Length == 0 || args[0].Ref is not LuaThread t) throw new LuaException("bad argument #1 to 'resume' (coroutine expected)");
            var status = e.Resume(t, args[1..], r[1..], out var n);
            r[0] = status != ResumeResult.Error;
            return 1 + Math.Min(n, r.Length - 1);
        });
        co["yield"] = new ContextFunction("yield", static (ref LuaCallContext ctx) => ctx.Yield(ctx.Args));
        co["status"] = new NativeFunction("status", (args, r) =>
        {
            if (args.Length == 0 || args[0].Ref is not LuaThread t) throw new LuaException("bad argument #1 to 'status' (coroutine expected)");
            r[0] = t.Status switch
            {
                CoStatus.Suspended => "suspended",
                CoStatus.Running => "running",
                CoStatus.Normal => "normal",
                _ => "dead",
            };
            return 1;
        });
        co["running"] = new NativeFunction("running", (_, r) =>
        {
            if (e.Current != e.Thread) e.Current.Escaped = true;
            r[0] = e.Current == e.Thread ? Value.Nil : Value.FromObject(e.Current);
            return 1;
        });
        co["wrap"] = new NativeFunction("wrap", (args, r) =>
        {
            if (args.Length == 0 || args[0].Ref is not LuaFunction f) throw new LuaException("bad argument #1 to 'wrap' (function expected)");
            // F4: only the wrapper can reach the thread, so it hands the thread back once the coroutine is dead.
            LuaThread? t = e.NewPoolableCoroutine(f);
            r[0] = new NativeFunction("wrapped", (a, rr) =>
            {
                var cur = t ?? throw new LuaException("cannot resume dead coroutine");
                var status = e.Resume(cur, a, rr, out var n);
                if (status != ResumeResult.Yielded)
                {
                    var error = status == ResumeResult.Error ? rr[0] : default;

                    // A failed resume of a coroutine that is still running (it called its own wrapper) leaves it alive:
                    // only a coroutine that died gives up its thread, and only once.
                    if (cur.Status == CoStatus.Dead && ReferenceEquals(t, cur))
                    {
                        t = null;
                        e.ReleaseCoroutine(cur);
                    }

                    if (status == ResumeResult.Error) throw new LuaException(error);
                }

                return Math.Min(n, rr.Length);
            });
            return 1;
        });
        g["coroutine"] = co;
    }
}
