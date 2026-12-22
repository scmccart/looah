# Tasks

## 1. Shared contracts

- [x] 1.1 Add `LuaEngineOptions.MaxPatternSteps` with validation, `LuaLibraries.String`, and the per-engine library state (design D2, D4); verify `LibraryTests` shows the string library installs, a second engine gets its own `string` table, and a non-positive budget throws `ArgumentOutOfRangeException`
- [x] 1.2 Set the string type metatable on install (D9); verify `("x"):rep(3)` once `rep` exists, a script's change to it stays in its engine, and the reachability list is updated and reviewed

## 2. Simple functions

- [x] 2.1 Implement `byte`, `char`, `len`, `lower`, `upper`, `reverse`, `sub` and `rep`, with the length check (D3, D8); verify recorded scripts in `tests/conformance/string/basic.lua` for positions, negative and out-of-range arguments and argument errors, and `rep("x", 1e10)` failing at once

## 3. Patterns

- [x] 3.1 Write the matcher with its explicit backtrack stack, captures and every pattern item (D1); verify `PatternTests` with recorded results for each item of §5.4.1, and the error corpus `tests/conformance/string/pattern-errors.lua`
- [x] 3.2 Add the step budget and the stack cap (D2); verify `PatternContainmentTests`: the exponential pattern fails with "pattern too complex", 100,000 `a?` items on a 256 KB thread fail or match without crashing, and a raised budget lets a large honest pattern finish
- [x] 3.3 Implement `find`, `match`, `gmatch` and `gfind` (including plain `find` and `init` handling); verify recorded scripts `find.lua` and `gmatch.lua`, with the literal `^` in `gmatch`
- [x] 3.4 Implement `gsub` with string, table and function replacements and the result cap (D3, D6); verify recorded `gsub.lua`, nested `gsub` inside a replacement function, a yield inside one failing with the boundary message, and the growing-substitution scenario

## 4. Format

- [x] 4.1 Implement `format`'s parser and the integer, character, string and `%q` conversions (D7); verify recorded `format.lua`, including every error message
- [x] 4.2 Implement `%e`, `%f` and `%g` with exact conversion (D7); verify `FormatPropertyTests` against outputs recorded from PUC-Rio 5.1.5 for a fixed corpus of 12,810 doubles at precisions 0–99, about 2.9 million conversions checked by digest (D-071), and agreement with `tostring` for `%.14g`

## 5. Containment, allocation and speed

- [x] 5.1 Count steps for the official suite's `pm.lua` and `strings.lua` (vendored early as test data if `add-official-test-suite` hasn't landed), the corpus and the benchmarks, and set the default budget (open question 2); verify the numbers and the chosen default are in a new decision-log entry
- [x] 5.2 Write `AllocationTests` for the calls in the spec's allocation requirement; verify zero bytes on a warm engine
- [ ] 5.3 Add string workloads to `ScriptBenchmarks` (`gsub` over a 64 KB text, a `gmatch` tokenizer, `format` of numbers, method calls against `string.sub`); verify a full-job result against MoonSharp, NLua and Lua-CSharp, recorded in the decision-log entry, and settle open questions 1 and 3 from it
- [ ] 5.4 Move `string` into `LuaLibraries.Safe`, update `docs/embedding.md` and the enforcement table (allocation and containment rows); verify `ReachabilityTests`, the conformance runner no longer skips scripts that only needed `string`, and the NativeAOT harness prints the same as the JIT
