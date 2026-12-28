# Debugging and hooks

## The debug library

`LuaLibraries.Debug` is the `debug` table of §5.9, without the interactive `debug.debug`. It is not in
`LuaLibraries.Safe`. A script with it can read and change everything on its stack, every function's upvalues and
environment, and every value's metatable, including the ones all strings or numbers share. Give it to development
builds and trusted tools, not to mods.

## Read the stack from .NET

What the `debug` table shows is also host API. A host's own debugger or error reporter doesn't need the library:

- **`LuaCallContext.GetLevel(n)` and `LuaThread.GetLevel(n)`:** the level's `Source`, `ShortSource`, `CurrentLine`,
  `Name` and `NameWhat`, and `GetLocal`/`SetLocal`. A suspended coroutine's levels can be read too, and
  those of one a Lua error ended, until it is dropped: it holds its stack as a suspended one does. One made with
  `coroutine.wrap` gives its stack up when it ends, unless the script got hold of it with `coroutine.running`. Unnamed
  temporaries can be read but not written; a .NET function's level shows its arguments that way, and nothing it pushed.
- **`LuaFunction`:** `Source`, `LineDefined`, `GetUpvalue` and `SetUpvalue`.
- **`LuaEngine.Traceback(thread, message, level)`:** the traceback `debug.traceback` prints.
- **`LuaEngine.CreateNameString(name)`:** the Lua string for one of these names, or for a traceback. Names in Lua source
  are bytes, and .NET strings hold any byte that isn't valid UTF-8 as a lone surrogate, which `CreateString` would turn
  into U+FFFD.

## Hooks

Hooks are per thread, as in Lua 5.1: `LuaThread.SetHook(function, mask, count)`, with `LuaHookMask.Call`, `Return`,
`Line` and `Count`. A thread with no hook runs the interpreter's loop without any hook checks. Setting one switches
the running loop to the hooked form when the .NET function that set it returns, also when it continues with `CallThen`
or is a metamethod. A hook the host sets is inherited by every coroutine created after it; one `debug.sethook` sets
is not, as in PUC-Rio. A coroutine that inherited the host's count hook shares its countdown, so a script can't reset
its budget by starting coroutines.

Call `SetHook` on the thread that runs the engine: before or between calls, or from a .NET function or hook the script
calls. It is not a watchdog for another OS thread, which it doesn't synchronise with.

To stop scripts that run too long, set a [time limit](untrusted-scripts.md#a-time-limit) in the options rather than a hook.
The limit uses the hook itself: in an engine that has one, `SetHook` throws an `InvalidOperationException`, and
`debug.sethook` raises an error.

The hook runs with hooks off, and an error it raises comes out of the hooked instruction. It still runs when the script
is at its call depth, nesting or stack limit: a hook gets a small reserve beyond them, given back when it returns. That
makes a count hook an [instruction budget](untrusted-scripts.md#an-instruction-budget), which needs no `debug` library.
