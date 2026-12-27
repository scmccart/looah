# Tasks

## 1. Runtime

- [ ] 1.1 Put what both back ends know of the IR in the front end: jump targets, entries, the limit of inline sites, and the fingerprint (design D2, D3)
- [ ] 1.2 Make the helpers public in `Looah.CompilerServices` (D4)
- [ ] 1.3 Add `LuaScript`, `LuaScriptSet` and `LuaEngine.Load(LuaScript, …)`, and run generated code in an engine without a compiler (D2, D5)
- [ ] 1.4 Have `require` find the modules of a set after the overrides

## 2. Generator

- [ ] 2.1 Read marked classes and their scripts, with problems for what can't be in a set (D1, D7)
- [ ] 2.2 Lower functions to C# (D3), or only the sources in Debug builds (D6)

## 3. Proof

- [ ] 3.1 Run the conformance corpus and the official suite as a build-time tier
- [ ] 3.2 Test snapshots, caching, problems, overrides, another fingerprint, yields, hooks, mixed calls, allocation, and the stack that the largest functions use
- [ ] 3.3 Run the harness's scripts compiled at build time under NativeAOT, and measure speed, size and build time

## 4. Closing

- [ ] 4.1 Update `embedding.md`, the architecture docs and the decision log; verify `openspec validate add-build-time-lua --strict` passes
