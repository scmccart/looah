# Design

## Context

`Looah.StdLib` is empty. host-ports R9 lets it use only the runtime's public API, so this change tests whether that API is good enough for a host's own library. Governing rules: host-ports R1–R5 and R9, testing R1–R4, engine R3 and R5. It builds on D-019 (references), D-024 (weak tables and dead slots) and D-026 (continuations).

Layers: StdLib, with additions to the Runtime's public API listed in D2. The conformance runner is test code. Only the interpreter tier exists; the runner takes a list of tiers.

## Goals / Non-Goals

**Goals:**
- The pattern every M2 library follows.
- A conformance runner new tiers join by adding one entry.

**Non-Goals:**
- `gcinfo` and `newproxy`. Both are undocumented leftovers in 5.1, to be added in M2 if the official suite needs them.

## Decisions

### D1. Libraries are values the host passes in
`engine.Open(params ReadOnlySpan<LuaLibrary>)` installs each library. `LuaLibrary` is an abstract class with an `Install(LuaEngine)` method that hosts can implement too. `LuaLibraries.Base` and `LuaLibraries.Safe` live in `Looah.StdLib`. A library that needs a port takes it as a constructor argument, so granting access is visible at the call.
- **Where:** `LuaLibrary` and `Open` are in the Runtime, which knows no library itself.
- **Alternative:** a flags enum, which can't carry a port.

### D2. What the runtime must expose
These functions need operations that a plain host function doesn't have:

| Functions | Public operation |
| --- | --- |
| `pcall`, `xpcall` | a host function can return "call this function, protected, then continue here", so no nested loop starts |
| `error` | raise a value; get the position of the caller at a level |
| `getfenv`, `setfenv` | the environment of a function, and the function at a call level |
| `tostring`, `print` | convert with `__tostring` |
| `collectgarbage` | clear dead slots, then collect |

"Call, then continue" is part of D-026's continuation mechanism, brought forward because `pcall` must not recurse in .NET. The next change adds yielding to it.
- **Alternative:** build `pcall` into the interpreter, as the spike did. That breaks host-ports R9, and hosts couldn't write their own protected wrappers.
- **As built (D-064):** `pcall` and `xpcall` stay D-057's frame-flag protected calls, exposed as the public `LuaEngine.CreateProtectedCall`, so R9 holds without a host frame per protected call. "Call, then continue" (`CallThen`, `CallProtectedThen`) serves `print`, `tostring`, `load` and hosts' own wrappers. A collection a script asks for runs after the interpreter loop leaves the .NET stack (D-065).

### D3. `setfenv` stays inside the sandbox
Levels reach only Lua functions on the current thread, and `setfenv` refuses host functions with PUC-Rio's message. `getfenv` of a host function returns the global table. ~~Both are in the safe set, because a script can reach nothing with them that it doesn't already have.~~ **Revised (D-066):** that holds only while every function shares the globals. Both live in `LuaLibraries.Environments`, outside the safe set, because a host that loads code with an environment of its own would otherwise hand it to any script that can reach that code or is called by it. `setfenv(0, t)` is refused: an engine's globals are fixed.

### D4. Output port
`ILuaOutput { void Write(ReadOnlySpan<byte> text); }`, set through `LuaEngineOptions.Output`. `print` calls it once per line. A console adapter goes in `src/Looah.StdLib/Host/`. The default is null and discards.

### D5. Collection
`collect` and `step` call `GC.Collect()`. This is a full, blocking collection that a script can request often, so `LuaEngineOptions.AllowCollect` lets a host turn it off; dead slots are then still cleared and the call returns 0. The default is on, because conformance depends on it. `count` uses `GC.GetTotalMemory(false)`, which covers the whole process.

### D6. Conformance corpus
`tests/conformance/**/*.lua`, with PUC-Rio's output beside each script, starting from the spike's corpus. The scripts that record fixtures move to `tools/` and don't run in CI. `ConformanceTests` runs each script on each tier and compares bytes. A script the reference can't run says why in its header.

### D7. Failures
Everything a script does wrong is a Lua error with PUC-Rio's text; `load` returns the diagnostic as text. Opening a library twice reinstalls it. A null library is host misuse.

## Risks / Trade-offs

- [`count` shows a script the host's memory use] → Low value to an attacker, and the host can replace the function. Documented.
- [`pcall` through a continuation may be slower than built in] → Gate: no more than 20% slower than the spike's `pcall_ok` (8 ms per 100,000 calls), or build a fast path behind the same public operation.
- [Allocation] → `pcall`, `select`, `next` and `ipairs` steps allocate nothing, by test.
- [NativeAOT] → Functions are static lambdas; no reflection.
