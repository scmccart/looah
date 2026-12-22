# Proposal

## Why

Mods are rarely one file: they `require` their own modules and shared ones, and older Lua code still uses `module`. Hosts need to serve those modules from wherever their content lives (an archive, a mod folder, build-time compiled code) without giving scripts the file system. Debugging tools, profilers and the official suite's `db.lua` need `debug`, which is also the one library that can see into everything, so it must stay opt-in and cost nothing when it is off.

This is the fourth of the six M2 changes.

## What Changes

- The `package` library of §5.3: `require`, `module`, `package.loaded`, `loaders`, `preload`, `path`, `cpath`, `config`, `loadlib` and `seeall`, with 5.1's four loaders in 5.1's order.
- A module-source port (`ILuaModuleSource`) through which the Lua loader finds module text, with the lookup order of host-ports R10 and D-036: host overrides, then (from M4) build-time compiled modules, then the host's source. No file system unless the host passes one.
- `loadfile` and `dofile`, on the file port of `add-host-libraries`, which completes the base functions of §5.1.
- The `debug` library of §5.9, opt-in: `traceback`, `getinfo`, `getlocal`, `setlocal`, `getupvalue`, `setupvalue`, `getmetatable`, `setmetatable`, `getfenv`, `setfenv`, `getregistry`, `sethook` and `gethook`, with count, line, call and return hooks.
- Hooks with no cost while none is set, by running a second instantiation of the interpreter loop only on threads with a hook (design D6).

**Out of scope:**
- `debug.debug`, which reads commands from a console: absent. A host with a console can write it in a few lines.
- Native modules: `package.loadlib` and the two C loaders exist, as 5.1 has them, but always fail (`dynamic libraries not enabled`, as a PUC-Rio built without `dlopen`).
- Precompiled code. looah has no bytecode format and loads none (D-062): not through `require`, `loadfile`, `dofile` or any loader. A file that starts with byte 1B fails like it does in `load`.
- LuaJIT's `package.searchpath`, `load`'s mode and environment, and the `debug` extensions (`upvalueid`, `upvaluejoin`, `getinfo`'s `u` fields, `getlocal` on a function and negative indexes): `add-luajit-extensions`.
- Build-time compiled modules, which M4 adds at the place in the order reserved here.

## Capabilities

### New Capabilities
- `package-library`: `require`, `module`, the loaders and the module-source port.
- `debug-library`: the `debug` functions and hooks.

### Modified Capabilities
- `base-library`: `loadfile` and `dofile` exist once the host grants files, instead of never.
- `library-opt-in`: `debug` and `package` are opened by name and are not in the safe set.

## Impact

- Milestone: M2. Depends on `add-host-libraries` (the file port and its path policy, used by `loadfile`, `dofile` and the file-backed module source).
- Code: `src/Looah.StdLib` (`PackageLibrary`, `DebugLibrary`, `FileLoadingLibrary`, `LuaModuleSources`), `src/Looah.Runtime` (public frame inspection, hooks and the hooked loop), tests, `tests/conformance/package/**` and `debug/**`, `bench/Looah.Benchmarks`.
- Public API: `LuaLibraries.Package(…)`, `LuaLibraries.Debug`, `LuaLibraries.FileLoading(…)`; `ILuaModuleSource`; `LuaCallLevel` grows source, line and local-variable access; `LuaEngine.SetHook`/`GetHook` on a thread.
- Hot path: the interpreter loop is instantiated twice. engine R14 applies: before-and-after benchmarks, and an update to D-063's numbers if they move.
- Decision log: D-066's revisit ("M2 adds a module system") is answered here (design D3).
- The suite's `db.lua`, `attrib.lua` and the `-- needs: debug` scripts in the corpus start running.
