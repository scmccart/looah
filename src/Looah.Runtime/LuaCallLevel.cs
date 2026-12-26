namespace Looah;

/// <summary>What a level of a thread's calls is (<see cref="LuaErrors.FrameAtLevel"/>).</summary>
internal enum LevelKind : byte
{
    /// <summary>Past the bottom of the stack.</summary>
    None,

    /// <summary>A frame's own level.</summary>
    Frame,

    /// <summary>A level a tail call replaced: it has no function.</summary>
    TailCall,

    /// <summary>The <c>pcall</c> or <c>xpcall</c> below a protected frame, which has no frame of its own (D-057).</summary>
    ProtectedCall,

    /// <summary>The level below the main thread's bottom frame: the host that entered the engine, which has no frame.</summary>
    Entry,
}

/// <summary>
/// A level of a thread's calls, from <see cref="LuaCallContext.GetLevel"/> or <see cref="LuaThread.GetLevel"/>: what
/// <c>debug.getinfo</c>, <c>getlocal</c> and <c>setlocal</c> read (add-debug-and-package-libraries D7). A host's own
/// debugger or error reporter can use it too.
/// </summary>
/// <remarks>
/// A level refers to the thread's frame as it is now, so it is valid only until the thread runs again: read it from the
/// .NET function that asked for it, or while the coroutine it belongs to is suspended. Besides Lua and .NET functions, a
/// level may be a call a tail call replaced (<see cref="IsTailCall"/>), the <c>pcall</c> or <c>xpcall</c> below a
/// protected call, which the interpreter runs as a flag on the frame it protects (D-057), or, below the main thread's
/// frames, the host that entered the engine, which plays lua.c's part. The last two are .NET levels with no function.
/// </remarks>
public readonly struct LuaCallLevel
{
    private readonly LuaThread? _thread;

    // The level's frame; for a pcall level, the frame it protects; else -1.
    private readonly int _depth;
    private readonly LevelKind _kind;

    private LuaCallLevel(LuaThread thread, int depth, LevelKind kind)
    {
        _thread = thread;
        _depth = depth;
        _kind = kind;
    }

    // Level n of thread, counted as lua_getstack counts: a negative level is a lost tail call, as there.
    internal static LuaCallLevel At(LuaThread thread, int level)
    {
        if (level < 0)
        {
            return new(thread, -1, LevelKind.TailCall);
        }

        var kind = LuaErrors.FrameAtLevel(thread, level, out var frame);
        return kind == LevelKind.None ? default : new(thread, frame, kind);
    }

    /// <summary>Whether the level is on the stack; false past the bottom. The other members need a level that is.</summary>
    public bool Exists => _kind != LevelKind.None;

    /// <summary>
    /// The function running there. Null for a tail call, for a <c>pcall</c> or <c>xpcall</c>, and for the host below
    /// the main thread's frames.
    /// </summary>
    public LuaFunction? Function => _kind == LevelKind.Frame ? Frame().Function : null;

    /// <summary>Whether the level is a call that a tail call replaced.</summary>
    public bool IsTailCall => _kind == LevelKind.TailCall;

    /// <summary>
    /// <c>Lua</c> for a Lua function, <c>main</c> for a main chunk, <c>C</c> for .NET, or <c>tail</c> for a call a
    /// tail call replaced (<c>debug.getinfo</c>'s <c>what</c>).
    /// </summary>
    public string What => Check() switch
    {
        LevelKind.Frame => Frame().Function.What,
        LevelKind.TailCall => "tail",
        _ => LuaFunction.HostWhat,
    };

    /// <summary>The chunk name of the function, as <see cref="LuaFunction.Source"/>; <c>=(tail call)</c> for a tail call.</summary>
    public string Source => Check() switch
    {
        LevelKind.Frame => Frame().Function.Source,
        LevelKind.TailCall => "=(tail call)",
        _ => LuaFunction.HostSource,
    };

    /// <summary>
    /// The name the function's chunk was loaded with, as <see cref="LuaFunction.ChunkName"/>, which a script can't change;
    /// <c>=(tail call)</c> for a tail call.
    /// </summary>
    public string ChunkName => Check() switch
    {
        LevelKind.Frame => Frame().Function.ChunkName,
        LevelKind.TailCall => "=(tail call)",
        _ => LuaFunction.HostSource,
    };

    /// <summary>The chunk name as messages print it, as <see cref="LuaFunction.ShortSource"/>; <c>(tail call)</c> for a tail call.</summary>
    public string ShortSource => Check() switch
    {
        LevelKind.Frame => Frame().Function.ShortSource,
        LevelKind.TailCall => "(tail call)",
        _ => LuaFunction.HostShortSource,
    };

    /// <summary>The line running there, or -1 for a level that isn't Lua.</summary>
    public int CurrentLine
    {
        get
        {
            if (Check() != LevelKind.Frame)
            {
                return -1;
            }

            ref var ci = ref Frame();
            return ci.Function is LuaClosure closure ? closure.Proto.LineAt(ci.Pc) : -1;
        }
    }

    /// <summary>The line the function is defined on, as <see cref="LuaFunction.LineDefined"/>; -1 for other levels.</summary>
    public int LineDefined => Check() == LevelKind.Frame ? Frame().Function.LineDefined : -1;

    /// <summary>The line the function's definition ends on, as <see cref="LuaFunction.LastLineDefined"/>; -1 for other levels.</summary>
    public int LastLineDefined => Check() == LevelKind.Frame ? Frame().Function.LastLineDefined : -1;

    /// <summary>The function's upvalues, as <see cref="LuaFunction.UpvalueCount"/>; 0 for other levels.</summary>
    public int UpvalueCount => Check() == LevelKind.Frame ? Frame().Function.UpvalueCount : 0;

    /// <summary>
    /// How the calling Lua function named the function: <c>global</c>, <c>local</c>, <c>method</c>, <c>field</c> or
    /// <c>upvalue</c>, or empty when it can't be told, as for a function called from .NET, by <c>pcall</c>, as a
    /// metamethod or through a tail call (<c>debug.getinfo</c>'s <c>namewhat</c>).
    /// </summary>
    public string NameWhat => Naming().Kind ?? "";

    /// <summary>The name the calling Lua function used, with <see cref="NameWhat"/>; null when that is empty.</summary>
    /// <exception cref="LuaException">
    /// "not enough memory": while a script runs, a name over 256 bytes is charged to
    /// <see cref="LuaEngineOptions.MaxMemory"/>. <see cref="NameWhat"/> and <see cref="GetName"/> may raise it too.
    /// </exception>
    public string? Name => Naming().Name;

    /// <summary>
    /// <see cref="Name"/> and <see cref="NameWhat"/> at once, for the cost of one: both read the calling function's
    /// code up to the call.
    /// </summary>
    public string? GetName(out string nameWhat)
    {
        var (kind, name) = Naming();
        nameWhat = kind ?? "";
        return name;
    }

    /// <summary>The fixed parameters of the function, as <see cref="LuaFunction.ParameterCount"/>; 0 for other levels.</summary>
    public int ParameterCount => Check() == LevelKind.Frame ? Frame().Function.ParameterCount : 0;

    /// <summary>Whether the function takes <c>...</c>, as <see cref="LuaFunction.IsVararg"/>; true for other levels, as for .NET.</summary>
    public bool IsVararg => Check() != LevelKind.Frame || Frame().Function.IsVararg;

    // A function called as a metamethod by a Lua instruction is named as LuaJIT 2.1 names it (add-luajit-extensions D4):
    // "metamethod" and the event. Only here, for debug.getinfo: messages and tracebacks keep PUC-Rio's names.
    private (string? Kind, string? Name) Naming() => Check() switch
    {
        LevelKind.Frame => LuaErrors.CalledAs(_thread!, _depth, _thread!.Engine.Memory) is { Kind: not null } named ? named : LuaErrors.MetamethodName(_thread!, _depth),
        LevelKind.ProtectedCall => LuaErrors.ProtectedCallName(_thread!, _depth, _thread!.Engine.Memory),
        _ => (null, null),
    };

    /// <summary>
    /// The local <paramref name="index"/> (from 1) of a Lua function's frame, as <c>debug.getlocal</c> numbers them:
    /// the locals active at the current instruction in the order declared, then the live registers above them, named
    /// <c>(*temporary)</c> as PUC-Rio names them. A negative index <c>-n</c> is a vararg function's nth extra
    /// argument, named <c>(*vararg)</c>, as in LuaJIT 2.1.
    /// </summary>
    /// <remarks>
    /// Of a .NET function's frame, only the arguments it was called with are shown, as <c>(*temporary)</c>, and none
    /// while it waits in a yield. PUC-Rio shows everything on a C function's stack. What a .NET function pushed isn't
    /// shown here, since it may be an object no script is meant to reach.
    /// </remarks>
    /// <param name="index">The local's number, from 1, or minus the extra argument's.</param>
    /// <param name="value">Its value, or nil.</param>
    /// <returns>Its name, or null if there is no such local, or the level has no function.</returns>
    public string? GetLocal(int index, out LuaValue value)
    {
        var slot = Local(index, out var name, out _);
        value = slot >= 0 ? _thread!.Stack[slot] : default;
        return name;
    }

    /// <summary>
    /// Sets the local <see cref="GetLocal"/> numbers <paramref name="index"/>, and returns its name, or null if there is
    /// none or it is a <c>(*temporary)</c>.
    /// </summary>
    /// <remarks>
    /// Temporaries are read-only: they hold what the compiler put there for the instruction in progress, such as the
    /// table a constructor is filling, and the interpreter relies on their types (engine R3). PUC-Rio writes them, and
    /// can crash for it; here a script can't (D-075).
    /// </remarks>
    public string? SetLocal(int index, LuaValue value)
    {
        var slot = Local(index, out var name, out var temporary);
        if (slot < 0 || temporary)
        {
            return null;
        }

        _thread!.Stack[slot] = value;
        return name;
    }

    // The stack slot of local index and its name (findlocal), or -1; temporary for a live register that is no local.
    private int Local(int index, out string? name, out bool temporary)
    {
        name = null;
        temporary = false;
        if (Check() != LevelKind.Frame)
        {
            return -1;
        }

        var thread = _thread!;
        ref var ci = ref Frame();
        var closure = ci.Function as LuaClosure;
        if (index == 0)
        {
            return -1;
        }

        if (index < 0)
        {
            if (closure is null)
            {
                return -1;
            }

            // LuaJIT 2.1 (add-luajit-extensions D4): -n is the vararg function's nth extra argument, which waits below the
            // frame's base, as VARARG reads it.
            var available = ci.Base - ci.Func - 1 - closure.Proto.NumParams;
            if (!closure.IsVararg ||-(long)index > available)
            {
                return -1;
            }

            name = "(*vararg)";
            return ci.Base - available - index - 1;
        }

        name = closure is null ? null : LuaErrors.LocalName(closure.Proto, index, ci.Pc - 1);
        if (name is null)
        {
            // The frame on top of a coroutine waiting in a yield: its arguments are gone, as in PUC-Rio.
            if (closure is null && thread.Yielding && _depth == thread.Depth)
            {
                return -1;
            }

            // Registers below the function this frame is calling are live; a pcall's slot sits just below the frame it
            // protects. Within the frame's own registers: for a .NET function, its arguments, which end at Top
            // (PushHostFrame), below everything it pushes.
            var limit = ci.Top;
            if (_depth < thread.Depth)
            {
                ref var next = ref thread.Frames[_depth + 1];
                limit = Math.Clamp(next.Func - (next.HasProtectedCallLevel ? 1 : 0), ci.Base, ci.Top);
            }

            if (limit - ci.Base < index)
            {
                return -1;
            }

            name = "(*temporary)";
            temporary = true;
        }

        return ci.Base + index - 1;
    }

    private LevelKind Check() =>
        _kind == LevelKind.None ? throw new InvalidOperationException("The level isn't on the stack.") : _kind;

    private ref CallInfo Frame()
    {
        var thread = _thread!;
        if (_depth > thread.Depth)
        {
            throw new InvalidOperationException("The level's frame has returned.");
        }

        return ref thread.Frames[_depth];
    }
}
