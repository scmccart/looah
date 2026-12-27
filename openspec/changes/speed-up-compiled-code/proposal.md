# Proposal

## Why

Compiled code (`add-il-tier`, D-099) runs loops and arithmetic 2.6 times as fast as the interpreter, but calls and table access only 1.2 to 1.4 times, and `pcall` slower. A profile of `fib` spends 68% in the bookkeeping of calls and returns; `nbody` spends about 30% finding fields by name.

## What Changes

- **Compiled code remembers where it last found a field or a global**, separately for each instruction, and looks there first.
- **Calls, returns and tail calls have a short path** for the usual case, with the same frames as before.
- **`pcall`, `xpcall` and values with `__call` stay in compiled code** when the function they call is compiled.
- **LuaJIT's bit operators on numbers compile inline.**

What scripts can observe doesn't change.

**Out of scope:** remembering places in the interpreter, keeping registers in .NET locals, and compiled code under a count hook.

## Capabilities

### New Capabilities

None.

### Modified Capabilities
- `runtime-compiler`: what compiled code may remember about tables.

## Impact

- **Code:** `CompiledOps`, `LuaOps`, `LuaTable`, `Shape`, the frame helpers in `Interpreter`, and `Emitter` in `Looah.IlTier`. No public API.
- **Decisions updated:** D-099, and a new entry.
