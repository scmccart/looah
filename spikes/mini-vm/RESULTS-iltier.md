# Tiered IL compiler: results

Spike `spike-tiered-il-compiler` (`openspec/changes/archive/2026-12-21-spike-tiered-il-compiler`). It adds an optional compiled tier to
the mini VM's resumable interpreter (D-025): each Lua function becomes one `DynamicMethod`, with the interpreter's
frame contract, so the two call each other freely, yields cross compiled frames, and NativeAOT trims the tier away.

- `src/IlTier/IlCompiler.cs`: the compiler (`IlCompiler`, `TierOptions`, `RegisterMode`), a separate assembly so
  trimming can drop it whole.
- `src/MiniVm.Runtime/Tier.cs`: what the runtime adds. `TierOps` are the helpers compiled code calls, and
  `TierFeature` is the feature switch. `ITierCompiler`, `CompiledFunction` and the per-function counters are in
  `Objects.cs`, and the interpreter hooks are in `Resumable.cs`.
- `tests/IlTier.Tests`: 86 tests. `bench/IlTier.Benchmarks` has `Tiers` and `Crossings` (BenchmarkDotNet) and
  `compile`/`warmup`/`check` console modes. `bench/MiniVm.AotHarness iltier` is the gating check.

Machine: i7-10875H, Windows 11, .NET 10.0.16. The BenchmarkDotNet numbers are ShortRun (D-003): exploratory, with
error bars of about ±10%. Every speedup claimed below is far outside them.

## Design as built

- **Compiled form (D1):** a `DynamicMethod` with signature `bool (LuaEngine, LuaThread)`. It runs the frame at
  `th.Frames[th.Depth]`, which the caller pushed exactly as for the interpreter. It returns false once it has
  returned, with results stored and the frame popped, and true if a callee yielded.
- **Translation:** opcodes translate one to one into calls of `TierOps` helpers with constant operands. The helpers are
  the interpreter's handlers, marked `AggressiveInlining`, so the JIT inlines them and removes decoding and dispatch.
  Jumps become IL branches. Calls, returns, closures, the generic `for` and slow paths stay real calls.
- **Registers, (a) shared stack:** registers live in the Lua stack, reached through a `ref Value` to the frame base,
  which is reloaded after every call.
- **Registers, (b) IL locals:** registers are IL locals, loaded at entry and written back before every call and
  return. Functions that create closures or use a generic `for` need their registers in the stack, so they fall
  back to (a).
- **Mixed calls (D2):** the interpreter's `CALL` checks `Proto.Compiled` and invokes the delegate. Compiled code's
  `CALL` goes through `TierOps.Call`, which pushes the frame, then invokes the callee's delegate or runs a nested
  interpreter loop that stops when the callee returns.
- **Yields (D3):** before each call, compiled code stores the resume `pc` in its frame, and under (b) writes back its
  registers. If the callee yields, every compiled frame on the .NET stack returns true at once, and the coroutine
  yields as usual. On resume, the interpreter continues each suspended frame from its saved `pc`, from the stack.
  The function's next call uses its compiled code again.
- **Errors:** compiled frames are ordinary `CallInfo` frames, so a Lua error unwinds them the same way: the resumable
  loop's `Unwind` finds the protected frame and drops the frames above it. A `pcall` issued by compiled code catches
  its own callee's error and writes it into the status slot.
- **Stack depth:** each compiled call nests a .NET frame. Interpreter → compiled calls probe
  `TryEnsureSufficientExecutionStack` every time, and compiled → compiled calls probe every 8th depth. When the stack
  runs low, further calls stay in one interpreter loop, so deep Lua recursion degrades to interpreting instead of
  crashing (`MixedCallTests.Deep_mutual_recursion_does_not_overflow_the_dotnet_stack`, 100,000 levels).

## Speedup

`Tiers` (ShortRun, one `bench()` call per op, mean):

| Script | Interpreter (resumable) | SwitchPacked | Tiered (defaults) | Always compiled, shared stack | Always compiled, IL locals | NLua | Lua-CSharp | MoonSharp |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| fib | 36.0 | 34.0 | **17.9** | 18.6 | 32.5 | 16.3 | 57.5 | 205.6 |
| loops | 45.2 | 44.1 | **18.1** | 16.9 | 14.6 | 28.5 | 59.7 | 488.2 |
| closures | 19.2 | 16.7 | **12.6** | 17.6 | 12.8 | 14.9 | 34.3 | 93.8 |
| strings | 4.9 | 4.6 | **4.4** | 4.4 | 3.8 | 8.1 | 9.7 | 16.7 |
| nbody | 150.1 | 156.7 | **120.0** | 113.3 | 113.0 | 66.2 | 186.0 | 751.8 |
| spectral | 45.6 | 42.0 | **29.5** | 29.7 | 43.7 | 19.9 | 65.1 | 325.7 |

All times in ms. Allocation per op is identical across the interpreter and every compiled mode: 0 B on fib and loops,
2.8 KB on nbody, 13.5 KB on spectral, 3.7 MB on closures and 4.8 MB on strings, all made by the scripts themselves.
`closures` shows the largest ShortRun noise: an earlier run had shared-stack always-compiled at 14.1 ms.

- **Shared stack (a):** with the default thresholds, compiled code runs the call- and arithmetic-heavy scripts
  1.5–2.5× faster than the resumable interpreter: fib 2.0×, loops 2.5×, closures 1.5×, spectral 1.55×. The table-heavy `nbody` gains about 1.25×: its time is in
  `GetTable`/`SetTable` with string keys, which compile to the same helper calls the interpreter makes. `strings`
  gains least, since its time is in string building in the runtime.
- **Against the competitors:** the tier puts the mini VM ahead of NLua (native Lua 5.1 through P/Invoke) on loops,
  closures and strings, and level with it on fib, within ShortRun error. NLua still leads on nbody and spectral, where table access dominates. Both stay
  far ahead of Lua-CSharp and MoonSharp.
- **Allocations:** compiled steady state allocates nothing beyond what the script itself allocates. That is zero for
  `fib` and `loops`, asserted in `TierAllocationTests.Compiled_steady_state_allocates_nothing` for both variants.

## Register variants

The IL-locals variant (b) wins where loops run without calls: 14% on `loops` and 13% on `strings`, and it is level on
`nbody`. It loses where functions call often: 1.75× slower than (a) on `fib` and 1.47× on `spectral`, because every call writes back
and reloads registers. It also needs a fallback for closures and the generic `for`. The gain is small and
workload-dependent, and the cost is a second register model with write-back rules that yields, errors and debug
hooks must all respect. **Recommendation: (a) shared stack.** Revisit (b) only as an optimization for leaf loops,
with liveness analysis to write back only live registers.

## Mixed calls

`Crossings`: 100,000 calls of `function f(x) return x end` from a loop, quiet ShortRun:

| Caller → callee | Mean |
| --- | ---: |
| interpreted → interpreted | 6.7 ms |
| interpreted → compiled | 5.5 ms |
| compiled → interpreted | 6.0 ms |
| compiled → compiled | 5.0 ms |

Every crossing lands within the noise of interpreted → interpreted, so there is no measurable penalty for mixing.
Compiled → interpreted pays for a nested interpreter loop per call, and that loop's entry cost is hidden by the
callee doing almost nothing. `MixedCallTests` checks correctness in both directions, including recursion.

## Yields

`TierYieldTests` passes for both register variants:
- a callee yield suspends a compiled caller;
- `coroutine.yield` can be called directly from compiled code;
- a yield inside a compiled `for` loop leaves the rest of that call to the interpreter, and the next call is compiled
  again;
- a yield inside a `pcall` issued by compiled code works.

The design's alternative, never compiling functions that contain calls, isn't needed: the yield support costs one
store of the resume `pc` per call, and nothing else on the path that doesn't yield.

## Tier-up policy

**Counters.** There is a call counter per function, also counted when the host or a coroutine enters a function,
and a back-edge counter in `FORLOOP`. Either reaching its threshold requests a compile. The defaults are 1,000
calls and 10,000 back-edges. `TierUpTests` checks that a function compiles exactly at the threshold, that a hot loop
compiles its function for the next call, and that background compilation publishes, all with unchanged results.

**Compile cost** (`IlTier.Benchmarks compile`; emit is the IL generation and delegate creation; the JIT compiles each
`DynamicMethod` at its first call):

| Script | Functions | Instructions | IL bytes | Emit per instruction | Emit allocation per function |
| --- | ---: | ---: | ---: | ---: | ---: |
| fib | 3 | 24 | 470 | (first use: 5.6 ms one-time reflection warm-up) | 2.8 KB |
| loops | 2 | 30 | 625 | 4.8 µs | 4.1 KB |
| closures | 4 | 39 | 852 | 4.2 µs | 3.6 KB |
| strings | 2 | 39 | 860 | 2.7 µs | 6.1 KB |
| nbody | 5 | 277 | 6,634 | 1.3 µs | 10.5 KB |
| spectral | 6 | 116 | 2,724 | 2.3 µs | 4.9 KB |

That is about 24 IL bytes and 1–5 µs of emit per Lua instruction. The JIT then adds roughly the time of a normal
method of that size. A 300-instruction function costs well under a millisecond to tier up.

**Warm-up curves** (`warmup`, ms per `bench()` call on a fresh engine, calls 1–8):

```
fib       interpreter      61.2  35.0  37.7  34.9  38.0  36.6  37.0  46.1
          inline 1000      34.7  19.9  21.5  23.5  20.4  23.1  25.7  25.8
          background 1000  32.9  27.2  20.5  20.2  20.2  20.3  20.6  20.3
          inline 1         23.7  19.5  19.4  24.3  19.4  19.4  30.0  20.6
loops     interpreter      51.1  58.3  53.2  50.7  60.1  58.6  66.3  49.5
          inline 1000      69.8  37.0  21.3  18.4  18.3  18.2  18.5  19.0
          background 1000  55.4  22.0  19.2  18.4  18.4  18.2  18.3  18.4
          inline 1         26.2  18.9  19.4  22.1  19.4  18.8  18.4  18.3
spectral  interpreter      58.3  56.6  54.6  53.7  51.5  50.4  49.3  48.1
          inline 1000      33.7  25.7  25.8  25.7  25.3  25.8  25.4  25.1
          background 1000  32.2  25.1  25.0  25.1  25.1  25.1  24.8  24.4
          inline 1         40.8  24.8  25.2  25.2  25.0  24.6  24.7  24.8
```

- With the default thresholds, both inline and background compilation reach compiled speed by the second or third
  call. Background never blocks the calling thread, and its curve matches inline from call 3.
- Compiling everything at the first call (`inline 1`) is fastest to warm up on these small scripts, but it would
  compile every cold function of a large mod.
- **Found on the way:** the dynamic methods are compiled fully optimized, but the `TierOps` helpers they call out of
  line (calls, returns) started at Tier-0. That held compiled `fib` at interpreter speed for its first seven calls,
  confirmed by `DOTNET_TieredCompilation=0` removing the delay. Those helpers are now
  `[MethodImpl(AggressiveOptimization)]`.

**Recommendation:** count calls and back-edges with thresholds around 1,000 and 10,000, and compile in the
background. Background compiles never stall a frame, which matters more in a game than reaching speed one call
sooner. Inline compilation stays an option for hosts that want determinism (tests, benchmarks).

## Gating

- `IlCompiler` is `[RequiresDynamicCode]`, in its own assembly. The runtime never references it: hosts install it
  under `if (RuntimeFeature.IsDynamicCodeSupported && TierFeature.IsEnabled)`, where `TierFeature.IsEnabled` is a
  `[FeatureSwitchDefinition("Looah.IlTier")]` property, on by default.
- A single `[FeatureGuard]` property combining the two would be neater, but the trim analyzer rejects any guard body
  other than the bare `RuntimeFeature` check (IL4000), so the pair is spelled out at the install site.
- **The harness:** `bench/MiniVm.AotHarness iltier` runs the six bench scripts with the tier installed under that
  guard. A type probe whose name is assembled at run time then checks whether `IlCompiler` survived.
  - JIT (`dotnet run -c Release -p:PublishAot=false -- iltier`): tier engaged, type present, checksum
    `542DC4C9C8C309DD`.
  - NativeAOT (`dotnet publish -r win-x64`): no trim or AOT warnings, tier not engaged, type absent, and no
    `IlCompiler` or `MiniVm.IlTier` strings in the binary. Same checksum, so the interpreter-only run gives
    identical results.
  - Note: with `PublishAot=true` in the project, a plain `dotnet run` already sets `IsDynamicCodeSupported` to false,
    so it behaves like AOT. That's why the JIT run turns `PublishAot` off.

## Differential testing

`ConformanceTests` (`tests/IlTier.Tests`) runs the conformance corpus and the six bench scripts in four modes:
- interpreter only;
- tier at threshold 1 (every function compiled at its first call);
- background compilation at threshold 1, where the interpreter runs until each compile lands;
- the IL-locals variant at threshold 1.

The outputs are identical in all four modes (task 4.1), and the bench results equal the interpreter's exactly.

## Recommendation

- **Build the IL tier in M5, as planned, on the shared-stack model.** It is a large win (1.5–2.5× on
  call/arithmetic-heavy code) for little machinery: about 400 lines of emitter, plus helpers that are the
  interpreter's own handlers.
- **Yields resume in the interpreter.** No state-machine lowering is needed, because the frame contract already
  carries everything a resume needs.
- **Tier up on counters, compiling in the background.**
- **Gate the tier with `RuntimeFeature.IsDynamicCodeSupported` and the `Looah.IlTier` switch,** in a separate
  assembly.
- **Table access is the next bottleneck.** It needs inline caches or shape-specialized access in the compiled code;
  the table spike's layout work (D-021) is where that starts.

### Requirements on the M1 register/frame/call contract

These are what let the tier stay this thin, so M1 must keep them:

1. **Frames are data.** The `CallInfo` (closure, base, `pc`, return slot, wanted results, flags) lives in an array
   on the thread, and every entry to the interpreter starts from it (D-025). Compiled code pushes and pops the same
   frames.
2. **Registers live in the thread's stack at `base + r`** whenever control can leave the function: calls, returns,
   yields, errors. That is the shared-stack model; any caching in locals must write back before those points.
3. **One call protocol.** Arguments go at `func + 1..`, results to `func..`, with the wanted count in the frame. A
   single runtime entry (`TierOps.Call`) handles every callee kind: Lua, compiled, .NET, `pcall`, continuation
   functions.
4. **A resumable `pc`.** Compiled code saves the `pc` after each call, and the interpreter can continue any frame from
   any saved `pc`. The bytecode must stay executable even when a compiled version exists.
5. **Per-function hooks.** Each prototype has a mutable compiled-entry field (published with a volatile write, for
   background compiles) and call and back-edge counters.
6. **The stack array can move.** Compiled code reloads its base reference after anything that can grow the stack. The
   interpreter currently only reloads after calls, which leaves a latent bug when a metamethod grows the stack. M1
   should reload after every operation that can run Lua, in both tiers.
7. **Bounded .NET nesting.** Each compiled frame uses .NET stack, so every interpreter → compiled entry probes the
   stack, and running out degrades to interpreting rather than overflowing.
