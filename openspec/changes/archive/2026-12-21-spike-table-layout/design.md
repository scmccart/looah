# Design

## Context

See proposal.md (Why). The mini VM from `spike-interpreter-dispatch` supplies the value type, an interpreter and benchmark plumbing. This spike adds table layouts behind one shape and swaps them into the interpreter.

## Goals / Non-Goals

**Goals:**
- Rank the layouts on micro and workload benchmarks, with exact 5.1 semantics as a must-pass gate.
- Decide the metatable fast path and the weak-table mechanism.

**Non-Goals:**
- Tuning beyond a reasonable effort applied equally to each candidate.

## Decisions

### D1. Layouts behind a static abstract interface

`ITableOps<TTable>` (get, set, length, next, the raw variants, metatable access) is implemented by each layout. The interpreter and benchmarks are generic over it, as in the values spike, so each runs specialised.

### D2. Semantics are the gate

`TableSemanticsTests` run against every layout:
- `#t` returns a valid border for arrays with holes. Compare it with PUC-Rio 5.1 results recorded once from the reference interpreter for a fixed set of cases.
- `next` completes a traversal that assigns to existing keys, and errors on an invalid key.
- `t[1.0]` and `t[1]` are the same slot.
- `-0` keys normalise.
- Assigning with a `nil` or NaN key raises the expected error.
- Moving between array and hash parts keeps every value.

A layout that fails these is out, whatever its speed.

### D3. Metatable fast paths

- Each table carries a flags byte caching the absence of `__index`, `__newindex` and the other metamethods. Writing a string key that starts with `__` clears the cache, mirroring Lua's approach in spirit.
- Benchmarks: OOP method calls through one- and two-level `__index` chains, with and without the cache.
- A string-key inline cache (key reference → slot), tried only if the values spike chose interned strings.

### D4. Weak tables

- **`__mode = "k"` and `"kv"`:** `ConditionalWeakTable<object, …>`-style ephemerons, or a custom store built on `DependentHandle`, so the GC handles cycles through keys.
- **`__mode = "v"`:** `WeakReference<object>` slots, cleared lazily.
- Measure lookup and insert costs, and GC behaviour (the collection clears an entry after its key becomes unreachable).

The whole Lua heap is managed, so the .NET GC collects reference cycles between Lua and .NET objects without any special handling. This spike confirms that with a test, as input for the interop type-coverage spike.

### D5. AOT and allocations

- Everything is ordinary managed code with no dynamic code. The mini VM's AOT harness gets the table workloads.
- Steady-state `get`/`set` on existing keys must not allocate. Growth allocates, which is amortised and recorded.

## Risks / Trade-offs

- **[Comparing against PUC-Rio needs a reference interpreter]** → Record its outputs once, as test fixtures, with a script that regenerates them. Lua isn't needed at test time.
- **[Weak tables depend on the GC's timing]** → Tests force a collection and wait for pending finalizers.

## Migration Plan

None. Removed with `spikes/mini-vm/` after M1.

## Open Questions

None.
