# Design

## Context

See proposal.md (Why). The spike reuses mini-vm's resumable interpreter, layout-B tables (D-021), the call API (D-027) and the interop generators. Strings are still .NET `string`s in the spike.

## Goals / Non-Goals

**Goals:**
- Measure allocation and GC behaviour per frame on game-like scripts, with each candidate on and off.
- Settle whether `ObjectPool<T>` or our own pool should back the runtime's reuse.

**Non-Goals:**
- Tuning a candidate past a reasonable first version, or tuning the GC.

## Decisions

### D1. Frame workloads and the frame harness

- Each `corpus/frames/*.lua` script defines `init()` and `frame(dt)`. The host calls `init` once, then `frame` 2,000 times after 200 warm-up frames.
- The harness forces a full collection before the measured run. Per frame, it reads `GC.GetAllocatedBytesForCurrentThread()` and a `Stopwatch`. Around the run, it reads `GC.CollectionCount(0..2)`, `GC.GetTotalPauseDuration()` and `GC.GetGCMemoryInfo()` (pause durations, heap size).
- Reported per script and configuration: bytes per frame, frame time p50/p99/max, collections per 1,000 frames, total and maximum pause, and peak heap.
- Each script ends with a checksum. Every configuration must produce the same checksum, so the comparison is like for like.

### D2. Candidates as engine options

`EngineOptions` gains flags: `TableShapes`, `StringFlyweights`, `ShareUpvaluelessClosures`, `CoroutinePool` (`None`, `ObjectPool`, `FreeList`) and `BufferPool` (same three values). Each configuration runs with everything off, with one candidate on, and with all adopted candidates on.

### D3. F1 table shapes

- A shape is an immutable, interned list of string keys with each key's slot index, plus a transition map (shape + key → next shape).
- A shaped table holds `Shape` and a `Value[]` of slots.
- Reading a string key looks the key up in the shape, which is a small linear scan or a dictionary above 8 keys.
- Writing an existing key stores into its slot. Adding a new string key follows the transition.
- Anything else falls back to the layout-B node table, preserving the values and the order `next` visits them in: a non-string key, assigning `nil` (removal), more than 16 keys, or a `next` traversal that writes.
- The gate is `TableSemanticsTests` and the conformance corpus passing on shaped tables.
- Also measured: memory per table (one shaped table against layout B) and field-read time.

### D4. F2 string flyweights

- A per-engine intern table holds strings of up to 40 characters produced at run time. It is weak, using `DependentHandle` like D-024, so interned strings that nothing references can still be collected.
- The `tostring` results of integers from -1,024 to 1,024 are cached in an array.
- Measured: bytes per frame saved, against the cost of the lookup on every concatenation (which may hurt `strings.lua`).

### D5. F3 closure sharing

- The `CLOSURE` instruction returns a cached `LuaClosure` from `RtProto` when the prototype captures no upvalues.
- Before adopting it, check identity semantics against PUC-Rio 5.1.5 with a fixture script, `corpus/frames/closure_identity.lua`. It compares `(function() end) == (function() end)` inside a loop, and uses closures as table keys. If PUC-Rio creates a distinct closure each time, F3 is rejected whatever it saves.

### D6. F4/F5 pooling

- **`ObjectPool`:** `DefaultObjectPool<T>` with a policy that resets state on return.
- **`FreeList`:** an engine-owned `Stack<T>`-style array, with no locking, capped at 64 entries.
- **Resetting:** clear only what was used. That means stack slots up to the high-water mark, frames up to the deepest depth, open upvalues and the buffers. This also covers D-024's stale-slot obligation.
- **When a coroutine returns to the pool:** only once it is dead and unreachable. A dead coroutine may still be referenced from Lua, so pooling happens when the scheduler or `coroutine.wrap` owns its only reference. The tests prove that a pooled thread never reaches Lua code that can still see it.

### D7. Correctness gates

- Every candidate keeps the full mini-vm test suite green: conformance on every tier, the PUC-Rio oracle, tables and coroutines.
- Pooling tests show that a reused thread carries no state from its last use. That covers upvalues, stack values, status and `HostData`.

## As built (deviations found while applying)

- **D1:** the interop workload lives in `corpus/frames-host/interop.lua`, because it needs the host's objects and cannot run on PUC-Rio. `GC.GetGCMemoryInfo` allocates, so it is read only in frames where a gen0 collection happened, and peak heap is only sampled then.
- **D2:** there is no `ShareUpvaluelessClosures` flag (D5 rejected F3) and no `BufferPool` flag (see D6).
- **D3:** shapes are a global tree shared by every engine, with copy-on-write transitions, and the tree is not bounded. Assigning `nil` keeps the table shaped: the slot holds nil, `next` skips it, and storing the key again reuses the slot. That makes clearing during a traversal (which 5.1 allows) work without a fallback. After the fallback every access goes through one more indirection.
- **D4:** F2 is a bounded, direct-mapped strong cache (4,096 slots, strings up to 40 characters), not a weak intern table. An evicted string is collected normally, so no `DependentHandle` is needed. It covers only `..` and `tostring`, because the spike has no `string` library.
- **D5:** PUC-Rio prints `false false false` / `false` / `3`: every evaluation makes a new closure, so F3 was rejected and not built.
- **D6:** pooling covers `coroutine.wrap` threads and scheduler jobs. Threads from `coroutine.create`, and any thread Lua obtained with `coroutine.running`, are never pooled. Reset clears the whole stack and frame arrays (and shrinks oversized ones), not just up to a high-water mark. Steady-state calls already allocate nothing (D-027), so there is no per-call buffer for F5 to pool. F5 is measured as primitives instead: renting and returning a 16-slot `Value[]` from `ArrayPool`, `ObjectPool` and a free list, against allocating it.

## Risks / Trade-offs

- **[GC numbers are noisy]** → Use fixed frame counts, a full collection before measuring, and median runs, and repeat each configuration 5 times. Report the spread.
- **[Shapes can slow down tables that keep changing shape]** → The fallback is one-way, and fallback cost is measured on a mixed workload.
- **[A weak intern table has its own cost]** → It is measured separately, so a strong table limited by length can be compared with the weak one.

## Migration Plan

None. Removed with `spikes/mini-vm/` after M1.
