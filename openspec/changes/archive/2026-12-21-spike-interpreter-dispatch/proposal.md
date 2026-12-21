# Proposal

**Milestone:** M0 (spike). Specs are skipped (`skip_specs: true`); the output is benchmark results and a recommendation for M1.

## Why

The interpreter is the tier that always runs: on NativeAOT, on consoles and as the fallback. Its shape decides baseline speed, and it settles a structural question every later spike depends on: does each Lua call recurse into a new .NET call (*reentrant*), or does one loop manage an explicit stack of frames (*non-reentrant*)? Coroutines, yielding across `pcall`, tiering and stack-overflow behaviour all follow from that choice.

**The question:** which instruction format, dispatch loop and frame model give the fastest interpreter on .NET 10, under the JIT and NativeAOT, while supporting coroutines without OS threads?

## What Changes

A throwaway spike under `spikes/mini-vm/`, outside the product build.

- **A Lua subset front end.** It parses locals, globals, numbers, strings, arithmetic, comparison, `and`/`or`/`not`, `if`, `while`, numeric `for`, functions and closures with upvalues, calls and returns, and table constructor/index basics. It compiles to bytecode and multi-targets `netstandard2.0` and `net10.0`, which tests whether a front end can also run inside a source generator (the build-time compiler spike relies on this).
- **Interpreter variants to compare:**
  - **register-based** (Lua 5.1 style) vs **stack-based** bytecode;
  - packed **32-bit instructions** vs an array of instruction **structs**;
  - one **big `switch`** loop vs **handler tables** of function pointers (`delegate*`);
  - **reentrant** vs **non-reentrant** calls.
- **Benchmarks** written in the subset:
  - recursive `fib`;
  - numeric loops;
  - closures and upvalues;
  - string building;
  - table-light versions of `nbody` and `spectral-norm`.

  Each runs on the looah variants and, unchanged, on MoonSharp, NLua (native Lua through KeraLua) and Lua-CSharp. BenchmarkDotNet with `MemoryDiagnoser`.
- **`RESULTS.md`** with the numbers and a recommendation: instruction format, dispatch, frame model, and what they require of the call convention and coroutines.

**Out of scope:**
- The full Lua grammar and the standard library.
- Table internals (a simple table stands in; the table-layout spike covers them).
- Metatables beyond `__index` on tables.
- Error messages and debug info.
- The IL tier.

**Ordering:** uses the value layout recommended by `spike-value-representation`, or layout A if that spike hasn't finished. The table-layout, interop calls-and-coroutines, tiered IL compiler and build-time compiler spikes build on `spikes/mini-vm/`.

## Capabilities

### New Capabilities
None (spike; `skip_specs: true`).

### Modified Capabilities
None.

## Impact

- **New, isolated code:** `spikes/mini-vm/`, a base reused by later spikes and not released.
- **Spike-only dependencies:** BenchmarkDotNet, xUnit v3, and the competitor packages MoonSharp, NLua and Lua-CSharp (benchmarks only; not copied from).
- **Feeds M1:** the IR and call convention, the frame model and the interpreter design.
