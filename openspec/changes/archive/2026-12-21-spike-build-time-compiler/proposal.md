# Proposal

**Milestone:** M0 (spike). Specs are skipped (`skip_specs: true`); the output is benchmark results and a go/no-go recommendation for M5.

## Why

Many games ship their own Lua scripts alongside the binary: gameplay rules, UI logic, quests. On iOS and consoles, where runtime code generation isn't allowed, those scripts can only be interpreted. A source generator that compiles Lua files to C# at build time would give NativeAOT hosts compiled-code speed for scripts known in advance. It would also work as a "Lua module as a typed .NET API" path for interop.

It's only worth building if the speedup is large and it can share the front end and translation logic with the other tiers.

**The questions:**
- How much faster is C# generated at build time from Lua than the interpreter, under NativeAOT?
- Can the front end run inside a source generator?
- What does the generator cost in build time and IDE responsiveness?
- How do generated functions interact with the runtime: calls, coroutines, errors, and replacing a script at runtime with mods?

## What Changes

A throwaway spike in `spikes/mini-vm/`, as a `BuildTime` generator project with a sample host, tests and benchmarks.

- **An incremental source generator** that:
  - reads `.lua` files given as `AdditionalFiles`;
  - parses them with the mini VM front end (its `netstandard2.0` target);
  - lowers the register IR to C#: one static method per Lua function with the interpreter-entry signature, registers in the shared Lua stack, and number fast paths as in the IL tier;
  - registers each chunk so the runtime finds it by module name.
- **Runtime integration:**
  - `require`/`load` of a module name picks the compiled chunk if present, otherwise the interpreter;
  - generated functions call and are called by interpreted ones;
  - yields across generated frames use the IL tier's strategy (save `pc`, unwind, resume in the interpreter). That needs the chunk's bytecode embedded too.
- **Modding:** a script replaced at runtime (a mod overriding `quests.lua`) takes priority over the compiled version through the module resolver. A test covers this.
- **Typed module API (exploratory):** an optional attribute generates a typed C# facade for a Lua module's exported functions, based on annotations in Lua comments (`---@param x number`, LuaLS style). It reuses the typed-contract adapters from the calls spike.
- **Generator cost:**
  - build time and incremental behaviour when editing one `.lua` file, unrelated C#, or nothing;
  - pipeline caching tests.
- **Benchmarks:** the mini VM scripts compiled at build time vs interpreter vs IL tier (JIT), and build-time vs interpreter under NativeAOT, which is the case that matters. BenchmarkDotNet with `MemoryDiagnoser`.
- **Differential testing:** the conformance corpus runs both compiled and interpreted, with identical outputs required.
- **`RESULTS-buildtime.md`:** speedups, build and IDE costs, integration findings and a go/no-go recommendation for M5.

**Out of scope:**
- Whole-program optimisation across Lua modules.
- Type inference from LuaLS annotations beyond the typed facade.
- Source maps for debugging generated code (recorded as a requirement if the spike recommends go).

**Ordering:** builds on `spike-interpreter-dispatch` (the front end must work on `netstandard2.0`), and reuses lowering ideas from `spike-tiered-il-compiler` where available.

## Capabilities

### New Capabilities
None (spike; `skip_specs: true`).

### Modified Capabilities
None.

## Impact

- **New, isolated code:** `spikes/mini-vm/BuildTime*`, not released.
- **Feeds M1:** the front end must target `netstandard2.0` if the recommendation is go. That's a constraint on the front end's design.
- **Feeds M5:** the build-time compiler, go or no-go.
