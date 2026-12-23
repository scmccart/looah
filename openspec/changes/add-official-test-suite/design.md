# Design

## Context

`ConformanceTests` runs the `.lua` corpus on every tier in `Tier.All` (only the interpreter until M4) and compares bytes with recorded output; a script needing a missing library is skipped by its `-- needs:` line. The official suite works differently: each file asserts its own expectations and prints progress, and `all.lua` drives them with `dofile`. The page that distributes it says to run it as `lua -e"_U=true" all.lua`, where `_U` skips tests that "are not fully portable and that consume too much memory", and that all files are under Lua's licence.

Containment so far: call depth, nesting, stack slots and string length are capped (`LuaEngineOptions`), and every M2 library bounds a single call. Nothing bounds the total memory an engine's objects hold. String hashes use a fixed seed for deterministic traversal (values-and-strings D3), which lets a script craft colliding keys (D-055).

Layers: test code and data for the suite; Runtime for the memory budget and the hash defence; any layer for fixes. Rules: testing R1–R4, R8 and R11; engine R2, R4, R5, R9 and R14; enforcement.md's M2 rows. Builds on D-019, D-021, D-031, D-041, D-055, D-060, D-061, D-065 and D-070.

Tiers: the runner takes `Tier.All`, so M4's tiers join by being added there. The memory budget and the hash defence live in the runtime's shared table and string code, which every tier calls.

## Goals / Non-Goals

**Goals:**
- Every suite file that tests the language or the standard library runs, on every tier, and every line that can't pass is in the skip list with a reason from a fixed set of categories.
- No script, with every library open, can end the process by allocating.

**Non-Goals:**
- Matching PUC-Rio's memory accounting (`collectgarbage("count")` stays the managed heap, D-065).

## Decisions

### D1. Vendored as received
The archive's files go under `tests/lua5.1-tests/` byte for byte, with `LICENSE` holding Lua's MIT licence text from https://www.lua.org/license.html and a `README.md` giving the source URL, the date, and the SHA-256 `49e4ca6561f82ea605908c5041ab5fad66ed9930fa0686675bd51b02767f18ad`. A test checks every file's hash against a manifest, so an edit fails the build (testing R3).

### D2. The runner
`OfficialSuiteTests` runs each file of `all.lua`'s list as its own test, per tier, in a new engine:
- **Globals:** `_U = true`, as the distributors recommend, and the other globals `all.lua` sets up before its `dofile` calls, reproduced by the runner (not by editing `all.lua`).
- **Libraries:** the safe set, `Environments`, `Debug`, `Package` with a module source over the suite's directory, `FileLoading` and `Io` over a fresh temporary copy of the suite's directory (`LuaFolder`), and every `os` piece with a fake clock and a process port that refuses commands. The run is hermetic (testing R7).
- **Pass:** the file runs to its end without an uncaught error. Its printed output is kept as a test artefact, not compared, because the files print progress and timings.
- **Process:** each file runs on a thread with a 16 MB stack and the default limits, except where the skip list names a limit change with its reason.

### D3. The skip list
`tests/Looah.Conformance.Tests/official-skips.txt`, one entry per line: the file, a line range or `*`, a SHA-256 of those lines' text, a category, and a sentence of reason. The runner blanks the listed lines in memory before compiling, after checking their hash, so a changed or misaligned entry fails instead of silently skipping something else. An entry must cover whole statements; if blanking makes the file fail to compile, the test fails and says so.
- **Categories:** `internal` (needs PUC-Rio's `T`/`testC`), `standalone` (needs the `lua` executable), `bytecode` (`string.dump` or binary chunks, D-062), `gc` (`__gc` on userdata, D-031, or collector behaviour .NET doesn't have, D-065), `luajit` (LuaJIT 2.1 default behaviour differs, add-luajit-extensions D1), `limit` (a containment limit deliberately lower than PUC-Rio's), `platform` (depends on C library or OS behaviour looah defines differently, such as `os.clock` or line endings). Anything else is a bug to fix, not a skip.
- **Alternatives:** whole-file skips only (loses most of `gc.lua`, `db.lua` and `strings.lua` for a few lines each); editing copies of the files (forbidden by testing R3).

### D4. `gcinfo` and `newproxy`
Both are undocumented in the 5.1 manual but present in 5.1.5's base library. Decided when the suite runs: if `gc.lua` or another file uses them outside lines that are skipped anyway, add them. `gcinfo()` would return `collectgarbage("count")` truncated to an integer; `newproxy(…)` would create an empty userdata, with a metatable when asked, which can't run `__gc` until M3 (such lines are `gc` skips). Neither reaches anything outside the engine, so both would join `Base` and the reachability list.

### D5. A memory budget per engine
`LuaEngineOptions.MaxMemory` (bytes; the default is open question 1) bounds what an engine's scripts can make it hold. Every path that grows storage a script controls charges the engine's counter before it allocates: table array and node resizes, strings longer than the cache's 40 bytes, thread stacks and frame arrays, coroutine creation, closures and upvalue arrays, and library buffers (`gsub`, `format`, `concat`, `io` reads). Past the budget the allocation is refused with a Lua error, `not enough memory`, PUC-Rio's message, which `pcall` catches; the engine stays usable.
- **The open part is releasing:** .NET frees objects without telling the engine. The spike of task 4.1 compares three ways and picks one:
  1. **Charge only, reset by the host:** the counter is an allocation budget per period (`engine.ResetAllocationBudget()` each game frame or tick). Cheap and deterministic; a slow leak over many periods isn't caught, but what an engine holds is owned by it and dropped with it (engine R4's "owned by its engine").
  2. **Charge and recount after a collection:** large objects (above a size, such as 4 KB) are tracked through dependent handles, and after a collection the counter becomes small-object charges plus the live large objects. Accurate for big allocations; bookkeeping per large object.
  3. **Per-object caps only:** `MaxTableEntries` beside `MaxStringLength`. Simple, but many medium tables still exhaust memory.
- **Chosen by the spike (D-080): a fourth way.** When the charges run out, trace what the engine's scripts can reach, start again from that size, and refuse only if the allocation still doesn't fit. Way 1 failed every honest program that allocates more than its budget in total. The default is 256 MB. Objects gain a mark word, and closures grow by 8 bytes.
- **Provisional choice, not kept:** 1 with the caps of 3 as a backstop, because it is deterministic (replays fail at the same instruction), costs one subtraction and compare per charged allocation, and needs no tracking. The spike measures the cost on `ScriptBenchmarks` and the frame workloads (engine R14) and how each option behaves on the attack tests.
- **Alternatives rejected outright:** catching `OutOfMemoryException` (it isn't reliably catchable and may have already hurt the host, D-061 lets it pass); `GC.GetTotalMemory` checks (process-wide, so one engine's budget would depend on others and on the host).

### D6. Attack tests
`MemoryAttackTests` (testing R11), each on a fresh engine with a 64 MB budget, asserting a catchable error, a usable engine afterwards, and a process heap that returns below a bound after the engine is dropped:
- doubling a string by concatenation, `string.rep`, `gsub` expansion, `table.concat` of one large string, `string.format("%99d")` in a loop into a table;
- an array of 10^9 elements, a hash table of 10^8 keys, 10^7 small tables, deep nesting of tables;
- 10^6 coroutines, each with a grown stack; closures in a loop holding upvalues;
- `io` reads of a large file into strings, through an in-memory file system;
- the same attacks inside `pcall`, inside coroutines and inside metamethods.

### D7. The hash-flooding spike
`spikes/hash-flooding/`, throwaway, with its own solution:
- **Question:** what bounds the work a script can cause with string keys crafted to collide, while keeping traversal order deterministic for replays?
- **Approaches:** (a) per-table fallback: when an insert or lookup walks a chain longer than a threshold no honest table reaches (measured on real workloads), rehash that table's strings with a seed from the engine's generator, so order stays deterministic for a given seed and changes only for an attacked table; (b) a seed the host sets through `LuaEngineOptions`, used for all string hashes (deterministic for a given seed, but a known seed is attackable); (c) a stronger keyed hash (SipHash-1-3) with a host seed; (d) a chain-length cap with an error.
- **Benchmark that decides:** `TableBenchmarks` string-key workloads and `ScriptBenchmarks` for honest cost, against the time for 10^5 crafted keys to be inserted and looked up (the attack), with D-003's full job. The answer goes in D-055's entry (updated, with the evidence), and the chosen defence is implemented in the runtime with an attack test.

### D8. Fixing what fails
Each failure is either a bug, fixed with a script recorded from PUC-Rio 5.1.5 (or LuaJIT 2.1 for its extensions) added to `tests/conformance`, or a skip in a category of D3. A fix that changes a decision updates its decision-log entry.

### D9. Closing the milestone
- `docs/benchmarks/m2.md`, as `m1.md` did: `ScriptBenchmarks` with the M2 workloads (strings, tables, math, `require`, `sort`, `gsub`, `format`), full job, on the JIT and under NativeAOT (D-007's harness), against MoonSharp, NLua and Lua-CSharp, naming every script where looah is slower and why. It also gives the suite's results: files run, lines skipped per category, per tier.
- The NativeAOT harness runs the conformance corpus and the official suite, and CI's `aot` job checks its output equals the JIT's.

### D10. Failures
- **Lua errors:** `not enough memory` (D5), and the hash defence's error if the spike picks (d).
- **Host misuse:** a `MaxMemory` below a minimum (enough for an empty engine and the safe set) throws `ArgumentOutOfRangeException`.
- **Test failures:** a skip entry whose hash doesn't match, or a vendored file whose hash changed, fails with a message naming the file.

### D11. NativeAOT, trimming and allocation
The budget adds no allocation; its charge is an integer field on the engine. The suite runs under NativeAOT through the harness, which must compile the runner without xUnit, as `Conformance.cs` already does. The frame-workload budgets (D-070) and every allocation test are rerun with the budget on.

## Risks / Trade-offs

- [Charging every closure and table creation slows the hot path] → The charge is a subtraction and a branch on an engine field. Measured; if a workload moves by more than noise, charge closures in batches (per 64) instead.
- [The budget fails an honest script that allocates a lot per frame] → The host sets the budget and the period; the default is generous (open question 1) and documented with the frame workloads' numbers.
- [The skip list grows into a way to hide bugs] → Categories are closed, each entry has a hash and a reason, and the report in `m2.md` lists counts per category, which review watches.
- [The suite's `_U` mode skips memory-heavy tests that would exercise containment] → `MemoryAttackTests` covers those attacks directly.

## Open Questions

1. **The default `MaxMemory`.** Unlimited keeps M1's behaviour for trusted hosts; a finite default protects hosts that never read the docs. Proposed: 1 GB by default, decided after the spike with the frame workloads' and the suite's peak usage.
2. **The hash-flooding answer**, from D7's spike.
3. **LuaJIT's test suite.** Its tests live in a separate repository (`LuaJIT-test-cleanup`) with its own licence and many FFI tests. Which parts run without the FFI, and can they be vendored under testing R3? Review before adding; not needed to close M2.
