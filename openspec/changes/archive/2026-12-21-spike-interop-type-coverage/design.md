# Design

## Context

See proposal.md (Why). The generated-marshalers spike provides the generator, the attributes, the stand-in values and tables, and the method-stub shape (a span call convention). This spike widens what those stubs and marshalers handle.

## Goals / Non-Goals

**Goals:**
- A coverage matrix, so M1 knows which shapes are supported, how, and which get diagnostics.
- An identity and lifetime model that behaves predictably for hosts.

**Non-Goals:**
- Exhaustive edge cases for each shape: one representative sample each, plus the known traps.

## Decisions

### D1. Overload resolution at generation time

**How the generator ranks overloads:**
- For each Lua-visible method name, it groups overloads by arity, including the ranges that optional parameters and `params` produce.
- Within an arity, it orders the candidates by how specific each parameter type is, for each Lua type:
  - for a number: `int` < `long` < `float` < `double` < `object`;
  - for a string: `string` before `char`;
  - for a table: a table shape, then a collection, then `LuaTable`.

**What it emits:**
- a `switch` on argument count;
- inside it, type checks on the arguments' tags, in that order;
- an error message listing the candidates when nothing matches.

Two overloads that can't be told apart get diagnostic `LUA1xx` at build time.

*Alternative:* resolve overloads at runtime by scoring candidates, as reflective binders do. Rejected because it's slower, allocates, and doesn't report ambiguity.

### D2. Generics through explicit closure

Generic types used in signatures are already closed at compile time. For a generic method called from Lua, the host lists the instantiations it allows (for example `[LuaGeneric(typeof(int)), LuaGeneric(typeof(string))]`). The generator then emits one stub per instantiation, plus a selector chosen by a type-argument value from Lua (the class table of the type). Anything not listed gets a diagnostic.

This keeps NativeAOT's whole-program view intact, with no `MakeGenericMethod`.

### D3. Collections: copy vs view

- **Copy:** a table, built by the marshalers from the earlier spike.
- **View:** a userdata wrapping the collection, with a generated metatable:
  - `__index` for integer keys (shifted to 1-based) and member names;
  - `__newindex`, `__len`;
  - an `iter` method returning a stateless iterator function usable in a generic `for`.

  Where LuaJIT's 5.2 compatibility is enabled, the view also gets `__pairs` and `__ipairs`.
- **Choosing:** the default per collection type, and attribute overrides, are measured and recommended.

### D4. Spans, ref/out, params, optionals

- **`Span<T>` parameters:**
  - rent a buffer from `ArrayPool<T>.Shared`, fill it from the table, call, copy it back for `Span<T>` (not for `ReadOnlySpan<T>`), and return the buffer;
  - zero allocations in the steady state, which a benchmark asserts.
- **`ref`/`out`:** the stub declares locals, passes them by ref, and pushes their final values after the normal return value.
- **`params`:** the remaining Lua arguments are marshalled into a pooled array for the call.
- **Optional parameters:** missing arguments get the compile-time default constant the generator reads from metadata.

### D5. Identity cache and `__gc`

**Identity:**
- `ConditionalWeakTable<object, LuaUserData>` maps each .NET object to its userdata. The cache is weak on the .NET object and keeps the userdata alive only while that object lives.
- Benchmarks compare it against creating a new userdata on every crossing. Identity can be opted out per type, for value-like objects.

**`__gc`:**
- A userdata with a `__gc` metamethod registers a finalizer stub. The stub only puts the userdata on a queue; the host's thread runs `__gc` when it pumps that queue, never on the finalizer thread.
- This matches 5.1's semantics closely enough: `__gc` runs after the object is unreachable, at an unspecified time, in some order.

**Cycles:** a test builds a Lua table ↔ .NET object cycle, drops both, and checks that both are collected.

### D6. AOT and allocations

- **AOT:** every shape is emitted by the generator with types known at compile time. The generated-marshalers AOT smoke app is extended with each sample, and must publish with no warnings.
- **Allocations:** overload dispatch and identity lookups allocate nothing. Copied collections allocate their table. Views allocate their userdata once (cached by identity). Span and params calls are pooled.

## Risks / Trade-offs

- **[The overload ranking surprises users]** → Document the order in `RESULTS-coverage.md`, and let users override it with an attribute that pins a preferred overload.
- **[The identity cache costs on every crossing]** → Make it opt-out per type, and record its cost.
- **[`__gc` timing is nondeterministic]** → Tests force a collection, wait for pending finalizers, pump the queue, then assert.

## Migration Plan

None. Removed with `spikes/generated-marshalers/` after M1.

## Open Questions

None.
