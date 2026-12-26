# Tasks

- [ ] 1. List and dictionary views, read-only ones, and their marshalers (D1, D3, D4, D6); verify `CollectionViewTests` in `Looah.StdLib.Tests`, with a zero-byte test
- [ ] 2. The budget for what scripts add (D5); verify tests of endless appending, a drained queue and a dropped collection
- [ ] 3. `[LuaCollectionView]`, interface types and the refusals in the generator (D2); verify a snapshot, `GeneratedViewTests` and one case per refusal
- [ ] 4. LUA009 (D7); verify `GeneratorTests`, with a pragma and with caching
- [ ] 5. The NativeAOT harness uses views; verify the CI `aot` job's outputs match
- [ ] 6. Full-job benchmarks: views against tables and a hand-written binding, member dispatch and table copies before and after; record in D-088
- [ ] 7. D-088, D-030, `docs/embedding.md` with tested samples, the enforcement table
