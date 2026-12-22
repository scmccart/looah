# Proposal

## Why

Tables, the interpreter and interop all store and pass Lua values, so the value type and strings must be settled before them. The spikes chose the layout (D-009) and byte strings (D-010) but left one problem open: the spike's intern table was global and never released a string, which an untrusted script could use to exhaust memory.

This is the second of the six M1 changes.

## What Changes

- The public value type: 16 bytes, NaN-boxed, `default` is nil, with a closed set of reference kinds.
- Byte strings with cached hashes, and sharing of repeated short strings within an engine under a fixed memory bound.
- Conversions between numbers and text exactly as Lua 5.1 does them.
- Value and string benchmarks in the product benchmark project.

**Out of scope:**
- Behaviour of tables, functions, threads and userdata: later M1 changes. Only their base types appear here.
- The `string` library: M2.
- Lua 5.4 integers. The layout must leave room for them.
- `__gc` and identity-cached userdata: M3.

## Capabilities

### New Capabilities
- `lua-values`: the kinds of Lua value a host handles, their equality and truth, and conversion between numbers and text.
- `lua-strings`: strings as byte sequences, their comparison, and exchange with .NET strings.

### Modified Capabilities

None.

## Impact

- Milestone: M1. Depends on `add-lua-front-end` for number parsing.
- Code: `src/Looah.Runtime`, new `tests/Looah.Runtime.Tests`, `bench/Looah.Benchmarks`.
- Public API: `LuaValue`, `LuaType`, `LuaString` and the reference base types.
- Decision log: D-009's follow-up gets its measurement, and D-010 its answer on string lifetime.
