# Tasks

## 1. Value type

- [x] 1.1 Create `tests/Looah.Runtime.Tests`, and define `LuaObject`, `LuaType`, the reference base types and `LuaException` with its throw helpers (design D1, D5); verify the solution builds and `LayerTests` pass
- [x] 1.2 Implement `LuaValue` with construction, type checks, conversions, raw equality, hashing and truth; verify `LuaValueTests` covers every scenario of `lua-values` except text, and that the struct is 16 bytes
- [x] 1.3 Benchmark kind-in-bits against type tests on field access and dispatch-like loops with a full job; verify the choice and numbers are recorded in D-009
- [x] 1.4 Assert zero allocation for scalar work; verify `AllocationTests.Scalars`

## 2. Strings

- [x] 2.1 Implement `LuaString`: bytes, hash, ordering, UTF-8 conversion and the length limit (D2, D3, D5); verify `LuaStringTests` covers every `lua-strings` scenario except collection
- [x] 2.2 Implement the per-engine string cache with pinned and recent parts (D2); verify `StringCacheTests` shows sharing, replacement and release of a dropped function's constants, and that `LuaStringTests` also pass with the cache disabled
- [x] 2.3 Verify memory stays bounded after creating and dropping 10 million distinct strings (`StringCacheTests.Dropped_strings_are_collected`)
- [x] 2.4 Benchmark the cache against a weak intern table, and cache sizes from 1,024 to 16,384, with a full job; verify the choice is applied and recorded in D-010

## 3. Numbers and text

- [x] 3.1 Implement `%.14g` formatting (D4); verify `NumberFormatTests` matches fixtures recorded from PUC-Rio 5.1.5 for at least 10,000 values, including every power of ten and halfway cases
- [x] 3.2 Implement string-to-number conversion on `LuaNumber`; verify against recorded PUC-Rio results for the accepted and rejected forms
- [x] 3.3 Document the type in XML comments, note in `engine.md` that `Value` is public as `LuaValue`, and update the enforcement table; verify the docs match the code
