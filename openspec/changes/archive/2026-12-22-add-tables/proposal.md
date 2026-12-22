# Proposal

## Why

Tables are Lua's only data structure, and table access dominated the spikes' benchmarks. The spikes chose the array-plus-node layout (D-021), shapes for small records (D-038), a metamethod cache (D-023) and weak tables on `DependentHandle` (D-024), but each was built separately and never combined.

This is the third of the six M1 changes.

## What Changes

- Tables with raw get, set, length and traversal, matching PUC-Rio 5.1.5 on observable behaviour.
- Compact storage for records with a few string keys, with limits per engine so scripts can't grow it without bound.
- A metatable slot with a cache of metamethod lookups, ready for the interpreter.
- Weak keys and values.

**Out of scope:**
- Calling metamethods: `add-interpreter`. This change only stores metatables and finds metamethods.
- The `table` library: M2.
- Inline caches at access sites: M4, with the IL tier's need for them (D-032).

## Capabilities

### New Capabilities
- `lua-tables`: raw table access, length and traversal, from scripts and from a host.
- `weak-tables`: which entries of a weak table disappear, and when.

### Modified Capabilities

None.

## Impact

- Milestone: M1. Depends on `add-values-and-strings`.
- Code: `src/Looah.Runtime/Tables`, `tests/Looah.Runtime.Tests`, `bench/Looah.Benchmarks`.
- Public API: `LuaTable`.
- Decision log: D-021, D-023 and D-038 are rechecked with the new strings, as D-021 asks.
