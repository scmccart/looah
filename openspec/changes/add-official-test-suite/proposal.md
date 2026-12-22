# Proposal

## Why

"Most accurate" means passing the official Lua 5.1 test suite, on every tier, with every line that can't pass named and explained. M2's goal is exactly that. Two containment questions are also still open from M1: a script can exhaust memory with huge tables and strings, since only single strings are capped, and it can flood a table's hash chains because string hashes are deterministic (D-055). Both must be answered before untrusted mods can run with the full standard library.

This is the last of the six M2 changes, and it closes the milestone.

## What Changes

- The official Lua 5.1 test suite, `lua5.1-tests.tar.gz` from https://www.lua.org/tests/, vendored unmodified under `tests/lua5.1-tests/` with Lua's licence and the archive's SHA-256 (testing R3).
- A runner that runs each suite file on every tier in `Tier.All`, under the JIT and NativeAOT, with a skip list in which each entry names the file, the lines or the whole file, and the reason.
- Fixes for what fails, in the libraries and the runtime, each with a reference-recorded script (testing R1).
- A memory budget per engine, so that huge tables, strings, coroutines and library buffers end in a catchable "not enough memory" error instead of exhausting the host (engine R4), with attack tests (testing R11).
- The hash-flooding spike that D-055 deferred to before M2 completes containment, its answer in the decision log, and the defence it chooses.
- Whether `gcinfo` and `newproxy` join the base library, as add-base-library left for the suite to decide.
- The milestone's close: `docs/benchmarks/m2.md` against MoonSharp, NLua and Lua-CSharp, and the NativeAOT harness running the suite.

**Out of scope:**
- The suite's internal tests (`api.lua`, `code.lua`, `checktable.lua`'s helpers) that need a PUC-Rio debug build with `ltests.c`: they test PUC-Rio's C API and opcodes, not the language. Skipped as whole files with that reason.
- `main.lua`, which runs the stand-alone `lua` executable through `os.execute`: looah has no stand-alone interpreter in M2.
- The suite's "complete" mode, which needs its C libraries in `libs/`: native modules are out of scope.
- `__gc` on userdata (D-031) and `string.dump`: M3 and never, respectively; their lines are skipped with those reasons.
- LuaJIT's own test suite: run where it applies with M2's extensions, as follow-up once its licence and layout are reviewed (design, open question 3).

## Capabilities

### New Capabilities
- `official-test-suite`: how the official suite is vendored, run, skipped and kept honest.

### Modified Capabilities
- `script-containment`: adds the engine memory budget and bounded hash-chain work.

## Impact

- Milestone: M2, closing it. Depends on all five other M2 changes: the suite uses every library.
- Code: `tests/lua5.1-tests/` (data), `tests/Looah.Conformance.Tests` (the suite runner and skip list), `src/Looah.Runtime` (the memory budget, the hash-flooding defence), fixes across `src/`, `spikes/hash-flooding/` (throwaway), `bench/Looah.Benchmarks`, `bench/Looah.AotHarness`.
- Public API: `LuaEngineOptions.MaxMemory` (or the shape the budget spike picks); possibly a hash option, per the spike.
- Decision log: D-055 is answered; new entries for the memory budget and the suite's skips by category.
- Docs: `docs/benchmarks/m2.md`; enforcement.md's M2 rows move to "Checked"; CLAUDE.md's direction marks M2 done.
