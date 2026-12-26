# Tasks

- [x] 1. `LuaReading`, the new `ILuaMarshaler<T>`, `MaxConvertedEntries`, marshalers for built-in types, bindings and collections (D1–D4, D6); verify `TableConversionTests` in `Looah.StdLib.Tests`
- [x] 2. Hostile tables: cyclic, exponential, sparse, huge, under a memory limit; verify `MemoryAttacks`-style tests
- [x] 3. Paths in the messages of arguments, assignments and results, and `RegisterMarshaler` (D7); verify the same tests
- [x] 4. The generator composes marshalers for collections; verify a snapshot and `GeneratedObjectTests`
- [x] 5. `[LuaTable]` shapes: members, constructors, defaults, unknown keys, diagnostics (D5); verify `GeneratedTableTests`, snapshots and one case per refusal
- [x] 6. Caching and refresh for shapes; verify `GeneratorTests`
- [x] 7. The NativeAOT harness uses a shape and collections; verify the CI `aot` job's outputs match
- [x] 8. Full-job benchmarks: generated against hand-written, and one binding member before and after; record in D-087
- [x] 9. D-087, D-013, D-030, `docs/embedding.md` with tested samples, the enforcement table
