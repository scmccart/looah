# Proposal

**Milestone:** M0 (spike). Specs are skipped (`skip_specs: true`): a spike changes no product behaviour. Its output is benchmark results and decisions for M1.

## Why

looah's interop is meant to be generated, not reflective. How generated marshalers look has knock-on effects for the core: what a Lua value must hold, what API tables expose, how metatables and member lookup work, and the calling convention. So it has to be settled before the architecture is written (M1), not bolted on in M4.

**The question:** can Roslyn source generators produce marshalers for user types that are as fast as hand-written code? Can they do it without reflection and without allocating more than hand-written code does, and be pleasant to declare? And what does that require of the core?

## What Changes

A throwaway spike under `spikes/generated-marshalers/`. It sits outside the product build and is never packaged. It contains:

- **A minimal Lua value and table stand-in**, just enough to marshal into: a tagged value, a table with array and hash parts, a metatable slot, and a userdata slot. It is not a VM, and it is not a proposal for the real value layout; that layout is its own spike.
- **An incremental source generator** covering three shapes, each compared on the approaches listed:
  1. **Table shapes.** C# classes, structs and records, including positional and `required`/`init` members, that represent Lua tables. Compares two approaches:
     - *copy* marshalers: `ToLua`/`FromLua` field by field;
     - *views*: a generated struct over a Lua table with typed accessors and no copy.

     Covers key naming (attribute vs naming policy), nesting, arrays and lists with 1-based array parts, string-keyed dictionaries, enums, nullables, the unknown-keys policy, and error reporting with a key path.
  2. **Precise value marshalers.** User-written marshaler types that the generator wires in by attribute. Compares static abstract interface members against instance marshalers. Cases: integers beyond 2^53, fractional numbers passed where an integer is expected, `decimal`, `Guid`, `DateTime`, enums as name or number, and a vector type as `{x, y, z}`. It also settles the default numeric conversion rules.
  3. **Lua-facing views.** Classes that define how a .NET object looks to Lua: renamed and hidden members, computed properties, methods, and metamethods (`__index`, `__newindex`, `__call`, `__tostring`, `__eq`, arithmetic, `__len`), compiled into a generated metatable. Compares two approaches: annotating a type you own, and a separate view class for a type you don't own. Also compares ways to dispatch `__index` by member name.
- **xUnit v3 tests**, which check that each shape round-trips correctly and reports errors as specified.
- **BenchmarkDotNet benchmarks** for each shape, comparing three implementations: generated, hand-written (the baseline) and reflection. They measure time and allocations, plus the generator's own incremental-caching behaviour.
- **A NativeAOT smoke app**, published trimmed, to show the generated code gives no trim or AOT warnings and behaves the same as under JIT.
- **`RESULTS.md`**: the numbers, a recommendation per question, and the requirements the winning approach places on the core value, table, metatable and calling convention, for M1.

**Out of scope:**
- A real VM, bytecode or parser. Values are built directly in C#.
- Choosing the real value representation. Covered by the values spike.
- .NET calling Lua functions through typed delegates.
- `Task`/`async` vs coroutines.
- Object lifetime and GC handles.
- Open generics.
- Overload resolution beyond arity and simple type checks.
- The IL tier and the build-time Lua-to-C# compiler.
- Benchmarking competitors end to end. Their designs may be read for comparison; no code is copied.
- A product package or public API.

## Capabilities

### New Capabilities
None. This is a spike (`skip_specs: true`); the interop capability will be specified after M1.

### Modified Capabilities
None.

## Impact

- **New, isolated code:** `spikes/generated-marshalers/` (runtime stand-in, generator, samples, tests, benchmarks, AOT smoke app). It isn't referenced by product projects and isn't released.
- **No product code exists yet**, so nothing else changes.
- **New dependencies, spike only:** `Microsoft.CodeAnalysis.CSharp` (generator), xUnit v3, BenchmarkDotNet.
- **Feeds M1:** the interop contract and the core requirements listed in `RESULTS.md`.
