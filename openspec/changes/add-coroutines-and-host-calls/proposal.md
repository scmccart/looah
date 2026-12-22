# Proposal

## Why

Game scripts wait: for time, for input, for a load to finish. Coroutines and .NET functions that can yield are how they do it without threads, and typed calls let hosts use Lua functions without handling raw values. The spikes showed both work with no allocation per call (D-025 to D-027, D-040).

This is the last of the six M1 changes, and it closes the milestone.

## What Changes

- Coroutines and the `coroutine` library.
- Yielding across `pcall`, metamethods and iterators, which PUC-Rio 5.1 refuses.
- .NET functions that yield and continue later.
- Typed calls from .NET with conversion of common types.
- Reuse of finished coroutines that Lua can no longer reach.
- Frame-workload budgets as tests, and M1's benchmark report.

**Out of scope:**
- The host-pumped scheduler, `wait`, `async` methods and awaiting Lua from .NET (D-028): M3, with the generated bindings that use them. With this change a host can already resume coroutines itself.
- `[LuaContract]` and `[LuaExport]` generation: M3.
- `coroutine.isyieldable`: M2, with LuaJIT's other extensions.

## Capabilities

### New Capabilities
- `coroutines`: creating, resuming, yielding and inspecting coroutines from Lua and .NET.
- `host-calls`: typed calls from .NET into Lua and the conversions they use.
- `yielding-host-functions`: .NET functions that suspend the coroutine that called them.

### Modified Capabilities

None.

## Impact

- Milestone: M1. Depends on `add-base-library`.
- Code: `src/Looah.Runtime`, `src/Looah.StdLib` (`coroutine`), tests, benchmarks.
- Public API: `LuaThread`, `LuaEngine.Invoke<…>` (D-068), `LuaConvert`, yielding on `LuaCallContext`.
- Decision log: D-026, D-027, D-040 and D-041 are rechecked. D-028 stays open for M3.
