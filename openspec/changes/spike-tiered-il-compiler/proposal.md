# Proposal

**Milestone:** M0 (spike). Specs are skipped (`skip_specs: true`); the output is benchmark results and a recommendation for M1 and M5.

## Why

On desktop JIT hosts, compiling hot Lua functions to IL could beat any interpreter and let looah compete with MoonSharp and NLua on their home ground. A second back end affects the shared design, though: the register layout, the frame model, the call convention and coroutine yields all have to work for compiled code too. Those constraints have to be known before M1 fixes the contract, even though the tier itself is built in M5.

**The questions:**
- How much faster is a baseline IL compiler (no speculation; generic operations with fast paths) than the interpreter?
- Can interpreted and compiled functions call each other at no extra cost?
- Can a coroutine yield while a compiled function is on its stack?
- Can the tier be removed completely from NativeAOT builds?

## What Changes

A throwaway spike in `spikes/mini-vm/`, as an `IlTier` project with tests and benchmarks.

- **A baseline compiler** from the mini VM's register bytecode to `DynamicMethod` IL:
  - one IL method per Lua function;
  - Lua registers stay in the shared Lua stack array, not IL locals, as one option to compare;
  - fast paths for number arithmetic and comparison;
  - calls back into the runtime for the generic cases (metatables, strings, tables).
- **Mixed calls:** compiled → interpreted and interpreted → compiled through the shared call convention, with a cost per call close to that of interpreted → interpreted calls.
- **Yields with compiled frames on the stack.** Because registers live in the shared Lua stack, abandoning a compiled frame loses only the `pc`. On a yield, the compiled code saves its `pc` and unwinds, and on resume the *interpreter* continues that frame. The spike tests this, and compares it with not compiling functions that can yield.
- **When to compile:**
  - a call-count threshold and a loop back-edge counter;
  - compiling in the background vs inline;
  - the cost of compiling for each function size.
- **Gating:**
  - `[RequiresDynamicCode]` on the tier;
  - an `RuntimeFeature.IsDynamicCodeSupported` check;
  - a `[FeatureSwitchDefinition]` switch, so a NativeAOT publish removes the tier.

  A test verifies the published binary doesn't contain it and falls back to the interpreter.
- **Benchmarks:** the mini VM's scripts (`fib`, loops, closures, `nbody`, `spectral-norm`) run interpreter-only vs tiered vs compiled from the start, plus competitors. BenchmarkDotNet with `MemoryDiagnoser`.
- **Differential testing:** the conformance corpus runs on the interpreter and on the IL tier, with identical results required.
- **`RESULTS-iltier.md`:** speedups, compile costs, the mixed-call cost, the yield strategy, the gating outcome, and the requirements the IL tier places on the M1 contract.

**Out of scope:**
- Speculative optimisation, type feedback, deoptimisation, inlining Lua functions.
- On-stack replacement into compiled code mid-loop (only the reverse, compiled → interpreter on yield, is tested).
- Debug hooks.

**Ordering:** builds on `spike-interpreter-dispatch`, using its frame model and register contract, and on `spike-interop-calls-and-coroutines` for coroutines. Without the latter it tests yields with the mini VM's basic coroutine support.

## Capabilities

### New Capabilities
None (spike; `skip_specs: true`).

### Modified Capabilities
None.

## Impact

- **New, isolated code:** `spikes/mini-vm/IlTier*`, not released.
- **Feeds M1:** the register, frame and call-convention contract for all tiers.
- **Feeds M5:** the design of the dynamic IL tier.
