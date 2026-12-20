# Design

## Context

See proposal.md (Why). Nothing exists yet. The layouts are compared behind a common shape, so every benchmark runs the same logic against each candidate.

## Goals / Non-Goals

**Goals:**
- Rank the value layouts and string representations on speed, allocations and memory, under the JIT and NativeAOT.
- Leave enough evidence that M1 can pick one without re-running everything.

**Non-Goals:**
- An optimised final implementation. Each candidate gets a reasonable effort, the same for all, not heroic tuning.

## Decisions

### D1. Compare candidates through generic specialisation, not interfaces

Each layout implements a static abstract interface `IValueOps<TValue>`. It has members such as `FromNumber`, `TryGetNumber`, `IsTruthy`, `TypeOf`, `Equals` and `Hash`. Benchmarks are generic methods constrained on it, and the JIT and NativeAOT specialise those for value types. So each candidate runs as if hand-written, with no virtual dispatch to skew the comparison.

*Alternative:* copy the benchmark code once per layout. Rejected because copies drift; generic specialisation keeps the logic identical.

### D2. The layouts in detail

- **A** (16 bytes): `Ref` holds the string, table, function or userdata, or a sentinel (`Nil`, `True`, `False`, `Number`). `Num` holds the double. Checking the type is one reference comparison. Integers for 5.4 would need another sentinel.
- **B** (24 bytes with padding): the type is the byte. It's the simplest to read, but it costs more memory and bandwidth when copying.
- **C** (16 bytes): scalars are NaN-boxed in `Bits`, so integers, booleans and nil fit without sentinels. `Ref` is non-null only for objects. A type check reads `Bits`.
- **D** (8 bytes): every value is an object. Numbers box; a cache covers integral values from -128 to 1023. It's the most compact and the slowest; measuring it records how much worse.

A and C may also use `[StructLayout(LayoutKind.Auto)]` vs `Sequential`; the spike records whether that matters.

### D3. Strings: speed and accuracy together

- **`string`:** free interop, but `#s` and byte functions need encoding work, and non-UTF-8 bytes have to survive a round trip (Latin-1 mapping).
- **Byte string:** a `LuaString` class over `byte[]` with a cached hash. Interning is an option: compare benchmarks with and without it.
- **Hybrid:** bytes are the source of truth; the .NET `string` is created lazily for interop.

Accuracy tests: round-trip all 256 byte values, `#` on non-ASCII text, and embedded `\0`. Any representation that fails these can't be used for the real implementation, however fast it is.

### D4. Benchmarks, measurement and AOT

- **Measurement:** every benchmark uses `MemoryDiagnoser`, runs on .NET 10 with the JIT, and adds a NativeAOT job if BenchmarkDotNet supports one for .NET 10. If not, a console harness published with NativeAOT times the same loops.
- **Synthetic workload:** an array-of-values register file with a mixed op stream (60% arithmetic, 20% table-key hashing, 20% string ops), reporting allocations and gen0 counts.
- **No unsafe tricks:** nothing uses `Unsafe.As` between references and integers, so the GC always sees every object reference. All candidates must be AOT- and trim-safe by construction (no reflection).

### D5. Effect on tiers and interop

The chosen layout is the currency of every back end and every marshaler:
- IL-compiled code has to load and store it cheaply (a struct of two fields can stay in registers).
- Marshalers convert it.

`RESULTS.md` records, for the winner, how a type check, a number load and a reference load look in IL, as input for the tiering spike.

## Risks / Trade-offs

- **[Micro-benchmarks mislead]** → The synthetic workload is the deciding benchmark; the micro-benchmarks explain why.
- **[JIT and NativeAOT disagree]** → Both are reported. NativeAOT results carry more weight for mobile and console hosts, JIT results for desktop hosts.
- **[Struct copies in benchmarks get optimised away]** → Use BenchmarkDotNet's `Consumer`, or return checksums.

## Migration Plan

None. The code stays under `spikes/` until M1 writes the decision into `docs/architecture`, then it's removed.

## Open Questions

None. Every option that changes the work is listed above.
