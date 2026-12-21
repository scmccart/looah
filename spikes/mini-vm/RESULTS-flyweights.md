# Spike results: allocation flyweights and pooling

Change: `openspec/changes/archive/2026-12-21-spike-allocation-flyweights`. Builds on `spikes/mini-vm` (resumable variant, layout B tables). Machine: i7-10875H, 32 GB, Windows 11, .NET SDK 10.0.405 / runtime 10.0.16, x64, workstation concurrent GC.

**Recommendation:**
- **F1 table shapes: adopt** for tables with up to 16 string keys, falling back one way to layout B. They cut a 3-key record from 280 B to 168 B and its creation time by 42%, field reads and writes are about 30% faster, and they take 24% of the bytes out of `particles` and 40% out of the copy form of interop. A table created empty and then used as an array pays for the fallback (see `events`), so in M1 the choice should be made at the first key. The spike's shape tree is global and unbounded, so M1 must make it per engine with caps (D-038), since modding hosts run untrusted scripts.
- **F2 string cache: reject** in this form. It saves 29% of `ui`'s bytes, but it makes `ui` slower (p50 71 → 118 µs) and raises its total pause from 0.8 to 6.4 ms, the opposite of the goal. The cache hits only 32% of the time, and every miss writes a young string into an old array. M1 should get the saving from D-010's interned strings with a precomputed hash instead, and keep a small static cache for integer `tostring` only.
- **F3 closure sharing: rejected.** PUC-Rio makes a distinct closure on every evaluation (`closure_identity.puc`), so sharing would be visible to Lua.
- **F4 coroutine pooling: adopt**, with an engine-owned free list. It takes `ai` from 13.5 KB to 2.1 KB a frame and from 1.5 gen0 collections per 1,000 frames to none. A rent and return costs 4 ns with the free list, 20 ns with `ObjectPool<T>` and 91 ns (plus 1,768 B) for a new thread. Pool only `coroutine.wrap` threads and scheduler jobs, never one Lua can still reach.
- **F5 buffer pooling: nothing to pool.** Steady-state calls already allocate nothing (D-027). For a buffer M1 does need, use a free list or `ArrayPool<T>.Shared`, not `ObjectPool<T>`, which was the slowest of the three.
- **`ObjectPool<T>` against our own pooling:** our free list wins every comparison: about 5× faster for threads and 2× for buffers. `ObjectPool<T>` is thread-safe, which an engine that is single-threaded by design doesn't need. It's not worth the dependency in the runtime.
- **Interop:** views allocate nothing per frame. The copy form allocates one table per object per call: 56 KB a frame for 200 entities, 6.5 gen0 collections per 1,000 frames. That supports the D-030 analyzer warning on copies passed every frame.

## What was built

```
spikes/mini-vm/
  src/MiniVm.Runtime/
    Flyweights.cs       EngineOptions, PoolKind, StringCache (F2), ObjectPoolCoroutines / FreeListCoroutines (F4),
                        ILuaIndexable (host objects for the interop forms)
    Tables/ShapedTable.cs  Shape (global tree, copy-on-write transitions) + ShapedTable with one-way NodeTable fallback
    FrameWorkloads.cs   FrameRunner (init/frame/checksum, allocation-free calls), InteropWorkload (copy, userdata view, table view)
    Engine.Calls.cs     NewPoolableCoroutine / ReleaseCoroutine; coroutine.wrap pools; coroutine.running marks a thread escaped
    Objects.cs          LuaThread.Reset (closes upvalues, clears stack, frames and buffers, shrinks oversized arrays)
  src/Interop.Calls/LuaScheduler.cs   jobs run on pooled threads, released when they return or fail
  corpus/frames/        particles, ui, ai, events, closure_identity (+ .puc from PUC-Rio 5.1.5)
  corpus/frames-host/   interop.lua (needs host objects, so no PUC-Rio fixture)
  bench/Flyweights.Benchmarks   frame harness (`frames`), competitors (`competitors`), `strings-stats`,
                                BenchmarkDotNet: ShapedTables, StringFlyweights, Pools, BenchCorpus
  bench/MiniVm.AotHarness       `frames` mode: the same harness, published as NativeAOT
  tests/MiniVm.Tests/FlyweightTests.cs        99 tests
  tests/Interop.Calls.Tests/PooledJobTests.cs  2 tests
  tests/MiniVm.Tables.Tests     Shaped added to every layout theory
```

## Correctness

- Every frame workload gives PUC-Rio's checksum (within 1e-9 relative) under all six configurations: off, each candidate alone, and all adopted candidates together.
- The conformance corpus passes on the resumable variant under all six configurations.
- `MiniVm.Tables.Tests` runs its semantics, traversal, weak-table and metatable-cache theories on shaped tables too: 143 tests, 0 failures.
- The interop checksum is the same for the three forms under all six configurations.
- **Pooling:** a closure over a local of a dead coroutine keeps its value after the thread is reused (its upvalue was closed on reset). A reused thread has no `HostData`, is `Suspended`, and starts fresh. A thread Lua saw through `coroutine.running`, and threads from `coroutine.create`, are never reused. A dead wrapper still fails with `cannot resume dead coroutine`. A finished scheduler job's thread is reused by the next job.
- **String cache:** concatenation and `tostring` give the same text as the plain path for every pair in a sample that includes -0, 1e14, NaN, 1e100 and strings near the 40-character limit. A cached concatenation returns the same instance and allocates nothing. After 200,000 distinct strings, the first one is collected.
- The whole mini-vm suite passes with every option off.

## Method

- **Frame harness (design D1):** 200 warm-up frames and a full collection, then 2,000 measured frames at dt = 1/60. Each configuration runs 5 times on a fresh engine. The tables show the median of each column, with the range of bytes per frame.
- **Bytes per frame** comes from `GC.GetAllocatedBytesForCurrentThread`, and it was identical in all 5 runs everywhere, so allocation figures are exact. Times and pauses vary by about ±20% between runs; read differences smaller than that as ties.
- **Peak heap** is sampled only after a collection (reading `GC.GetGCMemoryInfo` allocates), so it is unreliable for workloads that rarely collect.
- **Micro-benchmarks:** BenchmarkDotNet ShortRun with `MemoryDiagnoser`. These are for the size of an effect and for allocations, not for close calls (D-003).

## Results (JIT)

| Workload | What allocates | off B/frame | all B/frame | Change | Where it comes from |
| --- | --- | ---: | ---: | ---: | --- |
| particles | two `{x, y}` tables per particle per frame | 200,000 | 152,000 | −24% | F1 |
| ui | labels from `..` and `tostring` | 53,505 | 37,790 | −29% | F2 (rejected: slower, longer pauses) |
| ai | a `coroutine.wrap` per respawned agent | 13,472 | 2,065 | −85% | F4 |
| events | two closures per event | 12,456 | 12,584 | +1% | none; closures must stay distinct (F3 rejected) |
| interop: copy | a table per entity per call | 56,000 | 33,600 | −40% | F1 |
| interop: userdata view | nothing | 0 | 0 | | |
| interop: table view | nothing | 0 | 0 | | |

- **What remains in `ai`** (2,065 B/frame) is the wrapper function and the Lua closure for each respawn, which Lua semantics require.
- **`events`** gains 128 B a frame under shapes. Its two handler lists are created as `{}`, so they start shaped and fall back on their first integer key, and each then carries an empty shaped table in front of the layout-B table. In M1, an empty `{}` should choose shaped or array storage at its first key, not at creation.
- **Pauses:** the candidates that cut bytes also cut collections (`particles` 23.5 → 18.0 gen0 per 1,000 frames, `ai` 1.5 → 0). No workload reached gen1 or gen2 under any configuration. The exception is F2 on `ui`: fewer collections (6.0 → 4.5) but each much longer.
- **Benchmark corpus** (does anything cost where it doesn't help?): `fib`, `loops`, `closures`, `nbody` and `spectral` are within noise between off and all. `strings` allocates 72% less with the string cache (4.8 MB → 1.3 MB) and its gen2 collections fall from 55 to 39 per 1,000 operations, but it ran 19% slower in this short run, within the run's wide error bars.

### Micro-benchmarks

| Operation | Time | Allocated |
| --- | ---: | ---: |
| Create a 3-key table, layout B | 92.8 ns | 280 B |
| Create a 3-key table, shaped | 54.1 ns | 168 B |
| Read a field, layout B / shaped | 3.3 / 2.3 ns | 0 |
| Write a field, layout B / shaped | 4.2 / 2.9 ns | 0 |
| `"hp: " .. 42`, plain | 26.7 ns | 40 B |
| `"hp: " .. 42`, cache hit | 27.1 ns | 0 |
| `"hp: " .. n`, cache miss | 83.2 ns | 48 B |
| `tostring(1234)`, plain / cached | 9.3 / 23.2 ns | 32 / 0 B |
| New coroutine thread | 91.2 ns | 1,768 B |
| Thread rent and return, `ObjectPool<T>` | 19.8 ns | 0 |
| Thread rent and return, free list | 4.1 ns | 0 |
| New 16-slot `Value[]` | 19.7 ns | 280 B |
| 16-slot buffer, `ArrayPool<T>.Shared` | 21.4 ns | 0 |
| 16-slot buffer, `ObjectPool<T>` | 31.7 ns | 0 |
| 16-slot buffer, free list | 13.8 ns | 0 |

Read and write times are per field (each benchmark does three).

### Why F2 costs pause time

- On `ui`, 1.49 million of 2.20 million lookups missed (32% hits; `strings-stats`). The labels mix a counter with entity ids, so most of them are new each frame.
- A miss stores a new string into the cache array, which has been promoted to gen2. Every such store marks a card, so each gen0 collection scans the cache and promotes the strings it still holds, and they die later at greater cost. That is the likely cause of the longer pauses (0.10 → 0.77 ms maximum); the spike didn't trace the GC to confirm it.
- A cache only helps when results repeat. That is true of integer `tostring` and of constant concatenations, and those are cheaper to handle at compile time or with a static table.

## NativeAOT

`MiniVm.AotHarness frames` published with no trim or AOT warnings (`PublishAot`, win-x64). Every checksum matches the JIT run. Bytes per frame match the JIT within about 1% (`ai` 13,369 against 13,472, `ui` with F2 37,657 against 37,790), and every conclusion above holds: shapes cut `particles` to 152,000 B and its total pause from 12.0 to 8.0 ms, pooling takes `ai` to 1,961 B and zero collections, and F2 again raises `ui`'s total pause (0.7 → 6.1 ms).

## Competitors

The frame scripts through the same harness on the other engines (JIT, median of 5).

| Workload | mini-vm off | mini-vm all | MoonSharp | Lua-CSharp | NLua (native) |
| --- | ---: | ---: | ---: | ---: | ---: |
| particles, B/frame | 200,000 | 152,000 | 1,992,696 | 632,120 | 24 |
| particles, p50 µs | 247 | 249 | 1,070 | 394 | 362 |
| ui, B/frame | 53,505 | 37,427 | 430,065 | 26,270 | 24 |
| ui, p50 µs | 85 | 108 | 255 | 108 | 89 |
| ai, B/frame | 13,472 | 2,065 | 13,677,428 | 8,327 | 24 |
| ai, p50 µs | 34 | 24 | 870 | 64 | 159 |
| events, B/frame | 12,456 | 12,584 | 250,064 | 24,112 | 24 |
| events, p50 µs | 28 | 33 | 142 | 39 | 21 |

- **NLua's** Lua heap is native, so its bytes are invisible to the .NET GC; its own collector still pauses, but this harness can't see it. Its 24 B is the call wrapper.
- **MoonSharp** allocates 10 to 1,000 times as much, and on `ai` reaches gen2 (17.5 per 1,000 frames) with pauses up to 36 ms, which is two missed frames at 60 Hz.
- **Lua-CSharp** allocates less than mini-vm on `ui` (its strings are not .NET strings) and more on tables and closures.
- mini-vm's "all" column here includes F2, which the recommendation rejects; without it, `ui` matches "off".

## M1 allocation budgets

Per-frame allocation targets for these workloads, from the adopted candidates (F1 and F4):

| Workload | Budget | Why |
| --- | ---: | --- |
| particles | ≤ 152 B per new `{x, y}` table | shaped record size |
| ui | ≤ the strings Lua creates | until D-010's interned strings are measured |
| ai | ≤ 2.1 KB per 100 agents | wrapper and closure per respawn only |
| events | ≤ 12.5 KB per 100 closures | closures are distinct by Lua semantics |
| interop through a view | 0 B | measured |
| a host-to-Lua call | 0 B | D-027 |

## Raw data

Frame harness, JIT, 5 repetitions each (`dotnet bench/Flyweights.Benchmarks/bin/Release/net10.0/Flyweights.Benchmarks.dll frames`):

#### particles

| Config | B/frame (min–max) | p50 µs | p99 µs | max µs | gen0/1k | gen1/1k | gen2/1k | pause ms (total) | max pause ms | peak heap MB | checksum |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| off | 200,000 (200,000–200,000) | 248.9 | 560.4 | 969.6 | 23.5 | 0.00 | 0.00 | 12.83 | 0.41 | 7.8 | 207640.00000000582 |
| shapes | 152,000 (152,000–152,000) | 211.7 | 440.9 | 634.4 | 18.0 | 0.00 | 0.00 | 8.05 | 0.38 | 4.0 | 207640.00000000582 |
| strings | 200,000 (200,000–200,000) | 236.7 | 510.2 | 614.4 | 23.5 | 0.00 | 0.00 | 11.78 | 0.32 | 7.9 | 207640.00000000582 |
| pool:objectpool | 200,000 (200,000–200,000) | 211.9 | 441.3 | 698.5 | 23.5 | 0.00 | 0.00 | 10.42 | 0.42 | 7.9 | 207640.00000000582 |
| pool:freelist | 200,000 (200,000–200,000) | 255.1 | 561.5 | 936.3 | 23.5 | 0.00 | 0.00 | 13.08 | 0.44 | 7.9 | 207640.00000000582 |
| all | 152,000 (152,000–152,000) | 236.2 | 472.2 | 744.0 | 18.0 | 0.00 | 0.00 | 8.84 | 0.38 | 4.0 | 207640.00000000582 |

#### ui

| Config | B/frame (min–max) | p50 µs | p99 µs | max µs | gen0/1k | gen1/1k | gen2/1k | pause ms (total) | max pause ms | peak heap MB | checksum |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| off | 53,505 (53,505–53,505) | 71.1 | 153.1 | 292.9 | 6.0 | 0.00 | 0.00 | 0.77 | 0.10 | 6.8 | 9324172 |
| shapes | 53,505 (53,505–53,505) | 75.4 | 146.4 | 231.9 | 6.0 | 0.00 | 0.00 | 0.91 | 0.12 | 6.8 | 9324172 |
| strings | 37,790 (37,790–37,790) | 118.0 | 220.0 | 924.9 | 4.5 | 0.00 | 0.00 | 6.36 | 0.77 | 1.9 | 9324172 |
| pool:objectpool | 53,505 (53,505–53,505) | 80.6 | 156.5 | 318.3 | 6.0 | 0.00 | 0.00 | 0.94 | 0.12 | 6.9 | 9324172 |
| pool:freelist | 53,505 (53,505–53,505) | 73.4 | 146.5 | 251.7 | 6.0 | 0.00 | 0.00 | 0.76 | 0.12 | 6.9 | 9324172 |
| all | 37,790 (37,790–37,790) | 105.9 | 228.5 | 965.2 | 4.5 | 0.00 | 0.00 | 6.07 | 0.81 | 1.9 | 9324172 |

#### ai

| Config | B/frame (min–max) | p50 µs | p99 µs | max µs | gen0/1k | gen1/1k | gen2/1k | pause ms (total) | max pause ms | peak heap MB | checksum |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| off | 13,472 (13,472–13,472) | 34.4 | 56.6 | 432.9 | 1.5 | 0.00 | 0.00 | 1.03 | 0.39 | 3.0 | 24162806.30000003 |
| shapes | 13,472 (13,472–13,472) | 28.4 | 45.2 | 440.0 | 1.5 | 0.00 | 0.00 | 1.07 | 0.40 | 3.0 | 24162806.30000003 |
| strings | 13,472 (13,472–13,472) | 24.8 | 38.1 | 371.3 | 1.5 | 0.00 | 0.00 | 0.92 | 0.33 | 3.1 | 24162806.30000003 |
| pool:objectpool | 2,065 (2,065–2,065) | 21.9 | 41.1 | 239.9 | 0.0 | 0.00 | 0.00 | 0.00 | 0.00 | 4.6 | 24162806.30000003 |
| pool:freelist | 2,065 (2,065–2,065) | 21.1 | 47.0 | 151.0 | 0.0 | 0.00 | 0.00 | 0.00 | 0.00 | 4.6 | 24162806.30000003 |
| all | 2,065 (2,065–2,065) | 21.8 | 52.1 | 171.9 | 0.0 | 0.00 | 0.00 | 0.00 | 0.00 | 4.6 | 24162806.30000003 |

#### events

| Config | B/frame (min–max) | p50 µs | p99 µs | max µs | gen0/1k | gen1/1k | gen2/1k | pause ms (total) | max pause ms | peak heap MB | checksum |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| off | 12,456 (12,456–12,456) | 25.5 | 54.6 | 219.1 | 1.0 | 0.00 | 0.00 | 0.21 | 0.13 | 8.3 | 2806833.333330103 |
| shapes | 12,584 (12,584–12,584) | 25.8 | 57.9 | 174.7 | 1.5 | 0.00 | 0.00 | 0.29 | 0.13 | 0.6 | 2806833.333330103 |
| strings | 12,456 (12,456–12,456) | 25.2 | 57.8 | 177.5 | 1.0 | 0.00 | 0.00 | 0.23 | 0.13 | 8.3 | 2806833.333330103 |
| pool:objectpool | 12,456 (12,456–12,456) | 26.7 | 65.5 | 193.6 | 1.0 | 0.00 | 0.00 | 0.25 | 0.14 | 8.3 | 2806833.333330103 |
| pool:freelist | 12,456 (12,456–12,456) | 30.5 | 52.8 | 208.9 | 1.0 | 0.00 | 0.00 | 0.28 | 0.16 | 8.3 | 2806833.333330103 |
| all | 12,584 (12,584–12,584) | 27.1 | 47.5 | 176.4 | 1.5 | 0.00 | 0.00 | 0.32 | 0.13 | 0.6 | 2806833.333330103 |

#### interop:copy

| Config | B/frame (min–max) | p50 µs | p99 µs | max µs | gen0/1k | gen1/1k | gen2/1k | pause ms (total) | max pause ms | peak heap MB | checksum |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| off | 56,000 (56,000–56,000) | 49.6 | 99.2 | 173.5 | 6.5 | 0.00 | 0.00 | 0.61 | 0.09 | 3.6 | 142847466.66666627 |
| shapes | 33,600 (33,600–33,600) | 38.4 | 71.5 | 174.8 | 4.0 | 0.00 | 0.00 | 0.60 | 0.08 | 0.8 | 142847466.66666627 |
| strings | 56,000 (56,000–56,000) | 40.6 | 82.1 | 198.5 | 6.5 | 0.00 | 0.00 | 0.61 | 0.10 | 3.6 | 142847466.66666627 |
| pool:objectpool | 56,000 (56,000–56,000) | 37.7 | 82.5 | 160.2 | 6.5 | 0.00 | 0.00 | 0.61 | 0.09 | 3.6 | 142847466.66666627 |
| pool:freelist | 56,000 (56,000–56,000) | 37.1 | 84.9 | 176.2 | 6.5 | 0.00 | 0.00 | 0.53 | 0.09 | 3.6 | 142847466.66666627 |
| all | 33,600 (33,600–33,600) | 31.5 | 78.7 | 182.0 | 4.0 | 0.00 | 0.00 | 0.40 | 0.07 | 0.8 | 142847466.66666627 |

#### interop:userdataview

| Config | B/frame (min–max) | p50 µs | p99 µs | max µs | gen0/1k | gen1/1k | gen2/1k | pause ms (total) | max pause ms | peak heap MB | checksum |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| off | 0 (0–0) | 30.8 | 59.7 | 150.4 | 0.0 | 0.00 | 0.00 | 0.00 | 0.00 | 0.4 | 142847466.66666627 |
| shapes | 0 (0–0) | 22.6 | 44.4 | 138.3 | 0.0 | 0.00 | 0.00 | 0.00 | 0.00 | 0.4 | 142847466.66666627 |
| strings | 0 (0–0) | 25.4 | 55.5 | 160.9 | 0.0 | 0.00 | 0.00 | 0.00 | 0.00 | 0.5 | 142847466.66666627 |
| pool:objectpool | 0 (0–0) | 26.1 | 48.4 | 156.6 | 0.0 | 0.00 | 0.00 | 0.00 | 0.00 | 0.4 | 142847466.66666627 |
| pool:freelist | 0 (0–0) | 22.8 | 35.1 | 110.9 | 0.0 | 0.00 | 0.00 | 0.00 | 0.00 | 0.4 | 142847466.66666627 |
| all | 0 (0–0) | 22.9 | 36.3 | 212.3 | 0.0 | 0.00 | 0.00 | 0.00 | 0.00 | 0.5 | 142847466.66666627 |

#### interop:tableview

| Config | B/frame (min–max) | p50 µs | p99 µs | max µs | gen0/1k | gen1/1k | gen2/1k | pause ms (total) | max pause ms | peak heap MB | checksum |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| off | 0 (0–0) | 34.1 | 49.4 | 72.7 | 0.0 | 0.00 | 0.00 | 0.00 | 0.00 | 0.5 | 142847466.66666627 |
| shapes | 0 (0–0) | 31.8 | 57.5 | 83.7 | 0.0 | 0.00 | 0.00 | 0.00 | 0.00 | 0.5 | 142847466.66666627 |
| strings | 0 (0–0) | 31.4 | 51.8 | 144.3 | 0.0 | 0.00 | 0.00 | 0.00 | 0.00 | 0.5 | 142847466.66666627 |
| pool:objectpool | 0 (0–0) | 31.8 | 49.7 | 140.6 | 0.0 | 0.00 | 0.00 | 0.00 | 0.00 | 0.5 | 142847466.66666627 |
| pool:freelist | 0 (0–0) | 34.5 | 55.7 | 71.8 | 0.0 | 0.00 | 0.00 | 0.00 | 0.00 | 0.5 | 142847466.66666627 |
| all | 0 (0–0) | 27.9 | 48.5 | 165.1 | 0.0 | 0.00 | 0.00 | 0.00 | 0.00 | 0.5 | 142847466.66666627 |

