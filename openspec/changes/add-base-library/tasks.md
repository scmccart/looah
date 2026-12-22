# Tasks

## 1. Shared contracts

- [x] 1.1 Add `LuaLibrary`, `Open`, `ILuaOutput` and the options to the Runtime (design D1, D4), and create `tests/Looah.StdLib.Tests`; verify `LibraryTests` shows a new engine has no globals and a host-written library installs
- [x] 1.2 Add "call, then continue" to `LuaCallContext`, plain and protected (D2); verify `ContinuationTests` nests 10,000 protected calls without .NET recursion and allocates nothing

## 2. Conformance runner

- [x] 2.1 Create `tests/Looah.Conformance.Tests` with the tier list and byte comparison, copy in the spike's conformance, tables, metatables and tail-call scripts with their recorded output, and add the recording scripts to `tools/` (D6); verify the runner fails for a changed fixture and lists a skipped script with its reason

## 3. Functions

- [x] 3.1 Implement `assert`, `type`, `tostring`, `tonumber`, `print`, `select`, `rawequal`, `rawget`, `rawset`, `next`, `pairs`, `ipairs` and `unpack`; verify a recorded script per function, including argument errors
- [x] 3.2 Implement `error`, `pcall`, `xpcall`, `getmetatable` and `setmetatable`; verify recorded scripts for levels, handlers, non-string errors and protected metatables
- [x] 3.3 Implement `load`, `loadstring`, `getfenv` and `setfenv` (D3); verify recorded scripts, and that binary chunks are refused (`getfenv`/`setfenv` opt-in, and `load`/`print` capped: D-066)
- [x] 3.4 Implement `collectgarbage` and its option (D5); verify the weak-entry scenario and that `AllowCollect = false` runs no collection

## 4. Sandbox and proof

- [x] 4.1 Write the reachability test: walk everything a script can reach from the safe set and compare with a reviewed list; verify it fails when a function is added
- [x] 4.2 Run the whole corpus under the JIT, and under NativeAOT through the harness; verify every script matches
- [ ] 4.3 Benchmark `pcall_ok` and `pcall_error` against the spike and the competitors; verify the 20% gate and record the results
- [x] 4.4 Update `docs/embedding.md`, the illustrative names in `host-ports.md`, and the enforcement table; verify samples run as tests
