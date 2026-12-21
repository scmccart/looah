# Tasks

## 1. Scaffolding

- [x] 1.1 Create `spikes/value-representation/Spike.slnx` with `Values` (net10.0), `Values.Tests` (xUnit v3), `Values.Benchmarks` (BenchmarkDotNet) and `Values.AotHarness` (`PublishAot`, warnings as errors); verify `dotnet build -c Release` and an empty `dotnet test` succeed
- [x] 1.2 Add `RESULTS.md` with sections for layouts, strings, synthetic workload, GC/memory, 5.4 readiness, AOT, and recommendation, plus a machine/runtime header; verify the headings exist

## 2. Value layouts

- [x] 2.1 Define `IValueOps<TValue>` and implement layouts A–D (design D2); verify `ValueLayoutTests` (one shared test source run against every layout) cover nil/boolean/number/reference round-trips, truthiness, type tags, equality and hashing
- [x] 2.2 Add micro-benchmarks for arithmetic with type checks, register copies, type dispatch, truthiness, array store/load and key hashing, generic over the layouts; run in Release and record results in `RESULTS.md`
- [x] 2.3 Record per layout how an integer subtype would fit (size change or not) and add a test showing A and C can represent a 64-bit integer tag alongside doubles; record in `RESULTS.md`

## 3. Strings

- [x] 3.1 Implement the `string`, byte-string (with and without interning) and hybrid representations (design D3); verify `LuaStringTests` for all 256 byte values round-tripping, `#` on non-ASCII text and embedded `\0`
- [x] 3.2 Add string benchmarks (concat, hash, compare, use as table key, conversion to/from .NET `string`); run in Release and record results and the accuracy outcome in `RESULTS.md`

## 4. Workload, GC and AOT

- [x] 4.1 Implement the synthetic register-file workload (design D4) over each layout and string representation; verify it produces identical checksums across candidates in a test, then benchmark and record allocations and gen0 counts in `RESULTS.md`
- [x] 4.2 Run the micro-benchmarks and workload under NativeAOT (BenchmarkDotNet job or `Values.AotHarness`); verify `dotnet publish` has no trim/AOT warnings and record AOT vs JIT results in `RESULTS.md`
- [x] 4.3 Write the recommendation in `RESULTS.md`: chosen layout and string representation, the IL shape of type check/number load/reference load (design D5), and requirements on tables, VM and interop; verify every claim cites a benchmark or test

## Workflow follow-up

- Land through a PR titled like `test(runtime): spike value representation` (not `perf`, which release-please would release).
- Archive once `RESULTS.md` is reviewed; carry the decision into M1's `docs/architecture`.
