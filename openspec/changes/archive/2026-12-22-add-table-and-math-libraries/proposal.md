# Proposal

## Why

`table.insert`, `table.concat`, `table.sort` and the `math` functions are in nearly every script, in the benchmarks (M1's report had to give looah a hand-made `math` table), and throughout the official suite. Games also need `math.random` to repeat exactly for replays and lockstep play, which PUC-Rio's `rand()` doesn't promise, and which the engine must give without reading the clock.

This is the second of the six M2 changes.

## What Changes

- The `table` library of Lua 5.1 §5.5: `concat`, `insert`, `maxn`, `remove` and `sort`, plus what PUC-Rio 5.1.5 compiles in by default: `foreach`, `foreachi`, `getn` (the length operator's border, as `LUA_COMPAT_GETN` is off) and `setn` (always raises "'setn' is obsolete"). Checked against `lua5.1` 5.1.5.
- `table.sort` with PUC-Rio's quicksort, so that ties and inconsistent comparators give the same order and errors as the reference.
- The `math` library of §5.6, every function and `huge` and `pi`, plus `math.mod` (`LUA_COMPAT_MOD`, on by default in 5.1.5).
- `math.random` and `math.randomseed` on a pseudo-random generator that belongs to the engine, seeded deterministically by default and seedable by the host through `LuaEngineOptions` (host-ports R8). No clock is read.
- `table` and `math` join `LuaLibraries.Safe`.

**Out of scope:**
- LuaJIT's `table.new`, `table.clear` and `table.move`, and `math.log`'s base argument: `add-luajit-extensions`.
- 5.2's `table.pack`, `table.unpack` and `__len` for tables: they are `LUAJIT_ENABLE_LUA52COMPAT` features, out of scope for looah.
- A `table.sort` whose comparator can yield (design D3).
- Platform-independent floating point for transcendental functions (`sin`, `exp`, …). See open question 3.

## Capabilities

### New Capabilities
- `table-library`: the `table` functions and their 5.1.5 compatibility names.
- `math-library`: the `math` functions and the engine's random-number generator.

### Modified Capabilities

None.

## Impact

- Milestone: M2. Depends on `add-string-library`: `table.concat` shares its buffer and number formatting, and the recorded scripts print with `string.format`.
- Recording `math.random`'s sequences needs LuaJIT 2.1 (design D5), whose recorder is the first task of `add-luajit-extensions`. If this change lands first, that task moves here.
- Code: `src/Looah.StdLib` (`TableLibrary`, `MathLibrary`), `src/Looah.Runtime` (`LuaRandom`, the seed option), tests, `tests/conformance/table/**` and `math/**`, `bench/Looah.Benchmarks` (the hand-made `math` table goes).
- Public API: `LuaLibraries.Table`, `LuaLibraries.Math`, `LuaEngineOptions.RandomSeed`, `LuaEngine.Random` (a `LuaRandom` with seeding and state for save games).
- The reachability list for the safe set grows by both tables.
