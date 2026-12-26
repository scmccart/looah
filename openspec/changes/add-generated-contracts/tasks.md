# Tasks

- [ ] 1. Runtime: `[LuaContract]`, the `LuaContract` base class with calls, reads and writes through metatables, equality (D1–D3, D5), its accounting (D7), and `ContractTests` for a class written by hand
- [ ] 2. Generator: reader and model with LUA013 and a refusal test per case (D6), conversions of marked interfaces
- [ ] 3. Generator: writer, with optional members (D4); a snapshot and a caching test
- [ ] 4. `GeneratedContractTests`: Lua classes, inheritance, optional members, properties, errors, contracts as arguments, results and elements, two engines, memory, and a zero-byte test
- [ ] 5. The NativeAOT harness calls a contract; verify its output matches the JIT's
- [ ] 6. Benchmark a contract's call against `Invoke` and a call written by hand; record in D-095
- [ ] 7. D-095, D-027, `docs/embedding.md` with a tested sample, the engine and enforcement tables
