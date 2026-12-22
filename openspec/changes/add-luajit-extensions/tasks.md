# Tasks

## 1. Recording

- [ ] 1.1 Install LuaJIT 2.1 for recording (none is on the development machine): build a pinned `v2.1` commit with its default options, and write `tools/record-luajit.sh`, which checks the version string, records `tests/conformance/luajit/**/*.lua` into `.luajit` files with that string in their header, and can run the whole corpus to list scripts whose LuaJIT output differs from `.puc` (design D1, open question 1); verify it refuses another build, records a sample script, and the chosen commit is in D-019's entry
- [ ] 1.2 Teach the conformance runner to prefer `.luajit` over `.puc` (D1); verify a test fixture with each kind and a mismatching `.luajit` fails
- [ ] 1.3 Run the existing corpus through the recorder and settle each difference (D1); verify the list of moved or changed scripts and their reasons is in the PR, and the corpus still passes

## 2. Front end

- [ ] 2.1 Add `\x`, `\z` and `\u{}` escapes, bytes 128–255 in names, and the byte-order mark (D3); verify recorded scripts under `luajit/syntax/`, the modified lua-syntax scenarios, the re-recorded syntax-error corpus entries, and both front-end builds
- [ ] 2.2 Accept LuaJIT's hexadecimal floating-point literals (D3), and record open question 2's answer on binary literals; verify `NumberTests` gains the new forms on both builds, and D-048 is updated
- [ ] 2.3 Parse `goto` and labels with 5.2's visibility rules and contextual `goto` (D2); verify recorded `luajit/goto/*.lua` for every rule and message, and `FuzzTests` still pass
- [ ] 2.4 Emit `JMP` with a close level for gotos leaving blocks with captured locals, and implement it in the interpreter's shared `JMP` helper (D2); verify the closing-locals scenario, `DeadSlotTests`, a full-job `ScriptBenchmarks` before and after, and the D-044 update

## 3. Libraries

- [ ] 3.1 Implement `bit` and add it to `Safe` and to `package.preload` (D4); verify recorded `luajit/bit.lua` with boundary values (±2^31, ±2^32, non-integers, NaN, infinities, numeric strings), the allocation test and `ReachabilityTests`
- [ ] 3.2 Add `LuaTable.Clear()` to the Runtime and `table.new`/`table.clear` through `preload` (D4, open question 3); verify `TableTests` for clearing shaped, array and weak tables, and recorded `luajit/table.lua`
- [ ] 3.3 Add `load`'s, `loadstring`'s and `loadfile`'s mode and environment, `xpcall`'s arguments and `assert`'s error objects (D4); verify the modified base-library scenarios and recorded `luajit/base.lua`, and that `xpcall` with arguments allocates nothing when warm
- [ ] 3.4 Add `string.rep`'s separator, `format`'s `%a`, `%A`, `%q` and `%s`, and the `%g` class (D4); verify recorded `luajit/string.lua`, the 256-string round trip and the length cap with a separator
- [ ] 3.5 Add `math.log`'s base, `table.move` and `coroutine.isyieldable` (D4); verify recorded `luajit/math.lua`, `luajit/move.lua` and `luajit/coroutine.lua`, with `isyieldable` at every point where `CoroutineTests` checks a yield
- [ ] 3.6 Add the io and os forms, `package.searchpath` and `loadlib(name, "*")`, and the debug extensions (D4); verify recorded scripts for each against an in-memory file system and module source, and `upvalueid` identity across 1,000 closures

## 4. Proof and closing

- [ ] 4.1 Run every `luajit/` script on every tier and under the NativeAOT harness; verify identical output and no AOT warnings
- [ ] 4.2 Document the dialect in `docs/embedding.md`: which LuaJIT extensions exist, which 5.1 behaviours they change, and what is left out with its reason; record open question 4's answer (the LuaJIT 3.0 backports) in the decision log; verify the samples run as tests
