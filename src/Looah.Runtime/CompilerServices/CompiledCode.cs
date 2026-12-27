using System.ComponentModel;

namespace Looah.CompilerServices;

/// <summary>
/// A compiled function (add-il-tier D1), for looah's compilers only: runs the frame on top of <paramref name="thread"/>,
/// from its saved pc, with its registers in the thread's stack.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public delegate CompiledResult CompiledFunction(LuaThread thread);

/// <summary>
/// What the code of a function is bound to, for looah's compilers only. The classes that have the code generated at build
/// time derive from it.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public class CompiledData
{
    /// <summary>The function's constants.</summary>
    internal readonly LuaValue[] Constants;

    /// <summary>One for each instruction with a string constant for its key.</summary>
    internal readonly FieldSite[] Sites;

    /// <summary>Makes what the code of a function in a script is bound to.</summary>
    /// <param name="functions">The script's functions.</param>
    /// <param name="index">The function.</param>
    /// <param name="sites">How many of its instructions have a <see cref="FieldSite"/>.</param>
    protected CompiledData(CompiledFunctions functions, int index, int sites)
        : this((functions ?? throw new ArgumentNullException(nameof(functions))).ConstantsOf(index), sites)
    {
    }

    internal CompiledData(LuaValue[] constants, int sites)
    {
        Constants = constants;
        Sites = new FieldSite[sites];
    }
}

/// <summary>
/// How a compiled function ended, for looah's compilers only. Compiled code tests for <see cref="Returned"/>, which is 0.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public enum CompiledResult
{
    /// <summary>The frame, a call's (<see cref="FrameKind.Call"/>), returned: it is popped and its results are in place.</summary>
    Returned,

    /// <summary>A tail call put another function in the frame, which is to run now (D-042).</summary>
    TailCall,

    /// <summary>The loop goes on with the frame on top, whichever that is. Every frame below it is saved.</summary>
    Switched,

    /// <summary>
    /// The loop must be left too: its boundary frame returned, the thread yielded, or something waits for the loop to be
    /// off the .NET stack (<see cref="LuaEngine.Interrupted"/>).
    /// </summary>
    Stopped,

    /// <summary>
    /// From code that counts: the frame on top goes on in the interpreter, as a count event may come within its next
    /// instructions (compile-under-count-hook D2). Entered again at the same place, the code would only say so again.
    /// </summary>
    Due,
}

/// <summary>
/// The compiled form of a function, which the function holds. When it is collected, its room in the engine's
/// <see cref="CompiledRoom"/> is given back.
/// </summary>
internal sealed class CompiledCode
{
    private readonly CompiledRoom? _room;
    private readonly long _size;

    /// <summary>Code generated at build time, which takes no room: it is part of the host's assembly.</summary>
    public CompiledCode(CompiledFunction function, bool[] entries)
    {
        Function = function;
        Entries = entries;
        GC.SuppressFinalize(this);
    }

    /// <param name="function">The code.</param>
    /// <param name="entries">For each pc, whether the code can be entered there.</param>
    /// <param name="room">Where <paramref name="size"/> bytes were taken for it.</param>
    /// <param name="size">The estimated size.</param>
    public CompiledCode(CompiledFunction function, bool[] entries, CompiledRoom room, long size)
    {
        Function = function;
        Entries = entries;
        _room = room;
        _size = size;
    }

    ~CompiledCode() => _room?.Release(_size);

    /// <summary>The code.</summary>
    public CompiledFunction Function { get; }

    /// <summary>
    /// For each pc, whether <see cref="Function"/> can be entered there: the start, every jump target, and after every
    /// instruction that can leave (add-il-tier D2). A frame saved elsewhere goes on in the interpreter to the next one.
    /// </summary>
    public bool[] Entries { get; }
}

/// <summary>
/// How much compiled code an engine may still hold. An object of its own, without a reference to the engine, since the
/// finalizers of <see cref="CompiledCode"/> and the thread that compiles use it. Script memory
/// (<see cref="LuaEngineOptions.MaxMemory"/>) doesn't count compiled code: a script would then run out of it in one tier
/// and not in the other (D5).
/// </summary>
internal sealed class CompiledRoom(long limit)
{
    private long _used;

    /// <summary>The bytes taken.</summary>
    public long Used => Interlocked.Read(ref _used);

    /// <summary>Takes <paramref name="size"/> bytes if they fit.</summary>
    public bool TryTake(long size)
    {
        if (Interlocked.Add(ref _used, size) <= limit)
        {
            return true;
        }

        Release(size);
        return false;
    }

    /// <summary>Gives back what was taken.</summary>
    public void Release(long size) => Interlocked.Add(ref _used, -size);

    // The most functions waiting to be compiled. Kept short, so that a script can't have much compiled that it has
    // dropped since; a function that doesn't fit asks again when it has run as often once more.
    private const int MaxWaiting = 32;

    private readonly Queue<(LuaProto Proto, bool Counting)> _waiting = new();
    private bool _busy;
    private bool _closed;

    /// <summary>Drops the functions that wait, and takes no more: the engine was disposed.</summary>
    public void Close()
    {
        lock (_waiting)
        {
            _closed = true;
            _waiting.Clear();
        }
    }

    /// <summary>
    /// Adds a function for another thread to compile, in one of its two forms. Returns false if the queue is full or closed. If
    /// <paramref name="start"/>, no thread is at work, and the caller must start one that calls <see cref="TryNext"/> until
    /// it returns false.
    /// </summary>
    public bool TryEnqueue(LuaProto proto, bool counting, out bool start)
    {
        lock (_waiting)
        {
            start = false;
            if (_closed || _waiting.Count >= MaxWaiting)
            {
                return false;
            }

            _waiting.Enqueue((proto, counting));
            start = !_busy;
            _busy = true;
            return true;
        }
    }

    /// <summary>The next function to compile, or false when there is none and the thread is done.</summary>
    public bool TryNext(out (LuaProto Proto, bool Counting) next)
    {
        lock (_waiting)
        {
            _busy = _waiting.TryDequeue(out next);
            return _busy;
        }
    }
}
