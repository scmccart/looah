# Tasks

- [x] 1. `CreateUserdata`, internal `LuaUserdata` constructor, and the standard library moved to it; verify the build and the existing suites
- [x] 2. `LuaObjectBinding<T>`, `ILuaBinding<TSelf>`, `Binding<TBinding>()` and the direct accessor in `LuaOps` (D1, D2, D4, D6); verify `ObjectBindingTests`
- [x] 3. `IdentityMap` (D3); verify `ObjectBindingTests` for identity and `IdentityMapTests` for dead entries
- [x] 4. `LuaCallContext.Argument<T>` (D5); verify `ObjectBindingTests`
- [x] 5. Containment: zero-byte tests in `AllocationTests`, hoarding and churn in `MemoryAttackTests`, `DroppedEngineTests` with bindings; verify they pass
- [x] 6. A bound object in the NativeAOT harness; verify the CI `aot` job's outputs match
- [x] 7. Full-job `MemberDispatchBenchmarks` and `IdentityBenchmarks`, and `ScriptBenchmarks` before and after for the index path (engine R14); record in D-085
- [x] 8. D-085, D-016, D-031, `docs/embedding.md` with tested samples, and the enforcement table; verify `EmbeddingSampleTests`
