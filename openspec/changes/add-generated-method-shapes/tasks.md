# Tasks

- [x] 1. Runtime: `GivenCount`, `TryArgument`, `Rest`, `LuaSpanArgument` and `NoOverload` for generated code, `LuaIncludeAttribute.Parameters` (D1, D3, D6), with tests of the limits
- [x] 2. Reader: kinds of parameter, defaults, the class that declares a method, all overloads of an included one (D4, D7)
- [x] 3. Resolver: groups, their order, ambiguity (D1, D2); one refusal test per failure case
- [x] 4. Writer: overloads, results, spans (D3, D5, D6); a snapshot and a caching test
- [x] 5. `GeneratedMethodTests`: scripts against each shape, errors, memory, and zero-byte tests
- [x] 6. The NativeAOT harness uses an overload, a span and `out`; verify its output matches the JIT's
- [x] 7. Benchmark overloads, spans and `out` against stubs by hand, and single methods before and after; record in D-091
- [x] 8. D-091, D-029, `docs/embedding.md` with a tested sample, the enforcement table
