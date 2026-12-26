# Tasks

- [ ] 1. Runtime: `ClassObject`, `DefineStaticMethod` and `DefineStaticProperty`, type arguments, the attributes (D1, D2, D6), with tests of a binding written by hand
- [ ] 2. Reader and resolver: static members, constructors, sides of a binding class (D2, D3, D4); a refusal test per failure case
- [ ] 3. Generic methods: closed overloads, constraints, type arguments in the order and in messages (D6)
- [ ] 4. Writer: the static side; a snapshot and a caching test
- [ ] 5. `[LuaEnum]`: reader, writer, LUA011 (D5), a snapshot and a caching test
- [ ] 6. `GeneratedClassTests`: scripts against each kind of member, errors, containment, memory, and zero-byte tests
- [ ] 7. The NativeAOT harness uses a class object, an enum and a generic method; verify its output matches the JIT's
- [ ] 8. Benchmark static calls, constructors and generic calls, and what existed before and after; record in D-092
- [ ] 9. D-092, D-029, D-030, `docs/embedding.md` with a tested sample, the engine and enforcement tables
