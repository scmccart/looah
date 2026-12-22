# Proposal

## Why

Scripts need `print`, `pcall`, `pairs` and the rest of the basic functions, and so does conformance testing: every reference script uses them. This change also sets the pattern for M2's libraries, in particular that a host opens each one deliberately.

This is the fifth of the six M1 changes.

## What Changes

- The Lua 5.1 basic functions that don't touch files, in `Looah.StdLib`.
- Opening libraries one by one; a new engine has none.
- A text-output port for `print`.
- A conformance corpus checked against PUC-Rio's recorded output, with the runner that later tiers will join.

**Out of scope:**
- `loadfile` and `dofile`, which need the file port, and `require` and `module`: M2.
- `coroutine`: `add-coroutines-and-host-calls`.
- `string`, `table`, `math`, `io`, `os`, `debug` and `bit`: M2.
- The official Lua 5.1 test suite. It needs those libraries, so it is vendored in M2.

## Capabilities

### New Capabilities
- `base-library`: the basic functions scripts can call once the host opens them.
- `library-opt-in`: what a script can reach by default, and how a host grants more.

### Modified Capabilities

None.

## Impact

- Milestone: M1. Depends on `add-interpreter`.
- Code: `src/Looah.StdLib`, new `tests/Looah.StdLib.Tests` and `tests/Looah.Conformance.Tests`, and small additions to `Looah.Runtime`'s public API where a function needs them.
- Public API: `engine.Open(…)`, `LuaLibrary`, the output option. As built: `LuaLibraries.Base`, `Safe` and `Environments` (D-066), `StreamOutput`, `LuaEngineOptions.AllowCollect`, `LuaCallContext.CallThen`/`CallProtectedThen`/`Continue`, and `LuaEngine.CreateProtectedCall`, `GetMetatable`, `ToText`, `GetEnvironment`, `TrySetEnvironment` and `Collect`.
