# Proposal

**Milestone:** M0 (spike). Specs are skipped (`skip_specs: true`); the output is benchmark results and a recommendation for M1.

## Why

Every other part of looah sits on the value representation: the interpreter's register file, tables, the calling convention, interop marshalers and IL-compiled code. A wrong choice costs speed everywhere and is expensive to change later. .NET adds a twist: the GC must be able to see every object reference, which rules out classic NaN-boxing of pointers.

**The question:** which layout for a Lua value, and which representation for Lua strings, gives the best mix of speed, allocations and memory on .NET 10, under both the JIT and NativeAOT? And does it leave room for a later Lua 5.4 integer subtype?

## What Changes

A throwaway spike under `spikes/value-representation/`, outside the product build.

- **Value layouts to compare:**
  - **A. 16-byte `{object? Ref; double Num}`.** The type comes from `Ref`: shared sentinel objects mark nil, true, false and number.
  - **B. 24-byte explicit tag** `{byte Tag; double Num; object? Ref}`.
  - **C. 16-byte `{object? Ref; ulong Bits}`** with NaN-boxed scalars in `Bits` and only references in `Ref`.
  - **D. Object references only:** doubles boxed, with caches for small integral values.
- **String representations to compare:**
  - .NET `string` (UTF-16);
  - a custom byte string (`byte[]` with a cached hash and optional interning);
  - a hybrid that keeps both forms lazily.

  Lua strings are 8-bit clean byte sequences: `#s` counts bytes, and `string.byte` and `string.char` work on bytes. So accuracy is part of the comparison, not just speed.
- **Micro-benchmarks** (BenchmarkDotNet with `MemoryDiagnoser`, JIT and NativeAOT where available) for the operations that dominate Lua code:
  - arithmetic and comparison with type checks;
  - copying values within a register array;
  - type dispatch (`switch` on the type);
  - truthiness;
  - storing and loading in arrays;
  - equality and hashing as table keys;
  - string concatenation, hashing and comparison;
  - converting to and from .NET values.
- **GC and memory measurements:** allocation rate and gen0 collections under a synthetic Lua-like workload, and bytes per value in large arrays.
- **5.4 readiness:** for each layout, whether an integer subtype fits without changing its size.
- **`RESULTS.md`** with the numbers and a recommended value layout and string representation, including what they require of tables, the VM and interop.

**Out of scope:**
- A VM, parser or tables beyond the arrays the benchmarks need.
- Unsafe tricks that break the GC's view of object references.
- Final API naming.

**Ordering:** the interpreter-dispatch and table-layout spikes use this spike's winner. The generated-marshalers spike runs on its own stand-in and re-checks any finding that depends on the layout once this one lands.

## Capabilities

### New Capabilities
None (spike; `skip_specs: true`).

### Modified Capabilities
None.

## Impact

- **New, isolated code:** `spikes/value-representation/`, not referenced by product projects and not released.
- **Spike-only dependencies:** BenchmarkDotNet and xUnit v3.
- **Feeds M1:** the value and string representation in `docs/architecture`.
