using System.Runtime.CompilerServices;

namespace Looah;

/// <summary>
/// A Lua thread (coroutine): a value stack and the frames running on it.
/// </summary>
// Every frame keeps what is needed to continue it in its CallInfo, so the interpreter can be entered and left at any call,
// return or yield (D-018, D-025).
public sealed class LuaThread : LuaObject
{
    private const int InitialStack = 64;
    private const int InitialFrames = 16;

    // A coroutine starts smaller and grows as it needs (design D1): many may be suspended at once.
    private const int CoroutineStack = 32;
    private const int CoroutineFrames = 4;

    /// <summary>The engine's main thread.</summary>
    internal LuaThread(LuaEngine engine)
    {
        Engine = engine;
        Stack = new LuaValue[InitialStack];
        Frames = new CallInfo[InitialFrames];
        Depth = -1;
        IsMain = true;
        State = LuaThreadStatus.Running;
    }

    /// <summary>
    /// A coroutine that will run <paramref name="function"/>, suspended until its first resume, with the environment and
    /// the hook of <paramref name="creator"/> (<see cref="InheritHook"/>).
    /// </summary>
    internal LuaThread(LuaEngine engine, LuaFunction function, LuaThread creator)
    {
        Engine = engine;
        Stack = new LuaValue[CoroutineStack];
        Frames = new CallInfo[CoroutineFrames];
        Depth = -1;
        Restart(function, creator);
    }

    private static long StackBytes(int slots) => MemoryBudget.ValueArrayBytes(slots);

    private static long FrameBytes(int frames) => MemoryBudget.ArrayHeader + ((long)frames * Unsafe.SizeOf<CallInfo>());

    /// <summary>What a new coroutine is charged.</summary>
    internal static readonly long NewCoroutineBytes = MemoryBudget.ThreadSize + StackBytes(CoroutineStack) + FrameBytes(CoroutineFrames);

    /// <summary>This thread's size, after marking what it refers to.</summary>
    internal long MeasureMemory(MemoryTrace trace)
    {
        // Every slot: those above the live frames are clear (engine R10). Every frame too, as a frame popped keeps its
        // function until it is pushed over.
        trace.MarkAll(Stack);
        trace.AddScan(4 * Frames.Length);
        foreach (ref var ci in Frames.AsSpan())
        {
            if (ci.Function is { } function)
            {
                trace.Mark(function);
            }

            if (ci.Continuation?.Target is ILuaMemoryHolder state)
            {
                state.MeasureMemory(new LuaMemoryMeter(trace));
            }
        }

        for (var upvalue = _open; upvalue is not null; upvalue = upvalue.Next)
        {
            trace.Mark(upvalue);
        }

        trace.Mark(HookFunction);
        trace.Mark(_environment);
        trace.Mark(Resumer);
        return MemoryBudget.ThreadSize + StackBytes(Stack.Length) + FrameBytes(Frames.Length);
    }

    /// <inheritdoc/>
    public override LuaType Type => LuaType.Thread;

    /// <summary>
    /// Whether the thread is suspended (not started, or waiting in a yield), running, waiting on a coroutine it
    /// resumed (normal), or finished (dead), as <c>coroutine.status</c> reports it.
    /// </summary>
    public LuaThreadStatus Status => State;

    /// <summary>
    /// Resumes this coroutine with <paramref name="arguments"/>: they are the arguments of its function the first
    /// time, and the results of the <c>yield</c> it waits in after that. Copies as many of the values it yields or
    /// returns as fit into <paramref name="results"/>. A Lua error ends the coroutine and is reported, not thrown.
    /// </summary>
    /// <exception cref="InvalidOperationException">This is the engine's main thread, which can't be resumed.</exception>
    public LuaResumeResult Resume(ReadOnlySpan<LuaValue> arguments, Span<LuaValue> results)
    {
        if (IsMain)
        {
            throw new InvalidOperationException("The main thread isn't a coroutine and can't be resumed.");
        }

        Engine.EnterChecked();
        try
        {
            var kind = Coroutines.Resume(this, arguments, out var error, out var exception);
            var count = ResultCount;
            if (count > 0)
            {
                Stack.AsSpan(ResultBase, Math.Min(count, results.Length)).CopyTo(results);
            }

            Coroutines.ReleaseResults(this);
            exception?.Left ??= Engine;
            return new LuaResumeResult(kind, count, error, exception);
        }
        finally
        {
            Engine.ExitChecked();
        }
    }

    /// <summary>Whether this is its engine's main thread, which runs calls from .NET and can't yield.</summary>
    public bool IsMain { get; }

    /// <summary>
    /// The function running at <paramref name="level"/> of this thread's calls, counted as
    /// <see cref="LuaCallContext.GetLevel"/> counts them (lua_getstack): level 0 is the frame on top. A suspended
    /// coroutine's top is the <c>yield</c> it waits in, a normal one's the <c>resume</c> it waits on, and that of one a
    /// Lua error ended the function that raised it. A coroutine not yet started, or that returned, has no levels.
    /// </summary>
    public LuaCallLevel GetLevel(int level) => LuaCallLevel.At(this, level);

    /// <summary>
    /// The environment this thread gives the chunks a script loads on it (<c>load</c>, <c>loadstring</c>,
    /// <c>loadfile</c>, <c>dofile</c>, <c>require</c>) and level 0 of <c>getfenv</c> and <c>setfenv</c> (manual §2.9):
    /// the engine's <see cref="LuaEngine.Globals"/> until it is set. A new coroutine starts with that of the thread
    /// creating it.
    /// </summary>
    /// <remarks>
    /// It is a default for later loads and nothing else. <see cref="LuaEngine.Globals"/>, the functions already loaded
    /// and the host's own <see cref="LuaEngine.Load(ReadOnlyMemory{byte}, string, LuaTable?)"/> don't change, so a
    /// script that sets it can't redirect the host.
    /// </remarks>
    public LuaTable Environment
    {
        get => _environment ?? Engine.Globals;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _environment = value;
        }
    }

    // Null for the engine's globals.
    private LuaTable? _environment;

    /// <summary>
    /// Sets this thread's hook, as <c>lua_sethook</c> and <c>debug.sethook</c> do (manual §3.8, §5.9):
    /// <paramref name="function"/> is called with the event's name (<c>"call"</c>, <c>"return"</c>,
    /// <c>"tail return"</c>, <c>"line"</c> or <c>"count"</c>) and, for a line event, the line number. Hooks are off
    /// while the hook runs. Nil, or an empty mask, turns the hook off; <see cref="GetHook"/> still reports a function
    /// set with an empty mask, and the count as given, as <c>debug.gethook</c> does. May be called while the thread
    /// runs, from a .NET function a script called or from the hook itself: the change applies when that function
    /// returns.
    /// </summary>
    /// <param name="function">The hook: a function, or nil to remove it.</param>
    /// <param name="mask">The events to run it on.</param>
    /// <param name="count">
    /// With <see cref="LuaHookMask.Count"/>, the number of instructions between count events; otherwise unused.
    /// </param>
    /// <param name="inherited">
    /// Whether coroutines this thread creates get the hook function. They always get the mask and the count, as
    /// <c>lua_newthread</c> copies them, so a host's hook (an instruction budget, say) also runs in every coroutine
    /// created after it was set. <c>debug.sethook</c> passes false: in PUC-Rio its Lua hook is found by thread, so a new
    /// coroutine has the mask and no function (<c>debug.gethook(co)</c> gives nil).
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="function"/> is neither a function nor nil.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="mask"/> has <see cref="LuaHookMask.Count"/> and <paramref name="count"/> isn't positive, or has
    /// bits that name no event.
    /// </exception>
    /// <exception cref="InvalidOperationException">The engine has a <see cref="LuaEngineOptions.TimeLimit"/>, which uses the hook.</exception>
    /// <remarks>
    /// Call it on the thread that drives the engine: from the host before or between calls, or from a
    /// .NET function or hook the script runs. It is not a watchdog that another OS thread can use to stop a running
    /// script: the fields it writes aren't synchronised, and an unhooked loop never reads them. Set a count hook
    /// before the run instead, which bounds the script's instructions.
    /// </remarks>
    // One thread at a time: engine R8.
    //
    // A thread with no hook runs the interpreter's loop without hook tests; setting one makes the running loop leave when
    // the .NET function that set it returns, and continue in the hooked form. That holds for a function a call instruction
    // called, one that then continues with LuaCallContext.CallThen, and a .NET metamethod.
    public void SetHook(LuaValue function, LuaHookMask mask, int count = 0, bool inherited = true)
    {
        if (Engine.HookIsTimeLimit)
        {
            throw new InvalidOperationException("The engine's time limit uses the hook, so it can't be set.");
        }

        if (!function.IsNil && !function.IsFunction)
        {
            throw new ArgumentException("A hook must be a function or nil.", nameof(function));
        }

        if ((mask & ~(LuaHookMask.Call | LuaHookMask.Return | LuaHookMask.Line | LuaHookMask.Count)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(mask), mask, "Unknown hook events.");
        }

        if ((mask & LuaHookMask.Count) != 0)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        }

        if (function.IsNil)
        {
            mask = LuaHookMask.None;
        }

        // A hook set again by itself or a function the script called still has the script's debt to collect.
        if (Depth < 0 || (HookMask & mask & LuaHookMask.Count) == 0)
        {
            HookOwed = 0;
        }

        var (wasOn, wasCounting) = (HookMask != LuaHookMask.None, HookMask == LuaHookMask.Count);
        HookFunction = function;
        HookMask = mask;
        HookCount = count;
        HookCountdown = count;
        HookInherited = inherited;
        TracePc = 0;

        // Loops running now chose their form when they were entered: when that changes, make them leave and choose
        // again (Interpreter.Run). So must compiled code that counts when the hook gets other events, which it doesn't
        // give. The hooked form reads the mask, count and function live, so other changes need nothing; a budget hook
        // that re-arms itself doesn't force a re-entry.
        if (wasOn != (mask != LuaHookMask.None) || wasCounting != (mask == LuaHookMask.Count))
        {
            Engine.LoopChanged();
        }
    }

    /// <summary>
    /// This thread's hook, as <c>debug.gethook</c> reports it: the function, also when set with an empty mask; the
    /// mask; and the count as it was given.
    /// </summary>
    public LuaHook GetHook() => new(HookFunction, HookMask, HookCount);

    /// <summary>The events the hook runs on; <see cref="LuaHookMask.None"/> while no hook is set.</summary>
    internal LuaHookMask HookMask;

    /// <summary>The hook function, or nil.</summary>
    internal LuaValue HookFunction;

    /// <summary>The period of count events, and the instructions left until the next (decremented by the loop).</summary>
    internal int HookCount, HookCountdown;

    /// <summary>
    /// Counts <paramref name="steps"/> of work the engine did for the script, a measurement of its memory, as
    /// instructions toward the count hook: it would otherwise be time a host's instruction budget can't see, which a
    /// script at its memory limit could ask for again and again. Does nothing without a count hook.
    /// </summary>
    /// <remarks>
    /// Steps worth several events are paid off one event at a time, each an instruction after the last: a hook that
    /// counts its calls sees as many as the steps are worth, and one that raises an error stops the script at once.
    /// </remarks>
    internal void CountSteps(long steps)
    {
        if ((HookMask & LuaHookMask.Count) != 0)
        {
            HookOwed = (int)Math.Min(int.MaxValue, HookOwed + steps);
            if (!InHook)
            {
                PayHookDebt();
            }
        }
    }

    /// <summary>Takes what is owed out of the countdown, but for the last instruction, which makes the event.</summary>
    internal void PayHookDebt()
    {
        var paid = Math.Min(HookOwed, HookCountdown - 1);
        if (paid > 0)
        {
            HookOwed -= paid;
            HookCountdown -= paid;
        }
    }

    /// <summary>Whether the hook is running on this thread: hooks are off inside it (PUC-Rio's <c>allowhook</c>).</summary>
    internal bool InHook;

    /// <summary>Whether coroutines this thread creates get <see cref="HookFunction"/> (<see cref="SetHook"/>).</summary>
    internal bool HookInherited;

    /// <summary>
    /// Where a generic for's step left the pc <see cref="LuaHooks.Trace"/> compares with, or 0: set only while a line
    /// hook is on, and read by the next trace (D-075).
    /// </summary>
    internal int TracePc;

    /// <summary>
    /// Gives a new coroutine the hook of <paramref name="creator"/>, the thread creating it, as <c>lua_newthread</c>
    /// does: the mask and count, with a fresh countdown, and the function unless it is the creator's alone. A count
    /// hook the creator passes on then shares the creator's countdown while the coroutine runs (<see cref="SharesCount"/>).
    /// </summary>
    private void InheritHook(LuaThread creator)
    {
        HookMask = creator.HookMask;
        HookCount = creator.HookCount;
        HookCountdown = creator.HookCount;
        HookOwed = 0;
        HookInherited = creator.HookInherited;
        HookFunction = creator.HookInherited ? creator.HookFunction : default;
    }

    /// <summary>
    /// Whether <paramref name="co"/> runs the count hook <paramref name="resumer"/> passes on to its coroutines: then
    /// the two share one countdown, handed to the coroutine on resume and back on yield or return
    /// (<see cref="Coroutines.Resume"/>). A hook <c>debug.sethook</c> sets isn't passed on, and keeps PUC-Rio's
    /// countdown per thread.
    /// </summary>
    internal static bool SharesCount(LuaThread co, LuaThread resumer) =>
        (co.HookMask & LuaHookMask.Count) != 0
        && co.HookInherited
        && resumer.HookInherited
        && co.HookMask == resumer.HookMask
        && co.HookCount == resumer.HookCount
        && LuaValue.RawEquals(co.HookFunction, resumer.HookFunction);

    /// <summary>The status <see cref="Status"/> reports.</summary>
    internal LuaThreadStatus State;

    /// <summary>The thread that resumed this one, while it runs; null otherwise.</summary>
    internal LuaThread? Resumer;

    /// <summary>
    /// How many calls from .NET into Lua are running on this thread (<see cref="Interpreter.CallAt"/>). A yield would
    /// have to suspend the .NET code that made them, so it is refused while any are (design D2).
    /// </summary>
    internal int NativeCalls;

    /// <summary>Whether a yield made now would suspend this thread rather than be refused.</summary>
    internal bool CanYield => !IsMain && NativeCalls == 0;

    /// <summary>Why the loop running this thread must leave without touching the stack, if it must.</summary>
    internal LeaveReason Leaving;

    /// <summary>Whether the thread yielded and hasn't been resumed (<see cref="LeaveReason.Yield"/>).</summary>
    internal bool Yielding => Leaving == LeaveReason.Yield;

    /// <summary>Whether the running loop must unwind a raised error (<see cref="LeaveReason.Error"/>).</summary>
    internal bool Raised => Leaving == LeaveReason.Error;

    /// <summary>After a resume: where the values yielded or returned start, up to <see cref="Top"/>.</summary>
    internal int ResultBase;

    /// <summary>After a resume: how many values were yielded or returned; 0 if it failed.</summary>
    internal int ResultCount => Top - ResultBase;

    /// <summary>
    /// Whether .NET or Lua code may hold this thread: set when a function running on it reads
    /// <see cref="LuaCallContext.Thread"/> (as <c>coroutine.running</c> does). A visible thread is never reused (D4).
    /// </summary>
    internal bool Visible;

    /// <summary>The job this coroutine is, until it ends (<see cref="LuaScheduler"/>).</summary>
    internal LuaJob? Job;

    // The largest arrays a dead thread keeps whole: a larger one isn't reused, and one an error ended is trimmed.
    private const int DeadStack = 256;
    private const int DeadFrames = 32;

    /// <summary>
    /// After a Lua error ended the coroutine: keeps its frames, their slots and the upvalues open on them for tracebacks
    /// and the debug library, as PUC-Rio does, and nothing else. What it holds is then what a suspended coroutine at
    /// the same depth would, until it is dropped: the slots above the frames are cleared (engine R10), and arrays that
    /// grew are cut to what the frames use.
    /// </summary>
    internal void KeepDeadFrames()
    {
        var end = 0;
        for (var d = 0; d <= Depth; d++)
        {
            end = Math.Max(end, Frames[d].Top);
        }

        // Never below a new coroutine's sizes: the thread may be reused, and an error before the first frame leaves none.
        if (Stack.Length > DeadStack && end < Stack.Length)
        {
            Array.Resize(ref Stack, Math.Max(end, CoroutineStack));
        }

        if (Frames.Length > DeadFrames)
        {
            Array.Resize(ref Frames, Math.Max(Depth + 1, CoroutineFrames));
        }

        // Above the frame on top nothing is live, though it may lie within its caller's registers: a .NET function's
        // arguments end at its Top, and what it pushed follows. To the end of the array, as a call that failed before it
        // pushed its frame has left arguments above Top.
        ClearSlots(Depth < 0 ? 0 : Frames[Depth].Top, Stack.Length);
        Top = end;

        // Frames that returned before the error still name their functions.
        Array.Clear(Frames, Depth + 1, Frames.Length - Depth - 1);
    }

    /// <summary>
    /// Clears a dead thread for reuse. Returns false if it grew too large to be worth keeping, or its arrays are smaller
    /// than a new coroutine's, which <see cref="Restart"/> and the first resume rely on.
    /// </summary>
    internal bool Recycle()
    {
        if (Stack.Length is < CoroutineStack or > DeadStack || Frames.Length is < CoroutineFrames or > DeadFrames || HasOpenUpvalues)
        {
            return false;
        }

        Array.Clear(Stack);
        Array.Clear(Frames);
        Top = 0;
        Depth = -1;
        ResultBase = 0;
        HandlerDepth = 0;
        Fault = null;
        PendingThen = null;
        Pending = PendingKind.None;
        RaisedError = default;
        Leaving = LeaveReason.None;
        InHook = false;
        TracePc = 0;

        // Kept nothing alive while spare; Restart sets the environment and the rest of the hook.
        HookFunction = default;
        _environment = null;
        return true;
    }

    /// <summary>
    /// Makes a new or recycled thread an unstarted coroutine running <paramref name="function"/>, with the environment
    /// and the hook of <paramref name="creator"/>.
    /// </summary>
    internal void Restart(LuaFunction function, LuaThread creator)
    {
        Stack[0] = function;
        Top = 1;
        State = LuaThreadStatus.Suspended;
        _environment = creator._environment;
        InheritHook(creator);
    }

    /// <summary>The engine this thread belongs to.</summary>
    internal LuaEngine Engine { get; }

    /// <summary>The value stack. Reallocated when it grows, so hold indices, not references, across calls.</summary>
    internal LuaValue[] Stack;

    /// <summary>The frames; <see cref="Depth"/> is the running one. Reallocated when it grows.</summary>
    internal CallInfo[] Frames;

    /// <summary>The index of the running frame, or -1.</summary>
    internal int Depth;

    /// <summary>
    /// The first free slot: the end of an open result list just produced, or of a host function's arguments and
    /// results. Lua frames don't keep it current otherwise.
    /// </summary>
    internal int Top;

    // The open upvalue with the highest slot, which leads to the others. A list, although the link makes every upvalue 8
    // bytes larger: an array of them here made creating closures 5 to 8% slower (D-080).
    private Upvalue? _open;

    /// <summary>Whether a variable of a frame here, or one an error left, is still captured by reference.</summary>
    internal bool HasOpenUpvalues => _open is not null;

    /// <summary>How many error handlers are running; errors inside them raise "error in error handling".</summary>
    internal int HandlerDepth;

    /// <summary>
    /// The last non-Lua exception seen leaving a call into Lua: a fault of looah's own, or a failure of the process,
    /// that host functions it passes through must not turn into a Lua error. Cleared when the outermost call returns.
    /// </summary>
    internal Exception? Fault;

    /// <summary>
    /// The rest of a .NET function that asked for a call or a yield (<see cref="Pending"/>), until the interpreter
    /// starts it, when the function returns <see cref="LuaCallContext.Continue"/>; null otherwise.
    /// </summary>
    internal LuaContinuation? PendingThen;

    /// <summary>The slot of the function <see cref="PendingThen"/> waits on.</summary>
    internal int PendingFunc;

    /// <summary>The number of arguments above <see cref="PendingFunc"/>.</summary>
    internal int PendingArgs;

    /// <summary>Whether the pending call is protected, and whether its handler is in the slot below its function.</summary>
    internal bool PendingProtected, PendingHandler;

    /// <summary>Whether the pending collection's errors go to the function that asked for it (<see cref="LuaCallContext.CollectThen"/>).</summary>
    internal bool PendingRaise;

    /// <summary>
    /// What a running .NET function has asked for and the interpreter hasn't started. A yield's values are the
    /// <see cref="PendingArgs"/> values from <see cref="PendingFunc"/>; an error's is <see cref="RaisedError"/>.
    /// </summary>
    internal PendingKind Pending;

    /// <summary>The value of an error asked for or being raised (<see cref="Raised"/>); nil otherwise.</summary>
    internal LuaValue RaisedError;

    // Declared last: .NET lays out fields of one size in this order, and the interpreter reads those above it often.

    /// <summary>Work counted toward the count hook and not yet taken out of its countdown (<see cref="CountSteps"/>).</summary>
    internal int HookOwed;

    /// <summary>Where the running hook was called: its frame's depth, and its function's slot (<see cref="LuaHooks.Fire"/>).</summary>
    internal int HookDepth, HookBase;

    /// <summary>The last trace that visited this thread (<see cref="MemoryTrace"/>).</summary>
    internal int MemoryMark;

    /// <inheritdoc/>
    public override string ToString() => "thread: " + LuaObjectText.Address(this);

    /// <summary>Makes sure slots up to <paramref name="end"/> (exclusive) exist, growing the stack within the limit.</summary>
    /// <exception cref="LuaException">"stack overflow" past <see cref="LuaEngineOptions.MaxStackSlots"/>.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void EnsureStack(int end)
    {
        if (end > Stack.Length)
        {
            GrowStack(end);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void GrowStack(int end)
    {
        var limit = Engine.Options.MaxStackSlots + (InHook ? LuaEngine.HookStackReserve : 0);
        if ((uint)end > (uint)limit)
        {
            LuaErrors.StackOverflow(this);
        }

        var size = Math.Max(Stack.Length * 2, end + 16);
        size = Math.Max(Math.Min(size, limit + 16), end);
        if (!Engine.Memory.TryCharge(StackBytes(size)))
        {
            // A script at its memory limit can't refuse the host's hook, as it can't at the others (D-075).
            size = HookBase + LuaEngine.HookStackReserve;
            if (!InHook || end > size)
            {
                LuaThrow.NotEnoughMemory();
            }

            Engine.Memory.ChargeAlways(StackBytes(size));
        }

        Array.Resize(ref Stack, size);
    }

    /// <summary>Pushes a frame and returns its index. Callers then fill it in.</summary>
    /// <exception cref="LuaException">"stack overflow" past <see cref="LuaEngineOptions.MaxCallDepth"/>.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int PushFrame()
    {
        var depth = Depth + 1;
        if (depth >= Frames.Length)
        {
            GrowFrames(depth);
        }

        Depth = depth;
        return depth;
    }

    /// <summary>
    /// The most frames allowed now: the engine's call depth, plus a reserve while an error handler runs, so a handler
    /// can run after a stack overflow (design D6), and while a hook runs (<see cref="LuaEngine.HookFrameReserve"/>).
    /// The frames array never grows past it, so <see cref="PushFrame"/> only checks the limit when the array is full.
    /// </summary>
    private int FrameLimit => Engine.Options.MaxCallDepth
        + (HandlerDepth > 0 ? LuaEngine.HandlerReserve : 0)
        + (InHook ? LuaEngine.HookFrameReserve : 0);

    /// <summary>
    /// After a hook returned: gives back the frames and stack slots it grew into from its reserve, so code after it
    /// can't use them unchecked (<see cref="PushFrame"/> and <see cref="EnsureStack"/> test the limit only when the
    /// arrays are full). Every live frame and slot was made under the normal limits, before the hook ran. Not while an
    /// error handler runs: it may be the handler of an error in a hook still running below it (CallHandler turns hooks
    /// back on), and <see cref="TrimFrames"/> gives the frames back when the handler is done.
    /// </summary>
    internal void LeaveHookReserve()
    {
        if (HandlerDepth > 0)
        {
            return;
        }

        if (Frames.Length > FrameLimit)
        {
            Array.Resize(ref Frames, FrameLimit);
        }

        var slots = Engine.Options.MaxStackSlots + 16;
        if (Stack.Length > slots)
        {
            Array.Resize(ref Stack, slots);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void GrowFrames(int depth)
    {
        if (depth >= FrameLimit)
        {
            if (HandlerDepth > 0)
            {
                LuaErrors.ErrorInErrorHandling();
            }

            LuaErrors.StackOverflow(this);
        }

        var size = Math.Min(Math.Max(Frames.Length * 2, depth + 1), FrameLimit);
        if (!Engine.Memory.TryCharge(FrameBytes(size)))
        {
            size = Math.Min(size, HookDepth + 1 + LuaEngine.HookFrameReserve);
            if (!InHook || depth >= size)
            {
                LuaThrow.NotEnoughMemory();
            }

            Engine.Memory.ChargeAlways(FrameBytes(size));
        }

        Array.Resize(ref Frames, size);
    }

    /// <summary>
    /// Gives back a stack and frame array grown by a deep call, once nothing is running on the thread (engine R4).
    /// </summary>
    /// <param name="top">The thread's top, below which values are kept.</param>
    internal void ShrinkStack(int top)
    {
        Array.Resize(ref Stack, Math.Max(InitialStack, top * 2));
        if (Depth < 0 && Frames.Length > InitialFrames * 64)
        {
            Frames = new CallInfo[InitialFrames];
        }
    }

    /// <summary>Gives back frame slots beyond the normal limit once no error handler needs the reserve.</summary>
    internal void TrimFrames()
    {
        if (HandlerDepth == 0 && Frames.Length > Engine.Options.MaxCallDepth && Depth < Engine.Options.MaxCallDepth)
        {
            Array.Resize(ref Frames, Engine.Options.MaxCallDepth);
        }
    }

    /// <summary>
    /// Drops the frames above <paramref name="depth"/> that an error abandoned: closes the upvalues open at or above
    /// <paramref name="from"/>, clears every slot from there up to the highest any dropped frame used (engine R10), and
    /// gives back the frame reserve if no handler needs it.
    /// </summary>
    internal void DropFrames(int depth, int from)
    {
        var end = Top;
        for (var d = depth + 1; d <= Depth; d++)
        {
            end = Math.Max(end, Frames[d].Top);
        }

        CloseUpvalues(from);
        Depth = depth;
        ClearSlots(from, Math.Max(end, from + 1));
        TrimFrames();
    }

    /// <summary>The open upvalue for slot <paramref name="index"/>, created if there is none.</summary>
    internal Upvalue FindUpvalue(int index)
    {
        Upvalue? previous = null;
        var current = _open;
        while (current is not null && current.Index > index)
        {
            previous = current;
            current = current.Next;
        }

        if (current is not null && current.Index == index)
        {
            return current;
        }

        Engine.Memory.Charge(MemoryBudget.UpvalueSize);
        var created = new Upvalue(this, index) { Next = current };
        if (previous is null)
        {
            _open = created;
        }
        else
        {
            previous.Next = created;
        }

        return created;
    }

    /// <summary>Closes every open upvalue at slot <paramref name="level"/> or above.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void CloseUpvalues(int level)
    {
        if (_open is { } open && open.Index >= level)
        {
            CloseUpvaluesSlow(level);
        }
    }

    private void CloseUpvaluesSlow(int level)
    {
        var current = _open;
        while (current is not null && current.Index >= level)
        {
            var next = current.Next;
            current.Close();
            current.Next = null;
            current = next;
        }

        _open = current;
    }

    /// <summary>Clears slots <paramref name="from"/> up to <paramref name="to"/> (exclusive), so they keep nothing alive (engine R10).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ClearSlots(int from, int to)
    {
        if (from < to)
        {
            Clear(Stack.AsSpan(from, Math.Min(to, Stack.Length) - from));
        }
    }

    /// <summary>
    /// Clears slots. A frame is usually a few slots, where a loop beats <see cref="Span{T}.Clear"/>'s call, which
    /// cost fib about 10% on every call and return.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Clear(Span<LuaValue> slots)
    {
        if (slots.Length > 16)
        {
            slots.Clear();
            return;
        }

        for (var i = 0; i < slots.Length; i++)
        {
            slots[i] = default;
        }
    }
}

/// <summary>What the caller does with a frame's results when it returns (design D1, D2).</summary>
internal enum FrameKind : byte
{
    /// <summary>A call instruction: results go to the function's slot, adjusted to the expected count.</summary>
    Call,

    /// <summary>The bottom frame of an interpreter entry from .NET: returning leaves the loop.</summary>
    Boundary,

    /// <summary>A metamethod whose first result completes the caller's interrupted instruction.</summary>
    Meta,

    /// <summary>A generic <c>for</c> iterator: its results go to the loop variables, then the loop tests the first.</summary>
    ForIn,

    /// <summary>A .NET function's frame, for tracebacks and error positions; it never runs the loop.</summary>
    Host,

    /// <summary>
    /// A call a .NET function asked for with <see cref="LuaCallContext.CallThen"/>: all results stay at the function's
    /// slot, and the .NET function's frame below continues with them (add-base-library D2).
    /// </summary>
    Continue,
}

/// <summary>One active function call (design D1). Everything needed to continue the function is here.</summary>
internal struct CallInfo
{
    /// <summary>A <see cref="LuaClosure"/> for a Lua frame, otherwise a .NET function.</summary>
    public LuaFunction Function;

    /// <summary>The slot holding the function; results are stored from here.</summary>
    public int Func;

    /// <summary>The slot of register 0. For a vararg function, the extra arguments lie between the parameters' original
    /// slots and this.</summary>
    public int Base;

    /// <summary>One past the frame's last register: <see cref="Base"/> plus the function's maximum stack size.</summary>
    public int Top;

    /// <summary>The next instruction, saved whenever the frame can be left: a call, an error, or a metamethod.</summary>
    public int Pc;

    /// <summary>The number of results the caller wants, or -1 for all of them.</summary>
    public int Results;

    /// <summary>How many tail calls replaced this frame, for tracebacks.</summary>
    public int TailCalls;

    /// <summary>
    /// For <see cref="FrameKind.Meta"/>: data the completion needs, such as the concatenation's progress or whether a
    /// comparison is negated. For a protected frame: 1 if it has an error handler (<c>xpcall</c>'s, in the slot below
    /// its function), else 0.
    /// </summary>
    public int Aux;

    /// <summary>What the caller does with the results.</summary>
    public FrameKind Kind;

    /// <summary>Whether an error unwinds to this frame (a protected call), rather than through it.</summary>
    public bool Protected;

    /// <summary>For a .NET function's frame waiting on a call it asked for: what runs when that call finishes.</summary>
    public LuaContinuation? Continuation;

    /// <summary>
    /// Whether levels and tracebacks count a <c>pcall</c> below this frame (D-057). A call protected by a .NET
    /// function's continuation has that function's own frame instead.
    /// </summary>
    public readonly bool HasProtectedCallLevel => Protected && Kind != FrameKind.Continue;

    /// <summary>
    /// Makes this the frame of a call that is about to start, unprotected. <see cref="Continuation"/> stays, as only a
    /// .NET function's frame uses it.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Start(LuaFunction function, int func, int @base, int top, int results, FrameKind kind)
    {
        Function = function;
        Func = func;
        Base = @base;
        Top = top;
        Pc = 0;
        Results = results;
        TailCalls = 0;
        Aux = 0;
        Kind = kind;
        Protected = false;
    }
}
