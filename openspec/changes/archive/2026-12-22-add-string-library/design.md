# Design

## Context

`Looah.StdLib` has the base and coroutine libraries, built on the runtime's public API (host-ports R9). Strings are immutable byte sequences, shared through the engine's bounded cache up to 40 bytes (D-010, D-039), with a length cap (`MaxStringLength`, 256 MB by default) that raises "string length overflow". The engine already has per-type metatables (`LuaEngine.SetTypeMetatable`). Numbers print as C's `%.14g` through the front end's `LuaNumber.Format` (D-049).

Layers: StdLib only, unless D5's measurement asks for a runtime addition. Rules: host-ports R1 and R9; engine R3, R4, R5 and R9; testing R1, R5, R9 and R11. Builds on D-010, D-026 (continuations), D-049, D-059 (function names in messages), D-063 (the cost of the string cache) and D-066 (the `load` cap, whose message pattern this follows).

Tiers: none are touched. The library is .NET code that every tier calls the same way. A method call on a string (`s:upper()`) is the interpreter's existing `SELF` through the string type's metatable, so the IL and build-time tiers inherit it through the shared indexing helper (engine R2).

## Goals / Non-Goals

**Goals:**
- PUC-Rio 5.1.5's results and messages for every function and every pattern item, recorded (testing R1).
- No single call that a script makes can exhaust memory, overflow the .NET stack, or run for minutes.
- No allocation beyond the result strings for `byte`, `len`, `sub`, plain `find`, and `find`/`match` without captures on a warm engine.

**Non-Goals:**
- Compiling patterns ahead of matching. See open question 1.
- Unicode awareness. Lua 5.1 strings are bytes; `upper` changes only ASCII letters.

## Decisions

### D1. One byte-level matcher, with an explicit backtracking stack
The matcher works on `ReadOnlySpan<byte>` for both subject and pattern, and is written once for `find`, `match`, `gmatch` and `gsub`. Where PUC-Rio's `match` recurses (for `?`, `*`, `-`, captures and `%b` continuations), looah pushes a backtrack entry onto a stack in an engine-owned buffer instead. The buffer grows by doubling to a cap, and passing the cap raises "pattern too complex".
- **Why:** PUC-Rio 5.1.5 recurses in C once per pattern item that can backtrack, with no limit, so `string.find(s, ("a?"):rep(100000))` overflows its C stack. In .NET that would end the process (engine R4). An explicit stack needs no `TryEnsureSufficientExecutionStack` per item and fails as a Lua error.
- **Alternative:** recurse like PUC-Rio with a depth counter of 200, as Lua 5.2 added (`MAXCCALLS`). That rejects patterns 5.1 accepts, and the .NET frames per level differ between JIT tiers (D-067's lesson).
- **Captures:** at most 32 (`LUA_MAXCAPTURES`), with "too many captures" beyond, as in PUC-Rio.

### D2. A budget of matching steps per call
Each call of `find`, `match`, `gsub`, and each step of a `gmatch` iterator, counts its matching steps: one per pattern item tried at one subject position. Past `LuaEngineOptions.MaxPatternSteps` the call raises "pattern too complex". The default is set by the calibration in open question 2, at a level no honest pattern reaches (provisionally 100 million, about a third of a second).
- **Why:** a pattern such as `("a?"):rep(30) .. ("a"):rep(30)` on 30 `a`s backtracks exponentially. PUC-Rio runs it for minutes (checked: `("a?"):rep(5000)` against 5,000 bytes doesn't finish in 10 s). The interpreter never regains control during one library call, so neither a host's watchdog nor a later debug count hook could stop it.
- **Alternatives:** no budget, leaving the host to kill the engine (it can't: the call holds the host's thread); a time limit (needs the clock, host-ports R2, and isn't deterministic, which breaks replays); counting only backtrack entries (cheaper, but a pattern that rescans without pushing, such as many `.-` items, escapes it).
- **The message** is Lua 5.2's for its depth limit. PUC-Rio 5.1 has no such error, so no recorded script expects one.

### D3. Results are checked against the string limit before they are built
- `rep` computes `#s * n` in `long` and raises "string length overflow" (the lua-strings wording) before allocating when it passes `MaxStringLength`.
- `gsub` and `format` append into an engine-owned scratch buffer and raise the same error the moment the buffer would pass the limit.
- `char` with many arguments and `reverse`, `upper` and `lower` are bounded by their input, which already fits.
- **Divergence:** PUC-Rio grows the buffer until `malloc` fails ("not enough memory"), and `rep` with a count that passes `int` wraps (`("x"):rep(2^31)` is `""`, checked). The wrap is kept, since it comes from `luaL_checkint`'s conversion, which `CheckInt` already mirrors. A recorded script that builds a string past the limit says so in its header and doesn't run.

### D4. The scratch buffer belongs to the library instance of one engine
`LuaLibraries.String.Install(engine)` creates a per-engine state object (scratch bytes, the backtrack stack, the capture array) that the installed functions capture. Nothing is static (engine R9). The buffers shrink back to 4 KB after a call that grew them past 1 MB, so one large `gsub` doesn't pin memory for the engine's life.
- **Re-entry:** `gsub` with a function or table replacement calls Lua, which may call `gsub` again. The state object therefore works as a stack of frames: each call takes the part of the buffers above the caller's, and returns it. This avoids allocating per call and stays correct when calls nest.
- **Alternative:** `ArrayPool<byte>.Shared`. It's process-wide, so one engine's large request stays in the pool for others, and renting per call costs more than a field read.

### D5. Making the result string
Results go through `LuaEngine.CreateString(ReadOnlySpan<byte>)`: up to 40 bytes they come from the cache and allocate nothing on a hit; longer ones are one copy out of the scratch buffer. `sub` returns the receiver itself when it asks for the whole string.
- **Measure first:** if `gsub` or `rep` on long results shows the copy (open question 3), add a public `LuaEngine.CreateString(int length, SpanAction)`-style operation that writes straight into the new string. That would be a runtime API addition for hosts too (host-ports R9), recorded as a decision.

### D6. Calls back into Lua from `gsub`
A function replacement is called through `LuaCallContext.Call`, a nested call that counts against `MaxNesting` (engine R3). A yield inside it fails with "attempt to yield across a .NET call boundary", as PUC-Rio and LuaJIT refuse it too.
- **Alternative:** drive `gsub` with `CallThen` continuations so that the replacement may yield. That needs the matcher's whole state in frame slots between matches. Possible later; no known script depends on it.
- **Errors** from the replacement propagate unchanged. A replacement value that isn't a string, a number, false or nil raises "invalid replacement value (a table)", as in PUC-Rio.

### D7. `format` is written for C's `printf` semantics, without C
Each conversion is parsed as PUC-Rio's `scanformat` does: flags from `-+ #0` (repeated flags past 5 characters are "invalid format (repeated flags)"), width and precision of at most two digits each ("invalid format (width or precision too long)").
- `%d`, `%i`: truncates toward zero as the C cast does; `%o`, `%u`, `%x`, `%X` cast through `long` to unsigned, as PUC-Rio on x86-64 (`("%x"):format(-1)` is `ffffffffffffffff`, checked). A number beyond `long` gives what the x86-64 conversion gives (`0x8000000000000000`), recorded.
- `%e`, `%E`, `%f`, `%g`, `%G`: exact decimal conversion with round-half-even on the binary value, as glibc does. .NET's `"E"` and `"F"` formats are exact since .NET Core 3.0; `%g`'s choice between styles and its trailing-zero removal are written here. `inf` and `nan` print as glibc does, except that every NaN is `nan` (D-049).
- `%c`; `%s`, where a plain `%s` of a string of 100 bytes or more is copied whole, and any other `%s` stops at the first zero byte, because PUC-Rio hands it to C's `sprintf` (checked: `#("%s"):format("a\0b")` is 1, and 102 for a 102-byte string); `%q` with 5.1's escaping (`"`, `\`, newline, `\r` and `\000`); `%%`.
- Anything else is "invalid option '%a' to 'format'", PUC-Rio's wording.
- **Where:** StdLib. `tostring`'s `%.14g` stays in the front end (D-049); `format("%.14g", x)` is tested to agree with it.
- **Alternative:** call the C runtime's `snprintf` through P/Invoke. That's a native dependency per platform, and the results vary between C libraries (MSVC's `%g` differs from glibc's).

### D8. Character classes are ASCII, as in the C locale
`%a`, `%c`, `%d`, `%l`, `%p`, `%s`, `%u`, `%w`, `%x` and `%z` use fixed 256-entry tables built once (immutable static data, allowed by engine R9). Bytes 128–255 belong to no class except their complements, and `upper` and `lower` leave them unchanged (checked: `string.upper("àbc")` is `àBC` in UTF-8).

### D9. The string metatable
`Install` sets the engine's string type metatable to a new table whose `__index` is the `string` table it just installed. A script can reach and change it with `getmetatable("")`, which affects only its engine (library-opt-in, "Libraries are separate per engine"). Opening the library twice replaces both.

### D10. Failures
- Lua errors, with PUC-Rio's text: bad arguments (`bad argument #1 to 'rep' (number expected, got table)`), malformed patterns ("malformed pattern (ends with '%')", "malformed pattern (missing ']')", "missing '[' after '%f' in pattern", "unbalanced pattern", "invalid capture index", "invalid pattern capture", "unfinished capture"), `format` errors, `gsub`'s replacement errors.
- Containment errors: "string length overflow" (D3) and "pattern too complex" (D1, D2). Both are ordinary Lua errors that `pcall` catches, after which the engine works normally.
- Host misuse: a non-positive `MaxPatternSteps` is rejected by `LuaEngineOptions` validation with `ArgumentOutOfRangeException`.
- No diagnostics: nothing here is compiled.

### D11. NativeAOT, trimming and allocation
No reflection or generics over unknown types; the functions are static lambdas with the per-engine state passed through one captured object created at install. Steady state allocates only result strings longer than 40 bytes, a cache miss for shorter ones, and the iterator closure and state `gmatch` creates per call (which PUC-Rio allocates too). `AllocationTests` assert zero bytes for the calls named in the goals.

## Risks / Trade-offs

- [A budget rejects an honest, very expensive pattern] → The default is set well above what the official suite's `pm.lua` and the benchmark corpus need (open question 2), the host can raise it, and the error names the cause.
- [The explicit stack is slower than C-style recursion for simple patterns] → The common items (single characters and classes, `*` and `+` over a single item) run in a loop with no backtrack entry, as PUC-Rio's `max_expand` does; only `?`, `-` and captures push. Benchmarked against the competitors.
- [`format`'s floating-point output differs from glibc in a corner] → A property test compares `%e`, `%f` and `%g` at every precision from 0 to 99 for a fixed corpus of boundary values, ties, powers and thousands of generated doubles against outputs recorded from PUC-Rio 5.1.5 on glibc (as built: 12,810 values, checked by digest; D-071).
- [Method calls on strings go through a metatable lookup on each call] → The cached metamethod lookup (D-023) applies to the string metatable; `ScriptBenchmarks.strings` measures `s:sub()` against `string.sub(s)`.

## Open Questions

1. **Compile patterns or interpret their text?** PUC-Rio interprets the pattern text on every step. A compiled form (cached per engine, keyed by the pattern string, with a bounded size) could make `gmatch` and `gsub` loops faster. Benchmark the interpreted matcher first; compile only if `strings`-style workloads are more than 1.5× slower than NLua.
2. **The default for `MaxPatternSteps`.** Count the steps of every pattern in the official suite, the conformance corpus and the benchmarks, and the worst honest case found in published Lua code (log parsers, template engines); set the default at 100× the largest, rounded. Record the numbers in the decision log.
3. **Does the copy out of the scratch buffer show?** Measure `gsub` and `rep` producing 1 KB, 64 KB and 1 MB results. If the copy is over 20% of the time, design the direct-write API of D5.
