# Tasks

## 1. Shared contracts

- [x] 1.1 Add `ILuaModuleSource`, `LuaPackageOptions` (overrides) and the adapters `LuaModuleSources.FromFileSystem` and `FromDictionary` (design D1, D2); verify `ModuleSourceTests`: each adapter answers hits and misses, and the file-system one passes every path through `LuaPath`
- [x] 1.2 Extend the Runtime's public frame API: `LuaCallLevel`'s source, lines, names and locals, upvalue access on `LuaFunction`, `LuaEngine.Traceback`, and per-thread `SetHook`/`GetHook` (D5, D7); verify `FrameApiTests` against the values `debug.getinfo` gives in PUC-Rio for the same recorded script, and that tracebacks equal the existing error tracebacks

## 2. Runtime: hooks

- [x] 2.1 Build both hook designs: the per-instruction test in one loop, and `Execute<THooks>` with the re-entry on `sethook` (D6); verify `ScriptBenchmarks` with a full job for both against the current loop, decide open question 1, and record the numbers, the AOT binary growth and the decision in a decision-log entry
- [x] 2.2 Implement count, line, call, return and tail-return events in the chosen design, with hooks off inside the hook and errors propagating (D6); verify `HookTests`: event sequences recorded from PUC-Rio for loops, calls, tail calls, errors and coroutines, a yield inside a hook failing with the boundary message, and a hook set and cleared from inside a hook

## 3. Libraries

- [x] 3.1 Implement `package` with the four loaders, `require`'s cache and sentinel, `package.path` templates through the path policy, `loadlib` and `seeall` (D1–D3); verify recorded `tests/conformance/package/require.lua` and `loaders.lua` (recorded by `tools/record-conformance.sh` with the modules beside the script), the override and escaping-template scenarios, and a yielding main chunk
- [x] 3.2 Implement `module` (D3); verify recorded `module.lua` (seeall, nested names such as `a.b.c`, `_PACKAGE`, the name conflict), and a test that `module` passed to a host-loaded function changes only what D3 says
- [x] 3.3 Implement `loadfile` and `dofile` in `LuaLibraries.FileLoading` (D4); verify the modified base-library scenarios and recorded `files/loadfile.lua`, including the stdin form with and without `io`'s input
- [x] 3.4 Implement `debug` (D5): `traceback`, `getinfo`, `getlocal`, `setlocal`, `getupvalue`, `setupvalue`, `getmetatable`, `setmetatable`, `getfenv`, `setfenv`, `getregistry`, `sethook`, `gethook`; verify recorded `tests/conformance/debug/*.lua`, the corpus scripts marked `-- needs: debug` (such as `tailcalls/traceback.lua`), and every debug-library scenario

## 4. Sandbox and proof

- [x] 4.1 Extend `ReachabilityTests` with `Package`, `Debug` and `FileLoading` cases; verify the safe set still lacks all three and each case lists exactly what it adds
- [x] 4.2 Run the new corpus under the NativeAOT harness; verify the same output as the JIT, no AOT warnings, and the recorded binary size
- [x] 4.3 Update D-066 (its revisit answered by D3), add the module order and the loaders to `docs/embedding.md`, a debugging section with hooks, and the enforcement table; verify the samples run as tests
