# Proposal

## Why

Everything else in M1 runs or stores what the front end produces, so the IR has to exist first. The spike's front end covers a subset of Lua (fixed result counts, no varargs) and works on .NET characters, while Lua source and strings are bytes (D-010).

This is the first of six M1 changes: **front end**, values and strings, tables, interpreter, base library, coroutines and host calls.

## What Changes

- A lexer, parser and compiler in `Looah.Frontend` for the whole Lua 5.1 language, taking bytes and producing register IR (D-017) with line and variable-name debug information.
- Syntax errors returned as diagnostics whose text matches PUC-Rio 5.1.5.
- PUC-Rio's compile-time limits (locals, upvalues, nesting), so hostile source is rejected rather than crashing the host.
- A front-end test project with IR snapshots and reference-recorded error messages.

**Out of scope:**
- LuaJIT's syntax extensions (`goto`, `\x`, `\z` and `\u` escapes, `LL` and `i` number suffixes): M2.
- Executing the IR: `add-interpreter`.
- Serialized IR (`string.dump`, embedded IR for build-time Lua): M2 and M4.
- Skipping a leading `#` line, which is `loadfile`'s job: M2.

## Capabilities

### New Capabilities
- `lua-syntax`: the source text looah accepts, and how literals, names and operators are read.
- `syntax-errors`: what a host or script learns when source is rejected, and the limits on source.

### Modified Capabilities

None.

## Impact

- Milestone: M1.
- Code: `src/Looah.Frontend`, new `tests/Looah.Frontend.Tests`. `Looah.Generators` compiles the same sources in and must keep building.
- Public API: none. The front end's types are internal, visible to `Looah.Runtime`.
- Dependencies: none added.
