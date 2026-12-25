# Proposal

## Why

A script's `error` caught by `pcall` costs 2.1 µs, nearly all of it in .NET's exception handling (D-083). Scripts use the pair for ordinary control flow, and D-028 said to revisit the choice when they do.

## What Changes

- `error`, `assert` and the function `coroutine.wrap` returns raise their errors without a .NET exception when a protected call in the same interpreter loop catches them.
- Host functions can do the same, with `return context.Raise(value)`.
- Scripts and hosts see no difference: the same values, messages, positions, handlers and tracebacks.

**Out of scope:** errors the runtime itself raises (indexing nil, a bad argument, a limit), which are still thrown, and an error that ends a coroutine.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `lua-errors`: raising and catching in Lua code costs no exception.
- `host-engine-api`: a host function can raise an error by returning.

## Impact

- Code: the interpreter's loop boundary (`Interpreter.RunLoops`, `Unwind`, `RunHost`), `LuaCallContext`, `BaseLibrary`, `WrappedCoroutine`.
- Public API: adds `LuaCallContext.Raise(LuaValue)` and `Raise(LuaString, int)`.
- Architecture: types-and-errors R5 now allows an error to be a pending request between a host function and its loop. Decision D-084, which revises D-028.
