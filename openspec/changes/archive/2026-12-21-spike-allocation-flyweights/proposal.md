# Proposal

**Milestone:** M0 (spike). Specs are skipped (`skip_specs: true`); the output is measurements and a recommendation for M1.

## Why

Game hosts see garbage collection as frame hitches, so how much a script allocates matters as much as how fast it runs. The earlier spikes made the hot paths allocation-free: calls, field access, resume and yield. Ordinary scripts still allocate, though. A short-lived vector table, a closure passed as a callback, a coroutine per AI agent, or a string built for the UI each allocates every frame.

**The question:** which sharing (flyweight) and pooling techniques cut allocation, GC count and pause time on game-like per-frame workloads, without changing Lua 5.1 semantics? Is `Microsoft.Extensions.ObjectPool<T>` good enough, or does a pool of our own pay for itself?

## What Changes

This is a throwaway spike, added to `spikes/mini-vm/` as a `Flyweights` benchmark project, with tests in the existing test projects.

- **Frame workloads:** new `corpus/frames/` scripts, each run for a fixed number of frames by a host loop:
  - `particles`: temporary `{x=, y=}` vector tables;
  - `ui`: string building with `..`, `tostring` and `string.format`;
  - `ai`: a coroutine per agent, spawned and finished as agents come and go;
  - `events`: closures registered and dropped as callbacks;
  - `interop`: host→Lua calls that pass `[LuaTable]` copies, `[LuaTableView]` views or userdata.
- **Candidates,** each behind an engine option so one build compares them on and off:
  - **F1, table shapes:** tables built from string-keyed constructors share one key layout (a hidden class), so each table holds only its values. Any other write falls back to the normal node table.
  - **F2, string flyweights:** short strings produced at run time (`..`, `tostring`, `string.sub`, `string.format`) are interned, and small integers' `tostring` results are cached.
  - **F3, closure sharing:** a function expression with no upvalues returns one shared closure per prototype. It is adopted only if PUC-Rio 5.1 gives the same results, since closure identity is visible through `==` and table keys.
  - **F4, coroutine pooling:** finished coroutines' `LuaThread` objects (stacks, frames and buffers) are reused. Three versions are compared: no pool, `ObjectPool<T>` (`DefaultObjectPool`), and our own single-threaded free list, which can be lock-free because the VM runs on one thread (D-028).
  - **F5, buffer pooling:** the same three-way comparison for per-call scratch buffers (varargs, marshalling).
- **Measurement:**
  - BenchmarkDotNet with `MemoryDiagnoser` for time and bytes;
  - a frame harness that records per-frame time (p50, p99, max), bytes allocated per frame, gen0/1/2 collection counts, total and maximum GC pause, and peak managed heap;
  - the frame harness also published as NativeAOT;
  - the frame scripts also on MoonSharp, Lua-CSharp and NLua, with the caveat that NLua's native heap is invisible to the .NET GC.
- **`RESULTS-flyweights.md`:** the numbers, and an adopt-or-reject call for each candidate with its conditions.

**Out of scope:**
- Lazy table parts, which already exist: empty tables share one empty array until their first insert.
- Pooling Lua tables or closures themselves, which is unsafe because references to them escape into the Lua heap.
- GC configuration (server GC, `GCSettings.LatencyMode`). It is reported, not tuned.
- Interned byte strings (D-010), which M1 builds. F2 measures interning on the spike's .NET strings.

**Ordering:** builds on the table, call and coroutine, and interop spikes (`spikes/mini-vm/`).

## Capabilities

### New Capabilities
None (spike; `skip_specs: true`).

### Modified Capabilities
None.

## Impact

- **New code:** isolated in `spikes/mini-vm/` and not released. There are new engine options in the spike runtime, all off by default.
- **New spike-only dependency:** `Microsoft.Extensions.ObjectPool`.
- **Feeds M1:** which flyweights the runtime adopts, the pooling primitive, and allocation budgets per workload. The interop measurements also feed D-030's proposed analyzer for expensive copies.
