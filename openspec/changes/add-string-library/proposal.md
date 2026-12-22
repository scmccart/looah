# Proposal

## Why

Almost every real script formats, searches or splits text, and most of the official Lua 5.1 suite calls `string` functions, so nothing else in M2 can be tested properly without them. Patterns are also the easiest way for an untrusted script to burn CPU or memory inside a single call that the interpreter never sees, so the library has to contain them from the start.

This is the first of the six M2 changes.

## What Changes

- The `string` table of Lua 5.1 §5.4: `byte`, `char`, `find`, `format`, `gmatch`, `gsub`, `len`, `lower`, `match`, `rep`, `reverse`, `sub` and `upper`, plus `gfind`, which PUC-Rio 5.1.5 compiles in by default (`LUA_COMPAT_GFIND`).
- Patterns as §5.4.1 describes them, with PUC-Rio 5.1.5's results, captures and error messages, including `%f` and `%b`.
- A string metatable whose `__index` is the engine's `string` table, so `s:upper()` and `("x"):rep(3)` work (§5.4).
- Limits for untrusted scripts: every result is checked against `MaxStringLength` before it is built, and a match has a budget of backtracking steps and a depth that does not use the .NET stack.
- `string` joins `LuaLibraries.Safe`.
- Allocation tests and benchmarks for the common calls, against MoonSharp, NLua and Lua-CSharp.

**Out of scope:**
- `string.dump`. looah has no precompiled format and refuses to load one (D-062), so the function is absent in every configuration. If M4's build-time tier ever gives looah a format of its own, a design decides then.
- LuaJIT's changes to `string.format` (`%a`, `%q` that reads back, `%s` with `__tostring`), `string.rep`'s separator and the `%g` class: `add-luajit-extensions`.
- Locales. Character classes and case mapping are the C locale's, as in a PUC-Rio that never calls `setlocale`.
- A string builder or rope for `..` (D-063's revisit): this change only reuses buffers inside the library.

## Capabilities

### New Capabilities
- `string-library`: the `string` functions, patterns, the string metatable, and the limits on what one call may build or search.

### Modified Capabilities
- `script-containment`: adds the requirement that a single library call can't run without bound or build past the string limit.

## Impact

- Milestone: M2. Depends on M1 (`add-base-library` for the library pattern, `add-coroutines-and-host-calls` for `LuaCallContext.Call`, which `gsub` uses for function replacements).
- Code: `src/Looah.StdLib` (`StringLibrary`, the pattern matcher, the formatter), `tests/Looah.StdLib.Tests`, `tests/conformance/string/**`, `bench/Looah.Benchmarks`.
- Public API: `LuaLibraries.String`; `LuaEngineOptions.MaxPatternSteps`. Possibly a public way for a library to build a string in a scratch buffer without a copy (design D5), if `CreateString(ReadOnlySpan<byte>)` proves too slow.
- The reachability list for the safe set grows by the `string` table and the string metatable.
- Later M2 changes depend on this one: `table.concat`, `os.date`, `io.read("*n")` and the official suite all use its formatting or matching.
