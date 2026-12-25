# Tasks

- [ ] 1. Attributes, `ILuaMarshaler<T>`, `ILuaObject` and base bindings in `Looah.Runtime` (D1, D3, D4, D5); verify new `ObjectBindingTests` for extension and the zero-byte tests
- [ ] 2. `tests/Looah.Generators.Tests` with a compile-and-run harness; verify it runs in CI and `LayerTests` lists it
- [ ] 3. Naming (D2) and the equatable models and resolution step (D5, D6); verify `NamingTests` and `ResolutionTests` on models
- [ ] 4. `[LuaObject]`: properties, methods, metamethods, inheritance; verify snapshots and `GeneratedObjectTests`, which run scripts against the output
- [ ] 5. `[LuaBinding]`, `[LuaInclude]`, `[LuaProperty]`, marshalers; verify the same tests
- [ ] 6. Diagnostics, each with a location; verify `DiagnosticTests`, one case per ID
- [ ] 7. Caching, refresh, determinism and host settings; verify `IncrementalTests` and `OutputTests`
- [ ] 8. The NativeAOT harness uses a generated binding; verify the CI `aot` job's outputs match
- [ ] 9. Full-job benchmarks: generated against hand-written, and member access against MoonSharp, NLua and Lua-CSharp; record in D-086
- [ ] 10. D-086, D-014, `docs/embedding.md` with tested samples, the enforcement table; verify `EmbeddingSampleTests`
