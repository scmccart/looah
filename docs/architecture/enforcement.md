# Enforcement

What the build and tests check today, and what relies on review. When a rule gains a check, move it up.

## Checked

| Rule | Check |
| --- | --- |
| Dependency rule; pure-core R2, R4 (packages), R8 | `LayerTests`: each project's references and packages must equal an exact list |
| host-ports R9 | `LayerTests`: no `InternalsVisibleTo` from the runtime to the standard library, and the library's own only to `Looah.StdLib.Tests` |
| pure-core R1 (IO, clock, randomness, environment); host-ports R2, R5 | `src/BannedSymbols.txt`, an error everywhere except `src/Looah.StdLib/Host/` |
| engine R6, R7 | `src/BannedSymbols.DynamicCode.txt`, an error everywhere except `Looah.IlTier`; trim and AOT analyzers (`IsAotCompatible`) |
| types-and-errors R2, for a switch expression with no `_` arm | CS8509 as an error |
| No warnings of any kind in `src/` and `tests/` | `TreatWarningsAsErrors` |
| pure-core R1 (culture, static state), R3 for the IR | `DeterminismTests`: culture-varied and concurrent compilation, readonly statics, IR with no setters |
| pure-core R4 (identical results) | `Looah.Frontend.Tests` runs its tests against both the `net10.0` and `netstandard2.0` builds |
| types-and-errors R3 | `FuzzTests`: 100,000 random, truncated and mutated inputs give a result and verified IR |
| types-and-errors R4, for the front end | `SyntaxErrorCorpusTests`, `LimitTests`, `DiagnosticTests`: messages recorded from PUC-Rio 5.1.5 |
| engine R4 and testing R11, for hostile source | `HostileSourceTests`: long chains and deep nesting on a 256 KB stack |
| engine R5 and testing R5, for values and shared strings | `AllocationTests` in `Looah.Runtime.Tests`: zero bytes for scalar work, cache hits and number text |
| engine R4, R9, for strings | `StringCacheTests`: memory stays bounded after 10 million dropped strings, and a dropped function's constants are released |
| engine R1, testing R1, for tables | `TableTests`: borders and traversal recorded from PUC-Rio 5.1.5, and a random model test, each with shapes on and off |
| engine R5 and testing R5, for tables | `TableTests` and `AllocationTests.Records`: no allocation for reads, writes into presized storage and enumeration; at most 176 bytes per 3-key record |
| engine R4, R9, for tables | `ShapeTests`: per-engine shape limits, layouts no table uses are collected; `WeakTableTests`: weak handles are freed after sweeping and after dropping 100,000 weak tables (a Debug-build test, which CI runs separately) |
| engine R4, for the collector's time over weak tables | `src/BannedSymbols.txt`: no `DependentHandle` or `ConditionalWeakTable`, an error everywhere in `src/` except `src/Looah.StdLib/Host/`; `WeakSweepTests`: a write visits at most 32 slots of a sweep whatever the tables and however often a collection runs, rehashes stay in proportion to writes, and values of dead keys are dropped; `UpvalueIdsTests` for `debug.upvalueid`'s map |
| types-and-errors R4, for number text | `NumberTextTests` in `Looah.Frontend.Tests`: `tostring` and `tonumber` results recorded from PUC-Rio 5.1.5, on both builds |
| engine R1, R2; testing R1, for the interpreter | `FixtureTests`: execution, calls, metatables, an error corpus of 112 snippets and tracebacks, all recorded from PUC-Rio 5.1.5; `MetamethodInstructionTests`: every instruction that allows a metamethod, with one written in Lua and one in .NET |
| engine R3, R4; testing R11, for running scripts | `ContainmentTests` on a 256 KB thread: unbounded recursion, recursion through `__index`, .NET↔Lua nesting, errors in handlers, 100 million results; nothing reachable from globals exposes the engine |
| engine R5 and testing R5, for the interpreter and calls | `EngineTests`: zero bytes for `fib(25)`, 1,000 host→Lua calls and 10,000 Lua→host calls |
| engine R6, for the interpreter | CI's `aot` job: `Looah.AotHarness` published as NativeAOT with warnings as errors; its output (the PUC-Rio fixtures, bench results, containment on 256 KB) must equal the JIT's |
| engine R10 | `DeadSlotTests`: tables left only in a returned, tail-called, unwound or host-called frame's slots are collected; the control case shows a live register keeps them |
| types-and-errors R4–R6, for the runtime | `FixtureTests` (messages), `EngineTests` (any value as an error, host exceptions as inner, internal faults and out-of-memory pass `pcall`) |
| engine R1, R2; testing R1, R2, for the language and the base library | `ConformanceTests`: every script in `tests/conformance` on every tier in `Tier.All`, byte for byte against PUC-Rio 5.1.5's output (`tools/record-conformance.sh`); a script that needs a library not yet written is skipped with that reason. CI's `aot` job runs the same corpus under NativeAOT |
| host-ports R1 | `ReachabilityTests`: everything reachable from the safe set's globals, through tables, metatables, the types' metatables and environments, equals a reviewed list; `LibraryTests`: a new engine has no globals, and file loaders are absent, and `setfenv(0, t)` changes neither the engine's globals nor what the host loads |
| engine R5 and testing R5, for the base library | `AllocationTests` in `Looah.StdLib.Tests`: zero bytes for warm `pcall`, `xpcall`, `select`, `next`, `pairs`, `ipairs`, `rawget`, `unpack`, `tostring` and `assert` |
| engine R3, R4; testing R11; types-and-errors R3, for `load`'s reader function | `LoadReaderTests`: endless, failing, yielding, exiting and nested readers, on a 256 KB thread too, end in a result or an error and leave the engine usable; `PieceTests`: however a source is cut, the result is the whole one's, on both front-end builds, and nothing is read after the first error |
| engine R4, for `newproxy` | `CollectGarbageTests`: dropped proxies and their metatables are collected |
| engine R10, for collections a script asks for | `CollectionTests`: what a script dropped, including what the loop last touched, is collected by a collection it asks for (D-065) |
| engine R3, R5, R10, for coroutines | `CoroutineTests`: yields inside every metamethod and iterator kind change nothing else, yields across .NET fail, nested resumes stop at "C stack overflow", warm resume and yield allocate nothing; `CoroutineMemoryTests`: dropped coroutines are collected, 100,000 suspended ones stay under 2 KB each, one an error ended holds its live frames and nothing above them; `ThreadReuseTests`: a pooled thread is never one code can hold, and carries nothing over (D-069) |
| engine R5 and testing R5, for the string library | `AllocationTests` in `Looah.StdLib.Tests`: zero bytes for warm `byte`, `len`, `sub`, plain `find`, `find` and `match` without captures, and short `format` results |
| engine R3, R4, for the string library | `PatternContainmentTests`: an exponential pattern fails with "pattern too complex", 100,000 backtracking items on a 256 KB thread don't crash, and a nested `gsub` works; `StringLibraryTests`: `rep`, `gsub` and `format` fail at `MaxStringLength` before building their result |
| engine R5 and testing R5, for the table and math libraries | `TableAllocationTests` and `MathAllocationTests` in `Looah.StdLib.Tests`: zero bytes for warm `insert`, `remove`, `getn`, `maxn`, `sort` of numbers and strings and with a Lua comparator, `foreach`, `foreachi`, a short numeric `concat`, and every `math` function, `random` and `randomseed` form |
| engine R3, R9, for the table and math libraries | `SortSafetyTests`: an erroring, inconsistent or table-changing comparator keeps the elements and the engine usable; `TableLibraryTests`: a yield inside a comparator or `foreach` fails at the .NET boundary; `SortDifferentialTests`: the inline path orders 10,000 random arrays as the general one does; `RandomTests`: engines' generators are independent, and save and restore repeat a sequence |
| host-ports R6 | `PathPolicyTests`: absolute, UNC, `\\?\` and drive paths, alternate data streams, device names in every case with and without extensions, trailing dots and spaces, mixed separators and `..` that leaves or stays inside, on Linux and CI's Windows job; `FolderEscapeTests` in a temporary directory: symbolic links (and on Windows junctions) leading out are refused for open, create, remove and rename, links staying inside work |
| host-ports R1, R2, R5, for the io and os libraries | `ReachabilityTests`: each of `Io`, `OsTime`, `OsFiles`, `OsEnvironment` and `OsProcess` adds exactly a reviewed list, file handles' metatable included, only `OsProcess` reaches the process, and a null port is refused; `HostAdapterTests`: nothing outside `Host/` names `LuaFolder`, `SystemEnvironment` or `SystemProcess` but `docs/embedding.md`'s samples |
| host-ports R7, testing R1, for io and os | `ConformanceTests` over `tests/conformance/io` and `os`, recorded from PUC-Rio 5.1.5 in an empty temporary directory under a fixed `TZ`, and run over a memory file system and a fixed clock; `IoLibraryTests` and `OsLibraryTests` for the limits, quotas and failures a script can't record |
| engine R3, for host resources and `os.exit` | `DisposalAndExitTests`: an engine disposes what it owns once, in reverse order, past a failing one; `LuaExitException` passes `pcall`, `xpcall`, nested calls and coroutines; `IoLibraryTests`: a disposed engine closes its files and opens no more |
| engine R5, for frame workloads | `FrameWorkloadTests`: each of the spike's frame scripts stays within its bytes-per-frame budget, and a host-to-Lua call allocates nothing (D-041, D-070) |
| host-ports R1, R2, for package, file loading and debug | `ReachabilityTests`: `Package`, `FileLoading` and `Debug` each add exactly a reviewed list, and the safe set has none of them; `PackageLibraryTests` and `FileLoadingTests`: a path the policy refuses never reaches the port, an override or source failure is a Lua error, module and path strings stop at `MaxStringLength` before they grow, `seeall` refuses a protected metatable |
| testing R1, for debug, package and hooks | `ConformanceTests` over `tests/conformance/debug`, `package` and `files`, recorded from PUC-Rio 5.1.5 with each script's `.files` and `.stdin` fixtures; `FrameApiTests`: levels, locals, upvalues and tracebacks equal what `debug.getinfo` and an error's traceback give; `DebugLibraryTests`: temporaries can't be written, a .NET frame shows its arguments and nothing it pushed, a traceback is refused past the string limit; `ThreadReuseTests`: a `wrap` that makes a traceback still gives its thread back; `PackageLibraryTests`: a module is loaded as a file, skipping a shebang line and refusing binary |
| engine R3, R4, R5, for hooks | `HookTests`: a yield inside a hook fails with the boundary message, hooks count against the nesting limit, a host count hook stops a runaway script and is inherited by coroutines and recycled `wrap` threads, short coroutines share its countdown, it runs at the frame and nesting limits and leaves them as they were, a hook set from `CallThen` or a host metamethod takes effect, a self-re-arming count hook keeps counting, the `xpcall` handler runs hooked, and a thread whose hook is cleared returns to the unhooked loop and allocates nothing; `PackageLibraryTests`: a cached `require` allocates nothing |
| testing R1, R2, for LuaJIT's extensions | `ConformanceTests` over `tests/conformance/luajit`, each script checked against its `.luajit` recorded by `tools/record-luajit.sh` from the pinned LuaJIT 2.1 (D-076), which refuses any other build; `ExpectedOutputTests`: a script with a `.luajit` is checked against it, not its `.puc`, and a wrong or missing header fails; the syntax-error corpus's `.luajit` entries; `GotoTests`, `LexerTests` and `NumberTests` for `goto`, escapes, names and numerals on both front-end builds; `TableMoveTests`: `table.move` equals an element-by-element copy on random, overlapping, infinite and past-2^53 ranges |
| engine R4, R5, for LuaJIT's extensions | `GotoTests`: 300,000 labels or 60,000 gotos in one function resolve in near-linear work; `TableMoveTests`: a range of any size costs work in proportion to the tables' entries, and a dense one allocates nothing; `LuaJitLibraryTests` and `AllocationTests`: every `bit` function and warm `xpcall` with arguments allocate nothing; `TableTests`: `LuaTable.Clear` on shaped, array, hash and weak tables refills without allocating; `CoroutineTests`: `isyieldable` agrees with the yield test at every yield point; `StringLibraryTests`: `rep` with a separator fails at `MaxStringLength` before building |

Suppressing one of these in code needs a comment that names the rule and an entry under "Exceptions in force" in the [README](README.md).

## To add with the code it checks

| Rule | Check | When |
| --- | --- | --- |
| engine R1, R2, R13; testing R1, R2 | the official Lua 5.1 suite; each new tier joins `Tier.All` | M2 for the suite; each tier as it lands |
| engine R4, for memory | memory attack tests (huge tables and strings under a budget) | M2 |
| pure-core R5, R7; testing R6 | generator caching and determinism tests | M3 |

## Review only

engine R8, R9, R11, R12 and R14; pure-core R3 for the syntax tree, and R6; types-and-errors R1, and R7–R9; host-ports R3, R4, R7, R8 and R10; testing R3, R4, R7–R10 and R12.
