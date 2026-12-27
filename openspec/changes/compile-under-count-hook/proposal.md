# Proposal

## Why

A host that runs untrusted scripts sets a count hook, so that a script without end is stopped. looah then interprets every function, as compiled code has no events, so the hosts that looah is for gain nothing from the compiler (D-099).

## What Changes

- **Functions compile under a hook that has only count events.** Such code counts its instructions, several at a time, and hands over to the interpreter shortly before an event is due. The event comes at the same instruction as without a compiler.
- **A function can have two compiled forms,** with and without counting. Each is compiled when it is hot in its kind of thread, and counts against the limit on compiled code. Code that doesn't count is as fast as before.
- A thread whose hook has call, return or line events is interpreted, as now.

**Out of scope:** compiled code with other events, and a time limit without a hook.

## Capabilities

### New Capabilities

None.

### Modified Capabilities
- `runtime-compiler`: hooks with a compiler.

## Impact

- **Code:** `Emitter`, `LuaIlCompiler`, `CompiledOps`, the hooked form of the interpreter's loop, `LuaProto`. No public API.
- **Docs:** `docs/embedding.md`, `docs/architecture/engine.md`, a new entry in the decision log.
