# Design

## Context

See proposal.md (Why). This spike also produces the mini VM the later spikes reuse, so its base code (front end, value type, simple table) is kept tidy enough to build on. The interpreter variants themselves are throwaway.

## Goals / Non-Goals

**Goals:**
- Rank the interpreter variants on realistic small programs, under the JIT and NativeAOT.
- Decide the frame model, including what it means for coroutines and stack depth.
- Leave a reusable mini VM for the dependent spikes.

**Non-Goals:**
- Complete semantics or Lua error messages. The subset only has to be correct for the benchmarks and tests.

## Decisions

### D1. Layout

| Project | TFM | Role |
| --- | --- | --- |
| `MiniVm.Frontend` | netstandard2.0; net10.0 | Lexer, parser, compiler to an in-memory IR, then lowering to each bytecode format |
| `MiniVm.Runtime` | net10.0 | Value type, simple table, closures and upvalues, interpreter variants |
| `MiniVm.Tests` | net10.0 | xUnit v3: subset conformance, run on every variant |
| `MiniVm.Benchmarks` | net10.0 | Benchmarks and competitor adapters |
| `MiniVm.AotHarness` | net10.0 | Published with NativeAOT; times the same programs |

The front end on `netstandard2.0` uses no APIs newer than the target. It polyfills `Span` through `System.Memory`. If that proves costly, the finding goes into `RESULTS.md`.

### D2. One IR, several encodings

The compiler emits a register-based IR (Lua 5.1-like: `MOVE`, `LOADK`, `GETUPVAL`, `GETTABLE`, `ADD`, `EQ`/`LT` with a jump, `FORPREP`/`FORLOOP`, `CALL`, `RETURN`, `CLOSURE`, …). Two lowerings follow:
- to packed 32-bit register instructions, or to struct instructions;
- to a stack-based format (a separate lowering pass).

Every variant passes the same conformance tests (`ConformanceTests` over a corpus of subset scripts with expected output).

### D3. Dispatch candidates

- **Big `switch`:**
  - one method, with the hot locals (`pc`, `base`, register span, constants) kept in locals;
  - `ref` locals and `Unsafe.Add` to skip repeated bounds checks, while staying type-safe (no pointer casts that hide object references).
- **Handler table:** `delegate* managed<ref Frame, uint, int>` per opcode. It's AOT-safe because function pointers to static methods are fine under NativeAOT.
- Record how the JIT compiles the `switch`: a jump table or a chain of comparisons. Use `DOTNET_JitDisasm` on the JIT, and inspect the NativeAOT output where practical.

### D4. Frame models

- **Reentrant:** each Lua call runs the interpreter recursively on the .NET stack. Simple and fast to call, but:
  - deep recursion overflows the .NET stack, which can't be caught, so it needs a depth guard;
  - coroutines would need a thread each, or a full unwind.
- **Non-reentrant:**
  - one loop per coroutine, with frames in a managed stack array;
  - Lua→Lua calls push a frame without recursing in .NET;
  - .NET callbacks into Lua start a nested loop.

  Coroutines become a separate stack, and yield/resume just switch stacks. Yielding across a .NET callback still needs a continuation; that's left to the calls-and-coroutines spike.
- Measure call overhead (`fib`), the cost of a depth guard, and maximum recursion depth before failure for each.

### D5. Competitors and fairness

- The same `.lua` source runs everywhere.
- Each competitor gets its recommended setup: precompiled chunks or cached functions where available, and its default options otherwise.
- NLua runs native PUC Lua through P/Invoke, so it's a reference point for native speed, not a like-for-like .NET comparison.
- Results report the ratio against the fastest looah variant.

### D6. AOT, allocations and tiers

- **AOT:** the interpreter uses no dynamic code, so it's AOT-safe by construction; `MiniVm.AotHarness` proves it with a warnings-as-errors publish.
- **Allocations:** frames, argument passing and returns must not allocate per call in the steady state. Closures and tables allocate when created, as in Lua. Benchmarks assert zero allocated bytes for `fib` and the loop benchmarks after warm-up.
- **Tiers:** the frame model and register layout are what IL-compiled code and generated C# will share, so `RESULTS.md` describes them as a contract draft.

## Risks / Trade-offs

- **[The subset hides costs the full language adds]** (metatables on every index, varargs, error handling) → `RESULTS.md` lists which costs aren't measured. The table-layout and coroutines spikes add metatable and yield costs.
- **[Competitor setup is unfair]** → Document each setup, and use each project's own examples where available.
- **[Building the subset front end eats the timebox]** → Grammar limited to what the benchmarks use. No error recovery.

## Migration Plan

None. `spikes/mini-vm/` stays until the dependent spikes are archived and M1 is written, then it's removed.

## Open Questions

None.
