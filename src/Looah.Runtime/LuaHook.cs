namespace Looah;

/// <summary>
/// The events a thread's hook runs on (<see cref="LuaThread.SetHook"/>), as Lua 5.1's <c>lua_sethook</c> masks them
/// (manual §3.8). <c>debug.sethook</c>'s mask letters are <c>c</c>, <c>r</c> and <c>l</c>, and a count above 0.
/// </summary>
[Flags]
public enum LuaHookMask : byte
{
    /// <summary>No events: the hook is off.</summary>
    None = 0,

    /// <summary>A function is called, Lua or .NET: the event <c>"call"</c>.</summary>
    Call = 1,

    /// <summary>
    /// A function returns: the event <c>"return"</c>, followed by one <c>"tail return"</c> for each tail call its frame
    /// replaced. An error that unwinds a frame isn't a return.
    /// </summary>
    Return = 2,

    /// <summary>
    /// The interpreter starts a new line of a Lua function, enters a function, or jumps back (a loop): the event
    /// <c>"line"</c>, with the line number.
    /// </summary>
    Line = 4,

    /// <summary>Every <see cref="LuaHook.Count"/> instructions of Lua functions: the event <c>"count"</c>.</summary>
    Count = 8,
}

/// <summary>A thread's hook, as <see cref="LuaThread.GetHook"/> reports it.</summary>
/// <param name="Function">The function called on each event; nil when no hook is set.</param>
/// <param name="Mask">The events it runs on; <see cref="LuaHookMask.None"/> when no hook is set.</param>
/// <param name="Count">The instruction period of <see cref="LuaHookMask.Count"/> events, or 0.</param>
public readonly record struct LuaHook(LuaValue Function, LuaHookMask Mask, int Count);
