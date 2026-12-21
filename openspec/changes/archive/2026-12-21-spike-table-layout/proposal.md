# Proposal

**Milestone:** M0 (spike). Specs are skipped (`skip_specs: true`); the output is benchmark results and a recommendation for M1.

## Why

Tables are Lua's only data structure. Arrays, records, objects, modules and environments are all tables, and globals are a table lookup. Table speed and allocation behaviour therefore bound most real scripts. They also carry semantics that are easy to get wrong:
- the border rule for `#t`;
- the order `next` traverses in, which must survive assigning to existing fields while traversing;
- treating a float key equal to an integer as that integer;
- rejecting `nil` and NaN keys;
- weak tables (`__mode`).

**The question:** which table layout gives the fastest array, hash and metatable access on .NET 10 while matching Lua 5.1 semantics exactly? And what do metatable-heavy object-oriented patterns cost?

## What Changes

A throwaway spike, added to `spikes/mini-vm/` as a `Tables` project with its own tests and benchmarks.

- **Layouts to compare:**
  - **A.** Array part plus .NET `Dictionary<TValue, TValue>`; the baseline.
  - **B.** Array part plus a Lua-style node array: chained scatter with a free-slot pointer, rehashed on growth as in Lua 5.1's design. Written from the manual's semantics and studied behaviour, not copied code.
  - **C.** Array part plus open addressing (linear or Robin Hood probing) with stored hashes.
- **Metatable fast paths:**
  - caching "this metatable has no `__index`/`__newindex`" in flags, invalidated on write;
  - a string-key lookup cache.
- **Semantics checked against Lua 5.1 behaviour:**
  - `#t` borders;
  - `next` and `pairs` while assigning existing fields;
  - integer-valued float keys;
  - `-0` keys;
  - NaN and `nil` key errors;
  - growing and shrinking between the array and hash parts.
- **Weak tables:** `__mode` `k`, `v` and `kv` on .NET using `DependentHandle` / `ConditionalWeakTable`, with their cost measured.
- **Benchmarks:**
  - array fill and sum;
  - hash insert, lookup and delete with string and number keys;
  - global access;
  - method calls through `__index` chains (class and instance patterns);
  - `pairs`/`ipairs` iteration;
  - a `binary-trees` workload.

  Also on MoonSharp, NLua and Lua-CSharp. BenchmarkDotNet with `MemoryDiagnoser`.
- **`RESULTS-tables.md`** with the numbers, the semantic outcomes and a recommended layout, including what it requires of the value type and interop views.

**Out of scope:**
- `__gc`, and the rest of the standard library's table functions beyond what the benchmarks need (`table.insert`, `table.remove`).
- Concurrency.

**Ordering:** builds on `spike-interpreter-dispatch` (`spikes/mini-vm/`) and its value layout.

## Capabilities

### New Capabilities
None (spike; `skip_specs: true`).

### Modified Capabilities
None.

## Impact

- **New, isolated code:** `spikes/mini-vm/Tables*`, not released.
- **Spike-only dependencies:** reuses the mini-vm's BenchmarkDotNet and competitor packages.
- **Feeds M1:** the table design, the metatable caching strategy, and the weak-table approach. Generated table views (marshalers spike) depend on the table API chosen here.
