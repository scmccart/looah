# Design

## Context

See proposal.md (Why). The mini VM has a register-based IR, a non-reentrant interpreter with frames in a managed stack array, and a call convention over stack slices. The IL tier has to fit that contract rather than define its own.

## Goals / Non-Goals

**Goals:**
- Measure the speedup a straightforward baseline compiler gives, and what it costs to compile.
- Prove that mixed calls, yields across compiled frames, and trimming the tier out under NativeAOT all work.

**Non-Goals:**
- Peak performance. This is a baseline compiler; speculation is a later question.

## Decisions

### D1. Translate bytecode to IL, one method per Lua function

- **Compiled form:** each Lua function becomes a `DynamicMethod` with signature `(ref ExecState, int base) -> int`, the same shape as an interpreter entry. That's what makes mixed calls cost the same.
- **Translation:** opcodes translate one to one. `ADD` emits a number check on both operands, adds the doubles and stores; otherwise it calls `Runtime.Arith(ref ExecState, op, a, b)`. Jumps become IL branches.
- **Register storage, two variants:**
  - **(a) shared stack:** registers are read and written in the Lua stack array through a `ref` to the frame base;
  - **(b) IL locals:** registers are cached in IL locals, written back to the stack before any call, yield or error.

  Variant (a) makes yield and resume trivial. Variant (b) may be faster. Measure both.

### D2. Mixed calls

- **Compiled functions hold an entry point:** the closure object keeps a reference to its compiled delegate, or null if not compiled.
- **The interpreter's `CALL`** checks the field and invokes the delegate.
- **Compiled code's `CALL`** goes through the same runtime helper, which runs the interpreter for functions that aren't compiled.

Measure the extra cost of each crossing against interpreted → interpreted calls.

### D3. Yields across compiled frames

**The yield sequence:**
1. Before each `CALL`, compiled code stores its `pc` in the frame. Under variant (b) it also writes back its registers.
2. If the callee yields, the runtime returns a "yielded" status.
3. The compiled code returns at once.
4. On resume, the interpreter continues the frame at the saved `pc` from the shared stack.

The frame stays interpreted until its function is next called, which may then use the compiled code again.

*Alternative, measured as a baseline:* never compile functions that contain calls. Too restrictive to keep, since any call can yield, but it shows the cost of the yield support.

### D4. When to compile

- **Counters:** a per-function call counter (threshold tunable, starting at 1,000), and a back-edge counter in `FORLOOP`/`JMP` back-edges.
- **When the threshold hits:** compile on the calling thread, or queue a background compile and keep interpreting. Compare the warm-up curves.
- **Compile cost:** time per opcode, and memory per compiled function, recorded for each benchmark.

### D5. Gating and trimming

- **Annotations:** the tier's entry point is marked `[RequiresDynamicCode]` and `[RequiresUnreferencedCode]` as needed.
- **Calling it:** the runtime calls the tier only inside `if (TierFeature.IsSupported)`, where `TierFeature.IsSupported` is a `[FeatureSwitchDefinition("Looah.IlTier")]` property that defaults to `RuntimeFeature.IsDynamicCodeSupported`.
- **Proof the tier is trimmed out:** `MiniVm.AotHarness` publishes with NativeAOT and the switch off; an IL/metadata check (`ilspycmd` on the trimmed output, or a type probe that must fail) shows `IlTier` types are gone. The JIT harness shows the tier engages.

### D6. Differential testing and allocations

- **Differential testing:** the conformance corpus runs in four modes: interpreter only, tier at threshold 1, tier with background compile, and stack-cached variant (b). Outputs must match exactly.
- **Allocations:** compiled steady-state execution of `fib` and the loops allocates nothing. The compile itself allocates, once per function.

## Risks / Trade-offs

- **[`DynamicMethod` costs and restrictions]** (no debugging symbols; visibility checks) → Use `skipVisibility` only for the runtime's own types, and record the effect on debugging.
- **[The speedup is too small to justify a second back end]** → That's a valid outcome; record it, and M5 may drop the tier.
- **[The IL-locals variant complicates yields]** → If its gain is small, recommend the shared-stack variant.

## Migration Plan

None. Removed with `spikes/mini-vm/` after M1.

## Open Questions

None.
