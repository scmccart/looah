# Tasks

## 1. Scaffolding

- [x] 1.1 Create `spikes/generated-marshalers/Spike.slnx` with the six projects from design D1 (Runtime, Generators on netstandard2.0, Samples referencing the generator as an analyzer, Tests on xUnit v3, Benchmarks on BenchmarkDotNet, AotSmoke with `PublishAot` and warnings as errors); verify `dotnet build spikes/generated-marshalers/Spike.slnx -c Release` succeeds and `dotnet test` runs an empty suite
- [x] 1.2 Add `spikes/generated-marshalers/RESULTS.md` with one empty section per question (table shapes, precise marshalers, Lua-facing objects, `__index` dispatch, generator incrementality, AOT, core requirements) and a machine/runtime header; verify the file exists with those headings

## 2. Stand-in substrate

- [x] 2.1 Implement `LuaValue`, `LuaTable` (1-based array part, hash part, metatable), `LuaUserData` and the span-based `LuaFunction` call convention (design D2) in `Looah.Spike.Runtime`; verify with xUnit tests covering value equality and hashing for table keys, array/hash placement, and length (`StandInTests`)
- [x] 2.2 Add the attributes and interfaces (`[LuaTable]`, `[LuaTableView]`, `[LuaName]`, `[LuaExtra]`, naming policy, `ILuaShape<T>`, `ILuaMarshaler<T>`, `[LuaMarshal]`, `[LuaMarshaler]`, `[LuaEnumAsName]`, `[LuaObject]`, `[LuaMember]`, `[LuaView]`, `[LuaMetamethod]`, `MarshalError`); verify the solution builds and `MarshalError` formats a key path in a unit test

## 3. Hand-written baselines (before any generator code)

- [x] 3.1 Hand-write copy marshalers and a table view for the table-shape samples (class, struct, positional record, `required`/`init`, nested, arrays/lists, string dictionary, enum, nullable, unknown-keys policies); verify round-trip and error-path tests pass (`HandWrittenShapeTests`)
- [x] 3.2 Hand-write the precise-marshaler samples (`long` beyond 2^53, fractional-to-int, `decimal`, `Guid`, `DateTime`, enum by name, vector `{x,y,z}`) applying the default numeric rules from design D4; verify tests for every accept/reject case (`HandWrittenMarshalerTests`)
- [x] 3.3 Hand-write a Lua-facing object (owned type) and a view class (foreign type) with rename, hidden member, computed property, overloaded method and metamethods; verify `__index`/`__newindex`/`__call`/`__tostring`/`__eq`/arithmetic/`__len` tests through the metatable (`HandWrittenObjectTests`)
- [x] 3.4 Implement the reflection-based equivalents of 3.1–3.3 in `Looah.Spike.Reflection` (shared by tests and benchmarks, see D-012); verify they pass the same test cases via a shared test-case source

## 4. Generator: table shapes

- [x] 4.1 Build the incremental generator skeleton (`ForAttributeWithMetadataName`, equatable models, `LUA` diagnostics) and generate copy marshalers for `[LuaTable]` types; verify `GeneratedShapeTests` run the 3.1 cases against generated code and pass
- [x] 4.2 Generate `[LuaTableView]` structs; verify view tests from 3.1 pass against generated views
- [x] 4.3 Add generator tests: snapshot of generated source for a representative shape, diagnostics for an unsupported member, and pipeline steps reporting `Cached`/`Unchanged` after an unrelated edit; verify `GeneratorTests` pass
- [x] 4.4 Add `TableShapeBenchmarks` (copy to and from Lua, view full read, single field, repeated reads; generated vs hand-written vs reflection, `MemoryDiagnoser`); run in Release and record results, the copy-vs-view finding and the naming-policy observation in `RESULTS.md`

## 5. Generator: precise marshalers

- [x] 5.1 Wire `[LuaMarshal]`/`[LuaMarshaler]` marshalers into generated code through constrained static abstract calls, including composition with table shapes (vector inside a shape); verify the 3.2 cases pass against generated code (`GeneratedMarshalerTests`)
- [x] 5.2 Add `MarshalerBenchmarks` comparing static abstract vs instance-interface marshalers vs hand-written vs reflection; run in Release and record results and the confirmed or revised default numeric rules in `RESULTS.md`

## 6. Generator: Lua-facing objects

- [x] 6.1 Generate metatables, `__index`/`__newindex` and method stubs for `[LuaObject]` types with opt-in `[LuaMember]` exposure; verify the 3.3 owned-type tests pass against generated code and an unmarked member is unreachable from Lua (`GeneratedObjectTests`)
- [x] 6.2 Generate the same for `[LuaView(typeof(T))]` classes, including `[LuaMetamethod]` and arity/tag overload selection; verify the 3.3 view tests pass against generated code
- [x] 6.3 Implement the three `__index` dispatch strategies (string `switch`, `FrozenDictionary` slot, interned-key identity slot) behind a generator option; verify all three pass `GeneratedObjectTests`
- [x] 6.4 Add `ObjectBenchmarks` (member get/set, method call, metamethod call, dispatch strategy comparison at 4, 16 and 64 members); run in Release and record results and the string-interning recommendation in `RESULTS.md`

## 7. AOT and conclusions

- [x] 7.1 Make `Looah.Spike.AotSmoke` exercise every generated sample and print a checksum; verify `dotnet publish -c Release -r <rid>` produces no trim/AOT warnings and the native binary's checksum matches `dotnet run -c Release`; record the outcome in `RESULTS.md`
- [x] 7.2 Write the conclusions in `RESULTS.md`: a recommendation per question, which findings depend on the stand-in value layout, and the requirements on the core (value contents, table API, metatable representation, key interning/hashing, calling convention) for M1; verify every section from 1.2 is filled and each claim cites a benchmark or test

## Workflow follow-up

- Land the spike through a PR titled like `test(interop): spike generated marshalers`.
- Archive the change once `RESULTS.md` is reviewed; carry its conclusions into M1's `docs/architecture`.
