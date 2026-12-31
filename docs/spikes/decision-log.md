# Spike decision log

Decisions from the M0 spikes (`openspec/changes/archive/*-spike-*`) that shape the results or the product as a user sees it. Each entry: what was decided, the alternatives, the evidence, and when to revisit. Results files (`spikes/*/RESULTS*.md`) hold the full numbers. The code of the spikes that the product has replaced is in git history: `generated-marshalers` at 9bf284a, and `mini-vm` at bbe3113.

Numbers are kept from the original log, so gaps are expected. Process and tooling entries (D-001, D-002, D-004, D-005, D-006, D-012) were removed; D-015 was folded into D-029, D-020 into D-037 and D-022 into D-021. The full log is in git history.

## How the results were measured

These change how far the numbers in the results files can be trusted.

### D-003 Benchmark depth
- **Decided:** BenchmarkDotNet `ShortRun` for exploratory comparisons; default (full) jobs only for the benchmarks that decide a recommendation. Machine and runtime recorded in each results file.
- **Alternatives:** full runs everywhere (hours of CPU on the maintainer's machine).
- **Evidence:** maintainer chose the default.
- **Revisit if:** a deciding result is within noise of the runner-up; then rerun it with a full job.

### D-007 AOT measured with a Stopwatch harness, JIT with BenchmarkDotNet
- **Decided:** `Values.AotHarness` (a `PublishAot` console app: 5 warm-ups, median of 31 runs, allocation and gen0 counts, combined checksum) runs the same workloads published as NativeAOT; JIT figures come from BenchmarkDotNet.
- **Alternatives:** BenchmarkDotNet's NativeAOT toolchain (rebuilds per benchmark, slow, and fragile on Windows without vswhere on PATH).
- **Evidence:** NativeAOT medians land within a few percent of BenchmarkDotNet's tier-1 JIT figures (`RESULTS.md`, AOT). The harness's own JIT run doesn't reach tier-1 and is not used.
- **Revisit if:** a later spike needs AOT error bars; then use BenchmarkDotNet's NativeAOT job for that one benchmark.

### D-008 String representations benchmarked apart from layouts
- **Decided:** layouts are compared with .NET strings as the reference payload; string representations are compared on their own (`StringOps<TStr>`).
- **Alternatives:** a full cross product (4 × 5 combinations, mostly redundant: the layout stores a string reference the same way whatever it points to).
- **Evidence:** the layout synthetic workload's allocation is the same for A–C (1.34 MB), all of it strings.
- **Revisit if:** a layout ever stores string bytes inline.

### D-019 Conformance expectations come from PUC-Rio Lua 5.1.5; LuaJIT 2.1 for its extensions
- **Decided:** corpus `.expected` files must equal PUC-Rio Lua 5.1.5's output, recorded as committed `.puc` fixtures by `spikes/mini-vm/tools/puc-lua.ps1` (`OracleTests`, `Expected_output_matches_PUC_Rio`), so CI needs no Lua binary. (The product's corpus is recorded by `tools/record-conformance.sh` and `tools/record-luajit.sh`.) LuaJIT 2.1's output is recorded the same way by `spikes/mini-vm/tools/luajit.ps1` (`.luajit`) and is the reference for LuaJIT extensions. Scripts headed `-- oracle: skip` state why. Only `errors.lua` is skipped, because uncaught errors are reported by the host. No other Lua versions are needed: 5.2–5.4 are out of scope, and NLua covers 5.4 for benchmarks.
- **Alternatives:** MoonSharp as the oracle, which the spikes used until a PUC-Rio build existed (it is not a 5.1 implementation: it departs on number formatting, `%`, string comparison, hex `tonumber` and assignment order); recording mini-vm's own output (would have hidden two compiler bugs the first oracle found).
- **Evidence:** switching to PUC-Rio found a formatting bug MoonSharp shared (`%.14g` writes 1e14 as `1e+14`; mini-vm wrote integers in full up to 1e15) and reversed the table-border comparison (B and C match PUC-Rio on 20 of 20 borders, A on 17). PUC-Rio agrees with every hand-checked expectation in `lua51.lua`. `errors.lua` shows that PUC-Rio's messages name the variable (`attempt to index local 't'`), which M1 must do too.
- **LuaJIT agrees (maintainer's run, 2026-12-21):** LuaJIT 2.1 (`b82d612`) gives PUC-Rio's output on all 24 scripts that have both fixtures: the conformance corpus including `errors.lua`, every bench and frame checksum, and the table fixtures. The only differences are two `#t` borders in `borders.lua`, where 5.1 allows any border and both answers are valid (`OracleTests.LuaJIT_agrees_with_PUC_Rio`). So far one target serves both; the corpus has no scripts for LuaJIT's extensions yet, and those will be the first place the two differ.
- **Revisit if:** M1 vendors the official Lua 5.1 test suite, which supersedes this corpus.
- **M2 (add-luajit-extensions, D-076):**
  - **Pinned build:** vanilla LuaJIT, commit `b82d612fe6d4…` on the `v2.1` branch, built with default options, version string `LuaJIT 2.1.1795877850`.
  - **Recording:** `tools/record-luajit.sh` refuses any other build and writes `.luajit` files for `tests/conformance/luajit/`.
  - **Not OpenResty's fork:** distributions ship it as `luajit`. It enables 5.2 compatibility and adds functions, so it can't be the reference.
  - **CI** never records, so it needs no LuaJIT build.

## Values and strings

### D-009 Value layout: C (16-byte NaN-boxed, `default` is nil), B as fallback
- **Decided:** `{object? Ref; ulong Bits}`, scalars NaN-boxed and XOR-keyed so all-zero bits decode to nil.
- **Alternatives:** A (16 B, sentinel objects as tags: pays a GC write barrier on every number store); B (24 B, explicit tag: same store cost as C, fastest arithmetic, 50% larger); D (8 B, boxed: allocates on arithmetic, +24% time and +62% allocation on the workload).
- **Evidence:** `spikes/value-representation/RESULTS.md`: micro tables (JIT and AOT), `CORINFO_HELP_ASSIGN_REF` in A's disassembly and not in B's or C's, synthetic workload. A, B and C tie on the synthetic workload, so the call rests on the store barrier and size.
- **Not boxing:** "NaN-boxed" means scalars are packed into the spare bits of a NaN in `Bits`; numbers, booleans and nil never allocate. A closed record hierarchy for values (one object per value) would bring back layout D's allocation on every number.
- **M1 follow-up (maintainer, 2026-12-21):** type `Ref` as a closed class hierarchy (`LuaObject` → `LuaTable`, `LuaString`, `LuaFunction`, `Userdata`) instead of `object`, for exhaustive type switches without allocation; measure that the type tests cost no more than today's.
- **M1 answer (add-values-and-strings, 2026-12-21):** `Ref` is a `LuaObject`, and a reference also keeps its kind in `Bits`, so a kind check reads only the value and the cast after it is `Unsafe.As`. `ValueBenchmarks` (default job, Ryzen 7 8745HS, .NET 10.0.16, 4,096 mixed values) has the tag at 5.29 µs against 6.67 µs for type tests on the sealed classes on field access (check for a table or a string, then use it: 26% faster), and 10.85 µs against 8.71 µs when switching on the full `Type` (20% slower). Field-access checks are what the interpreter does on every indexing and arithmetic instruction; a switch on the full type is for `type`, `tostring` and metamethod lookup, so the tag stays. A branch-free `Type` (one table load) measured the same and wasn't kept. Nothing allocates in either.
- **Revisit if:** the interpreter-dispatch spike measures C's decode as a real cost in the dispatch loop (then B), or if 5.4 integers come into scope (C's `IsNumber` would need a `Ref` check). Rerun `ValueBenchmarks` if a hot path turns out to switch on the full type.

### D-010 Strings: bytes, interned up to ~40 bytes
- **Decided:** Lua strings are byte strings; short ones (≤ ~40 bytes) are interned (reference equality, cached hash), long ones are uninterned with a lazily cached hash.
- **Alternatives:** UTF-16 `string` (inaccurate: `#"é" == 1`); Latin-1 in `string` (accurate and fastest at concat, but uncached hashes 16× slower than interned and allocating); intern everything (one-off long strings would grow the table).
- **Evidence:** `LuaStringTests` accuracy gate; string micro and workload tables (interned: 23 KB allocated and zero gen0 collections against 1.75–3.4 MB for the others).
- **Revisit if:** the table-layout or interop spikes find the intern lookup on concat or on .NET → Lua conversion on a hot path.
- **M1 answer on lifetime (add-values-and-strings, 2026-12-21):** the spike's intern table was a static that never released a string, which an untrusted script could use to exhaust memory. M1 doesn't intern. Each engine has a string cache for strings of up to 40 bytes, in two parts: *pinned*, which holds loaded functions' constants (through one weak reference per constant array, swept when the part would grow) and host names; and *recent*, a 4,096-entry table indexed by hash in which a new string replaces the old one. Equality checks the reference, then length and hash, then bytes, so two equal strings may be different objects and a miss costs only time. Hashes cover every byte with a fixed seed, so traversal order repeats between processes.
  - **Evidence:** `StringCacheBenchmarks` (default job, same machine; 100,000 operations each; full table in the add-values-and-strings PR). Against a weak intern table with one `GCHandle` per string: field lookups with concatenated keys 2.97–3.07 ms at 1,024 and 16,384 entries (4,096 measured noisy: median 3.39 ms) against 2.54 ms (the weak table is 15–20% faster; both return the same shared object on a hit, since the cache copies pinned hits into the recent part, so the gap is per-call overhead in the cache's guards and probes); concatenation over 1,000 distinct strings 1.82 ms against 2.08 ms (the cache is 12% faster); creating and dropping 100,000 strings 4.57 ms against 20–21 ms and 7.2 MB against 10.3 MB (the weak table is 4–5× slower, paying a handle per string and the sweeps). The design's rule was to take the weak table only if it was more than 10% faster without being slower to create strings, so the cache stays. `StringCacheTests.Dropped_strings_are_collected` shows memory stays within 1 MB after 10 million dropped strings.
  - **Size:** 1,024 entries thrash on a 1,000-string working set (4.2 MB allocated against 1.5 MB at 4,096 and 0.36 MB at 16,384). 16,384 entries is the fastest at concatenation (1.42 ms) but a third slower at creating strings (6.15 ms, more cache misses). 4,096 is kept.
  - **Revisit if:** field lookups with runtime-built keys show up in profiles of real mods. Then store hashes beside the recent part's strings, so a miss never touches the string object, and give the interpreter an n-ary concatenation that skips the per-pair guards.

## Interpreter

### D-017 Interpreter: register bytecode, packed 32-bit words, one big `switch`
- **Decided:** the M1 interpreter executes a Lua 5.1-style register bytecode packed into 32-bit words (op 6, A 8, C 9, B 9 / Bx 18 bits), dispatched by one `switch` loop that keeps `pc`, `base`, code and constants in locals and reaches registers through `ref Value` plus `Unsafe.Add`.
- **Alternatives:** a stack bytecode (1.5–2.9× slower on every script); a handler table of `delegate* managed` (8–23% slower in the full run); 16-byte struct instructions (a tie on speed, 4× the size).
- **Evidence:** `spikes/mini-vm/RESULTS.md`, `DispatchFull` (default job) and `Dispatch` (ShortRun) tables; JitDisasm shows a jump table at every tier; NativeAOT within ~10% of the JIT.
- **Revisit if:** the debug-hook branch or full metatable checks change the per-instruction cost enough that a handler table's smaller methods start to win, or the IL tier makes interpreter speed matter less than its simplicity.
- **M1 answer (add-interpreter, 2026-12-22):** the product loop keeps this shape, with full metamethods, error positions and dead-slot clearing. Its `Execute` compiles to about 14 KB, against the spike's 9 KB. At that size the JIT stopped promoting the `LuaValue` temporary behind each number result: every arithmetic and for-loop result went through a zeroed stack slot, and `loops` ran 1.31× the spike. `LuaValue.StoreNumber` writes the two fields in place, and `loops` came to 0.98×. A new store of a number on the hot path should use it. Numbers are under D-063.

### D-018 Non-reentrant frames: Lua→Lua calls don't recurse in .NET
- **Decided:** each Lua thread owns a value stack and a `CallInfo` array; Lua→Lua calls push a frame and continue the same loop; only .NET→Lua entries start a loop. Recursion depth is a configurable frame limit (default 200,000), failing with a Lua "stack overflow" error.
- **Alternatives:** reentrant (one .NET call per Lua call): 7.8% faster on `fib`, the same elsewhere, but its depth before the execution-stack guard trips is 369–615 at tier 0 on a 1 MB thread (1.4–2.4 KB `Execute` frame), varies with tier and host thread, and suspending a coroutine would need a .NET thread or an unwind.
- **Evidence:** `RESULTS.md`, frame models; `RecursionTests` (150,000-deep recursion passes, unbounded recursion fails cleanly on both models); disassembly frame sizes.
- **Revisit if:** the interop-calls-and-coroutines spike finds .NET→Lua→.NET nesting so common that re-entry dominates; that changes the cost of host callbacks, not this choice for Lua→Lua calls.
- **M1 answer (add-interpreter, 2026-12-22):** kept. `fib`, the call-heavy script, runs 0.81× the spike, and allocates nothing (D-063). The default `MaxCallDepth` is 200,000 frames, and `ContainmentTests` checks that unbounded recursion fails with "stack overflow" on a 256 KB host thread.

### D-025 One interpreter loop entered from saved frame state (resumable)
- **Decided:** the M1 interpreter loads its state from the thread's `CallInfo` array on every entry and keeps the frame depth there. One mechanism then gives coroutines on separate small stacks (resume re-enters the loop; yield returns from it), `pcall` as a frame flag (an exception caught outside the loop unwinds to the innermost protected frame and re-enters it), and continuations for .NET functions that yield. .NET threads and captured .NET stacks are not used.
- **Alternatives:** the dispatch spike's loop plus a .NET `try` per `pcall` and a .NET thread per coroutine. That rules out yielding inside `pcall`, and a thread per coroutine is not viable at thousands of coroutines.
- **Evidence:** `spikes/mini-vm/RESULTS-calls.md`. `ResumableOverhead` (default job): +11% on call-heavy `fib` and `spectral`, within noise on `loops`, `nbody` and `strings`. Resume/yield costs 100–180 ns with no allocation. The tests are `CoroutineTests` and `ContinuationTests`, and the dispatch conformance corpus also passes on the resumable variant.
- **Required with it:** every .NET-level re-entry (host call or resume) counts against a nesting limit (200, like `LUAI_MAXCCALLS`) and checks `TryEnsureSufficientExecutionStack`, raising `C stack overflow`. A loop boundary rethrows an escaping error only after its `catch` block has finished, because a throw from inside a catch nests exception dispatch and still overflows the stack. Untrusted scripts must not be able to kill the host (`ErrorTests`).
- **Revisit if:** the call overhead shows in real workloads. Shrink `CallInfo`, or publish `depth` only before operations that can throw or yield.
- **M1 answer (add-interpreter, 2026-12-22):** the product interpreter is this loop. `pcall` is a frame flag (D-057). Every script except `strings` runs at 0.75–1.00× the spike's resumable variant, which was the baseline (D-063). A tail call continues the loop with the new closure in its locals, without re-reading the frame.

## Tables

### D-021 Tables: Lua-5.1-style hybrid (array part + chained node array)
- **Decided:** M1 tables use an array part sized at rehash by Lua 5.1's "more than half used" rule, plus a power-of-two node array with chained scatter (Brent's variation, a downward free pointer). Removed keys stay as dead nodes until the next rehash, which keeps `next` valid while a traversal assigns or clears keys.
- **Alternatives:** an array part plus .NET `Dictionary` (ties on time, ~15% slower on `binary_trees`, about twice the memory on hash workloads, and `next` needs a cached enumerator); open addressing with stored hashes (ties on time, twice the memory at load ≤ 3/4).
- **Evidence:** `spikes/mini-vm/RESULTS-tables.md`: `LayoutsFull` (default job), `Layouts` (ShortRun), `TableSemanticsTests` including a 40,000-operation random model test, conformance on every layout, NativeAOT checksum match. B picks the same border as PUC-Rio 5.1.5 in all 20 border cases, and the traversal and metatable fixtures match PUC-Rio's output exactly (`corpus/tables/*.puc`, from `spikes/mini-vm/tools/puc-lua.ps1`).
- **One table class:** the interpreter calls it directly or through one virtual call, not through a per-layout generic type argument; the specialised variant measured no gain (`NodeVirtual` row in `Layouts`).
- **Revisit if:** interned strings with cached hashes (D-010) change the balance on string-key workloads; rerun `LayoutsFull` then.
- **M1 (`add-tables`):** built as one class whose storage is chosen at the first key (design D1). `TableBenchmarks` measures each implementation through its .NET table API (full job, on the machine in "How the results were measured", 2026-12-22). Mean time, with the fastest spike layout for comparison:

  | Workload | looah | looah, no shapes | best spike | MoonSharp | Lua-CSharp |
  | --- | ---: | ---: | ---: | ---: | ---: |
  | array (fill and read 1..1000, ×100) | 824 µs | 901 µs | 842 µs | 3,578 µs | 819 µs |
  | record (10,000 3-key records) | 340 µs | 697 µs | 455 µs | 1,349 µs | 766 µs |
  | hash_str (1,000 string keys) | 71 µs | 77 µs | 146 µs | 97 µs | 182 µs |
  | hash_num (1,000 fractional keys) | 84 µs | 84 µs | 103 µs | 176 µs | 5,219 µs |
  | method (two-level `__index`, ×100,000) | 747 µs | 1,487 µs | 1,003 µs | 2,926 µs | 4,317 µs |
  | churn (300-key window, ×100,000) | 5.7 ms | 5.7 ms | 10.5 ms | 8.4 ms | 3.7 ms |

  The record row comes from a second full run, after a shape began remembering its last transition (it was 487 µs, 6% slower than the spike, without that). No workload is slower than the best spike layout; the array row is within noise (its standard deviation was 66 µs). NLua isn't included, since its tables live in native Lua behind P/Invoke; scripts are compared against every competitor in `add-interpreter`. Churn allocates about 7 MB per 100,000 operations, because a rehash at an unchanged size allocates a new node array (Lua-CSharp allocates 0.1 MB); reusing it needs scratch owned by the engine and is left to `add-interpreter`.

### D-023 Metatables cache `__index`/`__newindex`, cleared on any raw write
- **Decided:** a table used as a metatable caches the values (or absence) of `__index` and `__newindex`, with validity bits. Any raw write to such a table clears the bits. Further metamethods M1 adds join the same cache as extra bits.
- **Alternatives:** no cache (6–20% slower OOP method calls and instance writes); Lua 5.1's absence-only flags, invalidated by `__`-prefixed writes (doesn't help the common case where `__index` is present).
- **Evidence:** `MetaCache` benchmark and `MetatableCacheTests` (late `__index`, host writes, `rawset`, cache on and off give identical output) in `RESULTS-tables.md`.
- **Revisit if:** metatables get written in hot loops (the cache would thrash; measure).
- **M1 (`add-tables`):** one cache of 17 entries, one per metamethod the interpreter knows (`__mode` included, so `setmetatable` reads it once per metatable), allocated the first time a table is used as a metatable. In `TableBenchmarks.method` (D-021), a two-level `__index` lookup through the cache takes 747 µs per 100,000, against 1,003 µs for the spike's shaped layout and 2,926 µs for MoonSharp.

### D-024 Weak tables on `DependentHandle`; the VM must clear dead stack slots
- **Superseded in part by D-081:** weak keys are no longer ephemerons, and the store uses weak handles. The rest stands.
- **Decided:** `__mode` switches a table to a separate store built on `DependentHandle`: an ephemeron for weak keys, a weak handle for weak values. Strings and scalars are never weak. Hot paths never see weak tables. Because .NET collects the whole Lua heap, cycles through .NET objects need no special handling. The M1 VM must clear thread-stack slots above the live frames (on return or at a safepoint before collection), or objects referenced only from those slots stay alive.
- **Alternatives:** `ConditionalWeakTable` (no `next` traversal order, no weak values); `WeakReference` slots (no ephemeron semantics, so a value that refers to its key leaks it).
- **Evidence:** `WeakTableTests` (k, v, kv, ephemeron, a Lua↔.NET cycle collected; stale slots shown to keep a key alive) and the `WeakTables` costs (lookups 1.4–2.2×, inserts about 5× a strong table) in `RESULTS-tables.md`.
- **Revisit if:** weak tables turn out to be hot in real mods. (Finalizers and weak tables: D-097.)
- **M1 answer on the cost of clearing (add-interpreter, 2026-12-22):** the interpreter clears on return, tail call and unwind (D-060). Measured by building without the two clears in `Return` and `TAILCALL` (default job, Ryzen 7 8745HS, .NET 10.0.16): `fib` 20.6 ms against 19.7 ms (+4.6%), `closures` 12.1 against 11.9 ms (+2%), `tailcalls` within noise. The target was 3%. Through `Span.Clear` the cost was 9.7% on `fib`, mostly its call; frames of up to 16 slots are now cleared by an inline loop (`LuaThread.Clear`), and the rest is the stores themselves. The cost stays, because weak tables are wrong without it.

## Calls between Lua and .NET

### D-026 .NET functions use `ref LuaCallContext` with explicit continuations; pcall'd .NET functions may yield
- **Decided:** a .NET function exposed to Lua takes `ref LuaCallContext` (arguments, result span, engine, thread). It returns a result count or `ctx.Yield(values, continuation, state)`. On resume, the continuation runs in place of the .NET frame. A function called directly by `pcall` may yield too (LuaJIT/5.2 behaviour, not 5.1's). Yielding through a nested synchronous host→Lua call raises "attempt to yield across a .NET call boundary".
- **Alternatives:** a plain `(args, results)` delegate with no yield (cannot express async); capturing .NET stacks (impossible without threads); Lua 5.1's refusal of `pcall(f)` when `f` is a C function that yields (it breaks `pcall(AsyncApi)`).
- **Evidence:** `Callbacks` (default job): `ContextFunction` 4.59 ms against `NativeFunction` 4.98 ms for 100k calls, so non-yielding callbacks pay nothing. A continuation adds about 5 ns per yield. The tests are in `ContinuationTests`.
- **Revisit if:** the generated interop needs a convention that is cheaper still (for example, function pointers instead of delegates). (As built in M1, D-069: `ctx.Yield(values, then)` takes no state object; values pushed before the yield carry the state.)

### D-027 Call API: rented stack slice, typed `Invoke`, generated contract adapters
- **Decided:** .NET calls Lua by renting slots at the running thread's `Top` (`BeginCall`/`LuaCall`). Typed calls marshal straight into those slots through `LuaMarshal<T>`: primitives are folded per instantiation, and other types use a registered converter. `[LuaContract]` interfaces and delegates get source-generated adapters, and `[LuaExport]` static methods get generated `ContextFunction` glue. Nothing allocates per call.
- **Alternatives:** `params object[]` or `Value[]` call APIs (what the competitors do: 120–864 B per call); runtime-built delegates (`Delegate.CreateDelegate`, expression trees), which break under NativeAOT.
- **Evidence:** `CallStyles`: `Invoke` 53 ns against 168–326 ns for Lua-CSharp, NLua and MoonSharp. The allocation-free claim is asserted in `CallTests` and `ContractTests`. The generator snapshots and diagnostics are in `GeneratorTests`, and the NativeAOT harness checks pass with no warnings.
- **Revisit if:** the interop type-coverage spike needs conversions that `LuaMarshal<T>` cannot fold (then generate per-signature marshalling instead). (As built in M1, D-068: the typed calls are `LuaEngine.Invoke<…>`, and the conversions `LuaConvert<T>` with `RegisterConversion<T>`. They are strict, and a warm call allocates nothing. The generated adapters are M3's. As built there, `[LuaModule]` classes take the place of `[LuaExport]`, D-094, and contracts are D-095. A delegate can't be marked `[LuaContract]`: scripts pass functions for delegates as D-093 says, and a host calls a function with `Invoke`.)

### D-028 Async through a host-pumped scheduler; errors stay .NET exceptions
- **Decided:** Lua resumes only inside `LuaScheduler.Tick`/`RunPending` on the host's thread. A task that completes elsewhere only enqueues its coroutine. Exported `async` methods yield and park on their task. Timers sit in a priority queue. .NET awaits a coroutine through `RunAsync`. Lua errors are .NET exceptions carrying a Lua value, with a traceback when they reach the host. A .NET exception thrown by a callback becomes userdata, so `pcall` catches it and the original is kept as `InnerException`.
- **Alternatives:** resuming on whatever thread completes the task (that needs locking the whole VM); status codes inside the interpreter instead of exceptions (that saves at most about 0.6 µs per caught error and costs a check after every operation that can fail).
- **Evidence:** `SchedulerTests`: 40 of 40 callbacks run on the host thread. `SchedulerTick`: 10k parked coroutines cost 8 ns per tick when none is due, 366 ns per resume when a quarter are due, and nothing is allocated. `pcall_error`: 2.6 µs per caught error under the JIT and about 1.4 µs under NativeAOT, against 2.0 µs for NLua (native Lua). `ErrorTests` covers the error model.
- **Revisit if:** mods use `error` for control flow in hot loops, or a host needs Lua driven from a `SynchronizationContext` (post `RunPending` to it). (As built in M3, D-096.)
- **Revised by D-084** for errors a function raises and a protected call in the same loop catches: those need no exception, and no check after other operations.

## Generated interop

### D-011 Generators compile against Roslyn 5.0.0
- **Decided:** `Microsoft.CodeAnalysis.CSharp` is pinned to 5.0.0 (the .NET 10 GA compiler) for generator projects, and `Microsoft.CodeAnalysis.Analyzers` to 5.3.0; generators target `netstandard2.0` with an `IsExternalInit` polyfill for records.
- **Alternatives:** 5.13.0 (latest), which would refuse to load in any SDK or IDE older than its compiler.
- **Evidence:** a generator only loads in hosts whose Roslyn is at least the version it references; SDK 10.0.405 ships Roslyn 5.9. Nothing in the spike needs an API newer than 5.0.
- **What it costs:** only Roslyn APIs added after 5.0; none of the spikes needed one. The pin does not limit C# language features, in the generators' own source (built with `LangVersion latest`) or in the code they generate (the user's compiler decides that). Roslyn 5.0 ships in the first .NET 10 SDK (10.0.100), so it is exactly the floor every supported user has.
- **Revisit if:** a needed API (for example, newer incremental-pipeline helpers) only exists in a later version.

### D-013 Shape member semantics on read
- **Revised by D-087:** an optional `init` member keeps its default too. Its setter is called through an `UnsafeAccessor`, which NativeAOT supports, if the table has the key.
- **Decided:** a missing key leaves a settable member at its initializer value; a `required` member, or a positional-constructor parameter that is non-nullable and has no default, must be present (error `missing required key`); an `init`-only optional member that is missing gets `default(T)`, because an object initializer can't skip a member conditionally.
- **Alternatives:** generate one constructor call per presence combination (exponential); reflection-style post-construction assignment of `init` members (`Unsafe`/reflection, not AOT-friendly).
- **Evidence:** `Null_and_missing_optionals_are_nil_and_defaults`, `Required_members_must_be_present`, `Positional_record_uses_its_constructor`.
- **Revisit if:** real hosts rely on `init` members with non-default initializers; then emit a `with`-expression path for records or a diagnostic.

### D-014 Generated code calls marshalers' statics directly
- **Built in M3** (D-086): the methods also take the engine, which a marshaler needs to make a string or a table, and `Expected` gives the text for messages.
- **Revised by D-087:** marshalers compose as type arguments, so they are called through `ILuaMarshaler<T>`, and reading goes through a `LuaReading`.
- **Decided:** for `[LuaMarshal(typeof(M))]` and assembly `[LuaMarshaler]`s, the generator knows `M` and emits `M.ToLua(x)` / `M.TryFromLua(...)`; `ILuaMarshaler<T>` (static abstract) is the contract the generator checks, not a call site.
- **Alternatives:** a constrained generic helper `Convert<TM>()` (same code after specialisation for struct marshalers, more indirection to read); instance marshalers in static fields (interface dispatch per call).
- **Evidence:** `MarshalerBenchmarks` TwoMembers_* (static vs instance) in `RESULTS.md`.
- **Copy or live:** a marshaler's `ToLua` is a conversion, so the Lua value is a snapshot. Liveness comes from how a type is exposed: `[LuaObject]`/`[LuaView]` classes cross as userdata, and Lua's writes go straight to the .NET object (with one userdata per object, D-031); `[LuaTableView]` is a live .NET view over a Lua table; `[LuaTable]` shapes, custom marshalers and collections by default (D-030) copy. Structs are always copies.
- **Revisit if:** marshalers need per-host configuration (instances would then be required).

### D-016 Generate both copies and views; `__index` uses a string `switch`
- **Revised by D-085** for objects: names are looked up in a table per binding, and the generated `switch` is on a number.
- **Built in M3:** copies (D-087) and views (D-089).
- **Decided:** keep `[LuaTable]` (copy) and `[LuaTableView]` (live view) as separate opt-ins; generated `__index` matches keys with a C# string `switch` (the `Frozen` and `Interned` strategies stay in the spike only).
- **Alternatives:** copies only (a one-field read costs 512 ns and 664 B against 15 ns and 0 B); `FrozenDictionary` or identity dispatch (no measurable gain at 4–64 members, plus startup cost or a dependency on interning).
- **Evidence:** `spikes/generated-marshalers/RESULTS.md`, table shapes and `__index` dispatch; generated matches hand-written in every benchmark, AOT publish clean.
- **Revisit if:** the M1 VM shortens the index path (cached `__index`, typed accessors) enough that key matching shows up; then rerun `DispatchBenchmarks` with a full job.

### D-029 Overloads ranked at generation time; ambiguity is a build error
- **Built in M3** (D-091), and generic methods with class objects (D-092). D-091 changes some of it: all overloads have one order, trailing nils don't count as arguments, and arguments are converted rather than tested first.
- **Decided:** generated stubs pick an overload by argument count (an arity range, widened by optional parameters and `params`), then by refined tag tests in a fixed specificity order: `int` < `long` < `float`/`double`; `char` < `string`; table shape < collection < `LuaTable`; fixed arity before `params`. A failed shape or collection conversion falls through to the next candidate. Two overloads that accept the same tags at some argument count are `LUA003`. Generic methods are closed by `[LuaGeneric(typeof(...))]` and selected by a leading type argument (`LUA102` without one). `ref`/`out` come back as extra results, `params ReadOnlySpan<T>` and span parameters use pooled buffers (with copy-back for `Span<T>`), `params T[]` allocates, and `nil` or a missing argument gets the optional default.
- **Alternatives:** trying each overload's full conversion in order, as the reflection baseline does (slower, order-dependent); runtime scoring of candidates, as reflective binders do (slower, allocates, reports nothing at build time). Also D1's `float`-before-`double` and `string`-before-`char` orders, which would make the second overload of each pair unreachable.
- **Evidence:** `spikes/generated-marshalers/RESULTS-coverage.md`. `OverloadTests`, `ParameterShapeTests`, `SpanTests`, `GenericTests` and `GeneratorTests.Coverage_diagnostics_*`; the first marshalers spike's `View_overloads_dispatch_on_arity_and_argument_type` and `Non_partial_type_is_LUA002_and_ambiguous_overloads_LUA003`. Dispatch over 12 overloads costs 31 ns against 2 ns for one hand-written stub, with 0 B allocated (asserted).
- **Revisit if:** overload walks show up in profiles (switch on the Lua type first), or users hit the hash-only-table-as-empty-list case (add `[LuaPreferred]`).

### D-030 Collections copy by default; views are opt-in userdata
- **Copies built in M3** (D-087), and so are views and the warning (D-088). Class tables became class objects, which are userdata (D-092). Events are built without a cache of delegates (D-093).
- **Decided:** `List<T>`, `T[]` and `Dictionary<string, T>` cross as copied tables. `[LuaCollectionView]`, or an interface type (`IList<T>`, `IDictionary<string, T>`), makes a live userdata view: 1-based indexing, `#`, appending only at `#v + 1`, and `v:iter()` for a generic `for`. Views are generic over a generated `ILuaElement<T>`, so they need no reflection, and they are identity-cached. Static members, constructors and `[LuaEnum]` enums live on class tables (`Type.LuaClass`, with `__type`). Events become `add_<name>`/`remove_<name>`, and a per-function delegate cache makes removal work.
- **Alternatives:** views by default (Lua code expects tables, and views let Lua mutate host state invisibly); proxy tables with `__index` (no `#` on tables in 5.1, and they cost the same as userdata).
- **Evidence:** `CollectionTests`, `ClassTableTests` and `EventTests` in `RESULTS-coverage.md`.
- **Confirmed by the maintainer (2026-12-21):** copies stay the default, with objects and views opt-in.
- **Proposed with it:** an analyzer for copies that are likely to be expensive. The clearest case is a copied collection or `[LuaTable]` shape exposed as a member of a `[LuaObject]`: every Lua read (`obj.Items[3]`) copies the whole value. The analyzer warns there, with a fix that switches to a view or an interface type. Also: copied parameters of exported functions and callbacks whose element type is itself a deep copy. Severity is a warning, suppressible per member.
- **Measured since (flyweights spike):** passing 200 host objects to Lua every frame allocates 56 KB a frame as copies (one table each, 6.5 gen0 collections per 1,000 frames) and nothing as a userdata or table view (`RESULTS-flyweights.md`). That is the cost the analyzer should point at.
- **Revisit if:** element conversion in views and spans needs the primitive fast path (`total` over 16 doubles costs 55 ns pooled against 15 ns for a hand loop).

### D-031 Identity-cached userdata; `__gc` through a host-pumped queue
- **Superseded in part by D-081:** the identity cache can't be a `ConditionalWeakTable`, whose dependent handles would lengthen every collection and let scripts build chains.
  - **Built in M3 (D-085):** a map per engine and wrapper type, from the object's identity hash to a weak handle on its userdata, which holds the object strongly and is compared by reference. An object Lua has let go of then gets a new userdata next time. Only state put on the old userdata itself, or its use as a weak key, shows the difference; an object that needs one userdata for life can hold it in a field.
  - The ban on these types covers `src/`, not generated code in a host's project, so the generator's tests must check it.
  - **Finalizers built in M3 (D-097),** for userdata a host or `newproxy` makes. Bound objects have none, so there is no `Gc` metamethod for them.
- **Decided:** each .NET object crosses as one userdata per wrapper, kept in a `ConditionalWeakTable` that is weak on the object. Each wrapper type has its own cache, and in M1 each Lua state does too. A shared cache would give an object crossing under a second wrapper the first wrapper's metatable, exposing members the second one hides. Types opt out with `[LuaObject(Identity = false)]`. A type with a `Gc` metamethod crosses as a userdata whose finalizer only enqueues it, and the host runs `__gc` handlers on its own thread by pumping `LuaFinalizers.Run()` (from the scheduler tick in M1). Cycles between Lua tables and .NET objects need nothing special.
- **Alternatives:** a new userdata per crossing (breaks `rawequal` and loses per-userdata metatables, and allocates every time); running `__gc` on the finalizer thread (races with the VM).
- **Evidence:** `IdentityTests` and `LifetimeTests`. A cache hit costs 11.1 ns and 0 B, against 7.7 ns and 32 B for a fresh userdata. The NativeAOT smoke run has every sample, no warnings, and matching checksums (`24A500CD25988E2A`).
- **Revisit if:** the cache's cost shows in crossing-heavy code (a per-type cache field on objects we own would avoid the table lookup).

## Faster back ends

### D-032 The IL tier: one `DynamicMethod` per function, on the interpreter's frame contract
- **Decided:** each hot Lua function compiles to a `DynamicMethod` with signature `bool (LuaEngine, LuaThread)` (now three outcomes, D-042). It runs the `CallInfo` frame its caller pushed and keeps its registers in the shared Lua stack. Each opcode becomes a call of the interpreter's own `AggressiveInlining` handlers (`TierOps`), with constant operands. Calls cross freely in both directions: the interpreter invokes `Proto.Compiled`, and compiled code enters the interpreter through a nested loop that stops when the callee returns. A yield returns up the .NET stack, and the interpreter resumes every suspended frame from its saved `pc`. The helpers compiled code calls out of line are `AggressiveOptimization`.
- **Alternatives:** registers in IL locals with write-back at calls and returns (13–14% faster on call-free loops, 1.5–1.75× slower on `fib` and `spectral`, and a second register model); lowering yielding functions to state machines (not needed, since the frame already holds everything a resume needs); refusing to compile functions that call (gives up most of the gain).
- **Evidence:** `spikes/mini-vm/RESULTS-iltier.md`. Tiered against the resumable interpreter (ShortRun): fib 17.9 against 36.0 ms, loops 18.1 against 45.2, closures 12.6 against 19.2, spectral 29.5 against 45.6, nbody 120 against 150. That is level with NLua on fib and ahead of it on loops, closures and strings. `ConformanceTests` gives identical output in four modes. `TierYieldTests`, `MixedCallTests` (including 100k-deep mutual recursion) and `TierAllocationTests` (0 B in steady state) pass for both register models.
- **Revisit if:** table access stays the bottleneck (nbody and spectral trail NLua 2×; that needs inline caches or shape-specialized access, which the shared-stack model allows), or leaf loops dominate real mod workloads (then add liveness-based register caching).
- **As built in M4 (D-099):** one method per function on the shared frame, as here. But compiled code never nests an interpreter loop: it returns to the one that is running, and is entered again at the saved `pc`.

### D-033 Tier up on call and back-edge counters, compiling in the background
- **Decided:** each prototype counts calls (including host and coroutine entries) and `FORLOOP` back-edges. Reaching 1,000 calls or 10,000 back-edges requests a compile, which runs on the thread pool. The compiled entry is published with a volatile write, and the interpreter runs the function until then. Inline (synchronous) compilation stays an option for tests and benchmarks.
- **Alternatives:** compile everything at the first call (fastest warm-up on small scripts, but it compiles every cold function of a large mod); inline compilation by default (stalls the frame that hits the threshold); on-stack replacement for long loops (the next call picks up the compiled code; OSR isn't worth its complexity at this stage).
- **Evidence:** the warm-up curves in `RESULTS-iltier.md`: background and inline both reach compiled speed by call 2–3 of each script. Emit costs 1–5 µs and about 24 IL bytes per Lua instruction. `TierUpTests` checks the threshold and back-edge triggers and background publishing.
- **Revisit if:** real mods show many short-lived functions just over the threshold (raise it, or weight counts by instruction count).
- **As built in M4 (D-099):** the same thresholds, over all kinds of loop. A function of more than 100 instructions needs more, in proportion. A running loop does go on in compiled code, since entry points make that free.

### D-034 The tier is a separate assembly, installed under a dynamic-code guard and a feature switch
- **Decided:** `IlCompiler` lives in its own `[RequiresDynamicCode]` assembly that the runtime never references. Hosts install it with `if (RuntimeFeature.IsDynamicCodeSupported && TierFeature.IsEnabled)`, where `TierFeature.IsEnabled` is `[FeatureSwitchDefinition("Looah.IlTier")]`, on by default. A NativeAOT publish removes the whole tier.
- **Alternatives:** a single `[FeatureGuard]` property combining both checks (the analyzer rejects that body with IL4000); the tier inside the runtime assembly (it could still be trimmed, but keeping it out makes the boundary obvious and stops the runtime from depending on Reflection.Emit).
- **Evidence:** `bench/MiniVm.AotHarness iltier`. NativeAOT: no warnings, tier not engaged, the `IlCompiler` type absent from the binary, checksum `542DC4C9C8C309DD`. The JIT build with the tier engaged gives the same checksum.
- **Revisit if:** the M1 runtime gets a natural home for a combined guard that the analyzer accepts.
- **As built in M4 (D-099):** the class is `LuaIlCompiler`, the switch's property is `LuaIlCompiler.IsEnabled`, and an engine gets it as `LuaEngineOptions.Compiler`.

### D-035 Build-time Lua→C#: go, as an opt-in third back end on the shared contract
- **Decided:** M4 builds the build-time compiler. A Roslyn incremental generator lowers each `.lua` AdditionalFile to C#. Each function becomes a static `CompiledFunction` (the IL tier's contract, D-032) that calls the same `TierOps` helpers, with registers in the shared stack. Each chunk embeds its IR, so the interpreter can resume generated frames after a yield, and registers itself through `[ModuleInitializer]`. Compilation is opt-in per script set, ideally in a separate project.
- **Alternatives:** no build-time tier (AOT hosts stay interpreter-only); lowering to idiomatic C# with locals (faster leaf code, but a second frame model that breaks yields and mixed calls); compiling every script by default (generated code is about 20× the Lua source and costs seconds of build and IDE time).
- **Evidence:** `spikes/mini-vm/RESULTS-buildtime.md`. Under NativeAOT, compiled against interpreted: fib 2.28×, loops 2.41×, closures 1.63×, nbody 1.50×, spectral 1.43×, strings 1.18×, with identical results and allocations. Under the JIT it is level with the IL tier. The generator takes 36 ms for 50 files and under 1 ms per incremental edit, with caching asserted. The 122 KB of Lua becomes 2.4 MB of C#, which takes 3.4 s to compile. Each Lua instruction costs about 200 B of native code. `ConformanceTests`, `ResolverTests`, `BuildTimeYieldTests` and `AllocationTests` pass.
- **Since D-102:** an assembly has the source and a fingerprint instead of the IR, and scripts are in explicit sets.
- **Revisit if:** generated-code size or IDE cost blocks real script sets (lower straight-line runs to tighter code, or emit IL with a Roslyn-free emitter at build time).

### D-036 Module resolution: overrides, then compiled chunks, then loaders
- **Decided:** the runtime resolves a module name in a fixed order. First come sources the host supplies at run time (mods), then build-time compiled chunks, then the host's loaders. `require` caches results per state, as in Lua 5.1. A mod therefore always replaces a shipped, compiled script.
- **Alternatives:** compiled chunks first (mods could not override shipped scripts); resolving compiled code only through explicit host calls (`require` would then behave differently depending on how a script shipped).
- **Evidence:** `ResolverTests` in `RESULTS-buildtime.md`.
- **Revisit if:** hosts need to pin compiled versions against mods, for anti-cheat or integrity (add a host policy hook, keeping overrides first by default).

### D-037 The front end targets netstandard2.0 with System.Memory and is compiled into the generator from source
- **Decided:** the M1 front end (lexer, parser, compiler, IR) builds for `netstandard2.0` and `net10.0` from one source, because the build-time generator compiles those sources in rather than referencing an assembly: generator hosts (Visual Studio on .NET Framework, `dotnet build`) don't reliably load an analyzer's dependencies. It uses current C# throughout (records for the syntax tree, `LangVersion latest`, polyfills such as `IsExternalInit`) and spans through System.Memory, which Roslyn itself depends on and so is always loaded. APIs missing from `netstandard2.0` (`SearchValues`, generic math, `FrozenDictionary`) go behind `#if NET`. Only the front end carries this constraint; the runtime, interop and tiers are `net10.0` only. The IR's serialized form should be a compact data blob, not code.
- **Alternatives:** `string` and `List<T>` without System.Memory, as the spike built it (gives up spans for no gain, since Roslyn loads System.Memory anyway); a `net10.0`-only front end run by an MSBuild step outside the compiler (full API, but generated code no longer updates live in the IDE); a separate front-end assembly packed beside the generator (fragile loading across hosts); a second, generator-only front end (two parsers to keep in agreement).
- **Evidence:** `RESULTS-modelling.md`: a span lexer (`ReadOnlyMemory<char>` input, token offsets, names interned through a keyword-seeded table) allocates 13–23% less than the `string` one on real scripts and parses about 15–20% faster, on both targets alike. The generator's total time is unchanged (`gencost` clean build 29–31 ms either way), because lowering costs about six times as much as parsing. System.Memory is pinned to 4.6.0, the version Microsoft.CodeAnalysis 5.0.0 depends on, with `PrivateAssets="all"`: a design-time build passes the generator with no System.Memory beside it, and the host supplies it (Visual Studio's .NET Framework host not checked). The embedded IR built as code is about a third of the generated source. System.Memory chosen by the maintainer (2026-12-21).
- **M1 measurement (byte lexer, `add-lua-front-end` design D1):** `bench/Looah.Benchmarks` `FrontEndBenchmarks`, full job, AMD Ryzen 7 8745HS, .NET 10.0.16, Linux. Lexing alone, looah's byte lexer against the spike's span lexer: `all` (about 20 KB) 91.2 against 62.7 µs and 11.9 against 10.8 KB; `nbody` 12.6 against 8.8 µs and 5.7 against 4.6 KB; `fib` 0.80 against 0.51 µs. Compiling: `all` 399 against 223 µs and 876 against 529 KB. The first measurement was 2.7× the time and 19× the bytes; copying each name and number, parsing long decimals with big integers, a wide token struct and reading through `ReadOnlyMemory.Span` per byte were the causes, and were fixed. The rest is the cost of following PUC-Rio's scanner exactly (its buffer, both line counters, messages' token text) and, in the compiler, of local-variable debug information and PUC-Rio's line rules, which the spike didn't keep. Byte input stays, because literals must keep arbitrary bytes.
- **Since D-083:** lexing `all` takes 1.17× the spike's time and compiling it 1.78×.
- **Revisit if:** the front end needs APIs that neither System.Memory nor `#if NET` can cover (share it as a source package instead); or load time shows up in a host's frame budget, since 20 KB of source takes about 0.4 ms.

## Allocation

### D-038 Records with string keys get shapes
- **Decided:** a table whose keys are all strings, up to 16 of them, stores its values in a slot array described by a shared, immutable shape (the key list plus transitions to the shape with one more key). Any other key, or a 17th key, moves the table to layout B (D-021) for good. Assigning `nil` keeps the shape: the slot holds nil and `next` skips it. An empty `{}` should choose its storage at its first key, not at creation, since a table created empty and used as an array otherwise pays for both. Shapes belong to one engine and are bounded: the spike's tree is global and only grows, so one untrusted script could make it grow without limit and keep it alive for every engine in the process. M1 caps the transitions per shape and the shapes per engine (past the cap a table uses layout B), and looks transitions up in a dictionary rather than a list.
- **Alternatives:** layout B for everything (280 B against 168 B for a 3-key record, and 42% slower to build); shapes with per-table dictionaries above 8 keys (no workload needed one).
- **Evidence:** `RESULTS-flyweights.md`: `particles` −24% bytes and −24% collections, the copy form of interop −40% bytes, field reads and writes about 30% faster. `TableSemanticsTests` and the conformance corpus pass on shaped tables.
- **Revisit if:** the caps make real scripts fall back to layout B often, or shapes slow `pairs` on large records.
- **M1 (`add-tables`):** shapes are per engine with weak transitions (design D2). Limits are 16 keys, 64 transitions per shape below the root (the root is bounded only by the shape cap, so many record types with different first keys don't turn shapes off), and 4,096 live shapes, recounted at most once per collection when the cap is reached. Each shape remembers its last transition. In `TableBenchmarks` (D-021) a 3-key record takes 34 ns and 152 B to build, against 46 ns and 168 B for the spike's shaped layout and 70 ns and 264 B with shapes off. Method lookups are twice as fast with shapes as without (747 against 1,487 µs per 100,000). **Order:** a shaped table's string keys traverse in insertion order, a node table's in hash order. Below the shape cap that's the same in every run. At the cap, whether a new layout gets a shape depends on which layouts collections have freed, so a script that exceeds 4,096 live layouts can see a different `pairs` order between runs.

### D-039 No run-time string cache; closures are never shared
- **Decided:** M1 doesn't cache concatenation or `tostring` results at run time; it relies on D-010's interned strings with a precomputed hash, plus a static table for integer `tostring`. Closures are created fresh on every evaluation, as PUC-Rio does.
- **Alternatives:** a bounded strong cache (saved 29% of `ui`'s bytes, but hit only 32% of the time, made frames 66% slower at p50 and raised total pause time eightfold); sharing closures that capture nothing (visible to Lua as `==` and as table keys).
- **Evidence:** `RESULTS-flyweights.md` (`ui`, `strings-stats`); `corpus/frames/closure_identity.puc`.
- **Revisit if:** a workload shows repeated identical concatenations that compile-time folding can't reach.

### D-040 Pool coroutine threads Lua can no longer reach, with an engine-owned free list
- **Decided:** a thread made for `coroutine.wrap` or a scheduler job goes back to a free list (capped at 64) when it dies, after its upvalues are closed and its stack, frames and buffers are cleared. Threads from `coroutine.create`, and any thread Lua has seen through `coroutine.running`, are never pooled, because Lua may still hold them. The runtime uses its own free lists rather than `Microsoft.Extensions.ObjectPool`, since the engine is single-threaded and doesn't need the pool's thread safety.
- **Alternatives:** no pooling (1,768 B and 91 ns per coroutine); `ObjectPool<T>` (20 ns per rent and return against 4 ns, and a dependency); pooling every dead thread (a dead coroutine is still a Lua value).
- **Evidence:** `RESULTS-flyweights.md`: `ai` 13.5 KB → 2.1 KB a frame and no collections; `FlyweightTests` and `PooledJobTests` show a reused thread carries nothing over.
- **Revisit if:** the engine becomes usable from several threads at once. (As built in M1, D-069: only `coroutine.wrap` threads are pooled; a thread becomes unpoolable when code reads `LuaCallContext.Thread`. M3's scheduler, D-096, pools the threads of its jobs in the same way.)

### D-041 M1 allocation budgets for frame workloads
- **Decided:** M1's benchmarks check per-frame allocation on the frame workloads against budgets: 0 B for a host-to-Lua call and for interop through a view, 152 B per new `{x, y}` record, and 2.1 KB per 100 respawned `coroutine.wrap` agents. Strings and closures are bounded by what Lua itself creates.
- **Alternatives:** time-only benchmarks (allocation is what causes the visible pauses); budgets for competitors' numbers (MoonSharp allocates 10 to 1,000 times as much).
- **Evidence:** `RESULTS-flyweights.md` (JIT and NativeAOT agree within 1%).
- **Revisit if:** D-010's interned strings change what `ui` allocates. (Checked in M1 by `FrameWorkloadTests`, with the budgets D-070 sets.)

### D-042 Proper tail calls: frame replacement, and a third outcome for compiled functions
- **Decided:**
  - `return f(args)` (a lone, unparenthesized call) compiles to `TAILCALL`. Before a Lua callee runs, the interpreter closes the frame's upvalues, moves the callee and its arguments down, and reuses the frame: its return slot, result count and `pcall` protection stay. Any other callee is an ordinary call for the frame's results.
  - The compiled contract (D-032) returns `CompiledResult { Returned, Yielded, TailCall }` (since D-099: `Returned`, `TailCall`, `Switched`, `Stopped`). On a tail call, compiled code replaces its frame and returns `TailCall`, and a trampoline in the caller runs the frame's new function, compiled or interpreted. The build-time compiler (D-035) uses the same contract.
  - Each frame counts the tail calls that replaced it, and tracebacks print one `(tail call)` line per call, as PUC-Rio 5.1 does.
- **Alternatives:**
  - Leaving functions with tail calls to the interpreter: 1.5× slower on tail-call-heavy code.
  - A direct .NET call while the stack has room: no faster, and bounded by the frame limit, so it breaks the guarantee.
  - LuaJIT's traceback, with no `(tail call)` lines: PUC-Rio is the reference (D-019).
- **Evidence:** `spikes/mini-vm/RESULTS-tailcalls.md`.
  - Million-deep tail chains run in every interpreter variant, every IL tier mode, build-time code and NativeAOT, matching PUC-Rio. This includes yields mid-chain and `pcall` around a chain.
  - On a tail-call state machine: 148 against 250 ms (switch), 145 against 271 (resumable) and 98 against 257 (IL tier).
  - Call-heavy code without tail calls is unchanged in the interpreter. It is 5–7% slower in the IL tier, from checking the outcome after each compiled call. Allocations are unchanged.
- **Revisit if:** M1 can't recover the IL tier's 5–7% (by checking the outcome inline, or by calling callees with no `TAILCALL` directly). Also revisit once varargs or `__call` are implemented, since the spike tested neither.

### D-043 Inline arrays for a thread's fixed buffers, span `params` for host calls
- **Decided:** a thread's fixed-size buffers (native results, yield and resume transfer) are `[InlineArray(16)]` fields of the thread rather than separate arrays, and the host-side call API takes `params ReadOnlySpan<Value>`, so a call with a few arguments builds no array. Varargs keep their place on the value stack; an inline vararg buffer is for M1 to measure once varargs exist.
- **Alternatives:** separate `Value[16]` arrays, as the spike built them (64 B more per coroutine); `params Value[]` (56 B per `Call(fn, a, b)`).
- **Evidence:** `RESULTS-modelling.md`: `coroutine_create` 1,800 → 1,736 B per coroutine, `Call(fn, a, b)` 56 B → 0, with no measurable change in time on `Callbacks`, `CallStyles`, `fib`, `closures` or coroutines. Every test project passes with both layouts, including the conformance corpus on every tier.
- **Revisit if:** the final thread layout makes `MiniUntyped`'s 6–8% slowdown with the flag on repeat (the spike reads it as layout noise).

## Front end (M1)

Decisions made while building `add-lua-front-end`, where the spec was silent or PUC-Rio's behaviour needed a choice.

### D-044 The IR is Lua 5.1's instruction set, and the compiler mirrors PUC-Rio's code generator
- **Decided:** the 38 opcodes of Lua 5.1 in its order and packed encoding (6-bit op, A 8, B and C 9, Bx 18, sBx biased), with `CLOSURE`'s upvalue pseudo-instructions replaced by descriptors on the child prototype. The parser mirrors `lparser.c`'s scoping, upvalue resolution and limit order, and the compiler mirrors `lcode.c`'s expression descriptors, jump lists and constant folding. The parser records the lines PUC-Rio's one pass would have seen (`lastline` snapshots) in the tree, so lines come out the same.
- **Alternatives:** the spike's own instruction set plus what it lacked (design D3 as proposed): every difference from PUC-Rio's bytecode would then need its own oracle.
- **Evidence:** `ListingTests`: the IR of 13 scripts equals `luac5.1 -l -l` exactly (instructions, constants, lines, locals, upvalues), on both builds.
- **Revisit if:** a superinstruction or register-allocation change measures faster; the IR is internal, so it can diverge, with listings re-recorded as expectations of looah's own design rather than PUC-Rio's.
- **Departure (add-luajit-extensions, D-076):** `JMP`'s A field has 5.2's meaning, so A > 0 closes upvalues from register A − 1 before the jump.
  - Only a `goto` that leaves captured locals sets it. The JMP after a test never does, and `IrVerifier` checks that.
  - Code without `goto` compiles exactly as before, and the 13 listings still match `luac5.1`.
- **Seven opcodes more (add-luajit-3-syntax, D-098):** 38 to 44 are the bit operators. 5.1 code has none of them, and a `continue` sets a `JMP`'s A field too.

### D-045 Keep LUA_COMPAT_VARARG's `arg` table
- **Decided:** a vararg function that never mentions `...` gets a local `arg` holding its extra arguments, as PUC-Rio 5.1.5 is built by default (`VarargKind.VarargWithArgTable`). The register is reserved by the front end; the runtime fills it.
- **Alternatives:** drop it, as the 5.1 manual's §7.1 deprecates it (smaller frames, but the official 5.1 suite's `vararg.lua` uses `arg`, and old mods do).
- **Evidence:** luac listings of vararg functions with and without `...` match only with the local present.
- **Revisit if:** LuaJIT compatibility is preferred over PUC-Rio here; LuaJIT doesn't build `arg`.

### D-046 Syntax-level limit calibrated to PUC-Rio 5.1.5's C stack count
- **Decided:** nesting is limited to `LUAI_MAXCCALLS` (200) minus a base of 2 that `loadstring` and the parser's entry use in PUC-Rio, so 198 levels are accepted. The assignment-target limit is `200 − (2 + level)`, as in `restassign`. Chunk names in messages are shortened to `LUA_IDSIZE` 80 as the lexer sees them, and a NUL token is reported without "near".
- **Alternatives:** a clean 200 (the spec's wording): off by two from every recorded "too many syntax levels" message.
- **Evidence:** the 87-script syntax-error corpus and `LimitTests` match PUC-Rio's text exactly at and around each limit.
- **Revisit if:** code loaded from a coroutine or a metamethod (deeper C stack in PUC-Rio) is found to matter; PUC-Rio's limit then depends on the caller, which looah won't copy.

### D-047 Register and jump limits are found after parsing
- **Decided:** "function or expression too complex" and "control structure too long" are raised by the code generator, which runs after the parse. Their message has PUC-Rio's wording, but no "near" token, the line is where the construct's last token ended rather than the current token's, and a syntax error later in the source wins over them. "constant table overflow" has no position in PUC-Rio either, so only the order can differ there. The local, upvalue, assignment and nesting limits are checked in the parser and match PUC-Rio exactly.
- **Alternatives:** record a token snapshot at every emission point, or compile in the same pass as PUC-Rio does: either doubles the parser's bookkeeping, or gives up design D2's tree and the build-time compiler's positions.
- **Evidence:** `LimitTests` records PUC-Rio's messages and asserts the deviation for these cases. They need more than 250 live registers or a jump over 131,071 instructions, which real scripts don't reach.
- **Revisit if:** a host shows these messages to users who compare them with PUC-Rio's, or a test suite checks them.

### D-048 Number literals, hex overflow and `#!`
- **Decided:** `LuaNumber.TryParse` gives the correctly rounded double for decimal and hexadecimal literals, including hex literals past 64 bits (`0xffffffffffffffffff` is the nearest double, not wrapped). It accepts what glibc's `strtod` accepts for Lua's purposes, binary exponents and hex fractions included (`tonumber("0x.8")` is 0.5 in PUC-Rio on Linux), while the lexer splits a numeral exactly as `read_numeral` does, so in source `0x1p4` is 16 but `0x.8` and `0x1P-2` are malformed and `0x1.8` is two tokens, as in PUC-Rio. A first line starting with `#` is not skipped by the compiler: as in PUC-Rio, that belongs to file loading (`luaL_loadfile`), so `loadstring("#!...")` is a syntax error.
  Syntax is checked by looah's code in both builds; for long decimals the `net10.0` build then calls .NET's correctly rounded parser (identical result, much faster than the big-integer path), and `netstandard2.0` uses the exact path.
- **Alternatives:** the spike's 64-bit accumulation (wraps); `double.Parse` on every target (not correctly rounded on .NET Framework, where generators may run).
- **Evidence:** `NumberTests`: 1,000,000 random bit patterns, halfway cases and exact expansions over 700 digits equal .NET 10's correctly rounded parser, and both builds agree bit for bit. The random test found a rounding bug just above the subnormal range that the hand-written cases missed.
- **Revisit if:** a platform's `strtod` behaviour (MSVC rejects hex) is found to matter for compatibility; looah keeps one behaviour everywhere.
- **Changed by add-luajit-extensions (D-076):** the lexer now splits numerals as LuaJIT's does, so `0x1.8p-3`, `0x.8` and `0x1P-2` are literals. Every one of these forms was a syntax error in PUC-Rio.
  - **Binary numerals:** `0b…` is in `LuaNumber.TryParse` (LuaJIT 2.1 proper, commit eb050f9e), so source, `tonumber` and coercion all accept it.
  - **Huge exponents:** they still give `inf` where LuaJIT says "malformed number", because `1e99999999999` is valid 5.1.
  - **The `#` line:** still skipped by file loading only. A byte-order mark is skipped by every loader.
- **Changed by add-luajit-3-syntax (D-098):** underscores in numerals are read in source, not by `tonumber`. File loading keeps a first line that is a line directive, such as `# 12 "file.lua"`.

## Values and strings (M1)

Decisions made while building `add-values-and-strings`. Its measurements for the value layout and string lifetime are under D-009 and D-010.

### D-049 Text to number follows glibc's `strtod`, and every NaN prints as `nan`
- **Decided:** `LuaString.TryParseNumber` (Lua's `tonumber` and string coercion) accepts what PUC-Rio 5.1.5 accepts on Linux, where `luaO_str2d` calls glibc's `strtod`. That is a numeral as `LuaNumber.TryParse` reads it (D-048), or `inf`, `infinity`, `nan` or `nan(chars)` in any case, after an optional sign, with C white space on either side. The text ends at the first zero byte. Number text is `%.14g`, except that every NaN is `nan`.
- **Alternatives:** the 5.1 manual's grammar alone (no `inf`, `nan` or hex fractions). That would make `tonumber` differ from the reference on Linux, where the official suite runs. For a NaN with its sign set, PUC-Rio prints whatever the C library gives, which varies by platform; LuaJIT prints `nan` (lua-values spec).
- **Evidence:** `ToNumberTests` (12,083 strings, 5,561 of them rejected) and `NumberFormatTests` (20,859 numbers: every power of ten and its neighbours, exact ties at the 14th digit, random doubles over the full exponent range). Both were recorded from PUC-Rio 5.1.5 by `tools/record-number-text.lua`, and every result matches.
- **Revisit if:** another platform's reference behaviour comes to matter more than Linux's (D-048).

### D-050 `LuaValue` equality: `==` is Lua's, `Equals` is .NET's
- **Decided:** `==`, `!=` and `RawEquals` are Lua's raw equality, in which NaN isn't equal to itself. `Equals` and `GetHashCode` differ only in treating NaN as equal to NaN, as `double.Equals` does, so a value works as a .NET dictionary key. `LuaString`'s `==` compares content, so that reference equality can't be used on strings by mistake (design D2). The string length limit lives on the engine's string cache and defaults to 256 MiB, so a script that doubles a string gets a catchable "string length overflow" long before an `OutOfMemoryException`, which `pcall` can't catch (engine R4); `add-interpreter` exposes it through `LuaEngineOptions`.
- **Alternatives:** `Equals` following Lua (it would break .NET's reflexivity contract, and a `HashSet` couldn't find a NaN); no `==` on `LuaString` (`==` would then silently compare references).
- **Evidence:** `LuaValueTests.NaN_equals_itself_only_for_dotnet_equality`, and `LuaStringTests`, which run with sharing on and off.
- **Revisit if:** hosts find the split confusing in practice.

## Tables (M1)

Decisions made while building `add-tables`. Its measurements for layouts, shapes and the metamethod cache are under D-021, D-023 and D-038.

### D-051 A host's `new LuaTable()` has no shapes; engine tables share the engine's tree
- **Superseded by D-080:** the public constructors are gone, since such a table's growth would escape the memory budget. Hosts call `LuaEngine.CreateTable`.
- **Decided:** shapes belong to an engine (D-038), but `LuaTable` has a public constructor that hosts can call without one. A table made that way uses the array part and nodes only. The internal constructor takes the engine's `ShapeTree`; `add-interpreter` gives every table a script creates the tree of its engine. Results are the same either way: every table test runs with shapes on and off.
- **Alternatives:** a process-wide default tree (a static that scripts can grow, against engine R9); no public constructor (hosts couldn't build arguments before M3's interop).
- **Evidence:** `TableTests`, `MetatableCacheTests` and the model test, each run with and without a tree.
- **Revisit if:** host-built records turn out to be hot; an engine-level factory can then hand out shaped tables.

### D-052 A shaped table's integer keys go to the array part by Lua's counting rule, else to nodes
- **Decided:** design D1 lets a table hold array items and a shape together. An integer key past the array part of a shaped table is counted against the array part as a rehash would count it; if Lua 5.1's rule ("more than half the slots used") would place the key there, the array grows and the shape stays. Otherwise the table leaves its shape for nodes, for good. So `{ n = 0 }` followed by appends keeps its shape, and a stray `t[1000] = x` doesn't make a huge array.
- **Alternatives:** any non-string key leaves the shape, as in the spike (a counted list like `{ n = 3, 1, 2, 3 }` would lose its shape at the first append); always growing the array (one large index allocates it all).
- **Evidence:** `ShapeTests.Array_items_and_a_shape_live_together` and `Non_string_keys_move_the_table_to_nodes`; borders match PUC-Rio with shapes on.
- **Revisit if:** profiles show the count (a scan of the array part, done only when it would grow) on a hot path.

### D-053 Weak mode is read at `setmetatable`; the handle count exists in Debug builds only
- **Decided:** as design D5 says, `__mode` takes effect when the metatable is set, not at each collection as in PUC-Rio. Writing `__mode` into a metatable already in use changes nothing; setting a metatable with another mode, or none, moves the entries into storage for the new mode and frees the old store's handles at once. Two further differences from PUC-Rio 5.1 are deliberate: a weak-keyed entry's value doesn't keep its key alive (an ephemeron, as in Lua 5.2; in 5.1 such a key is never collected), and a weak-valued table used as a metatable keeps its cached metamethods alive until its next write. The live-handle counter that checks handles are freed is compiled only into Debug builds, so Release pays no interlocked increment per handle; CI runs `WeakTableTests` in Debug as a separate step.
- **Alternatives:** rereading the mode on every access (a branch on every weak-table operation, for a pattern programs don't use); a Release counter (a static the tests read, and a cost on every handle).
- **Evidence:** `WeakTableTests` (each `weak-tables` scenario; handles freed after sweeping and after dropping 100,000 weak tables).
- **Revisit if:** a real program changes `__mode` after `setmetatable`.

### D-054 A removed entry keeps its key until the next rehash
- **Decided:** removing a key leaves a dead node or weak-store entry that still refers to the key, so `next` can continue from it (D-021). The key object stays reachable until a rehash drops the entry. PUC-Rio's collector can free such a key at once. The memory held is bounded by the table's size: inserts reuse dead nodes and rehash when the free list runs out, so a long-lived table keyed by entity tables holds at most one table's worth of dropped entities, not an unbounded number.
- **Alternatives:** clearing the key on removal (breaks `next` from a key just cleared, which `pairs` loops that clear entries rely on); holding dead keys through weak references (an allocation per removal).
- **Evidence:** `TableTests.Clearing_during_traversal_visits_every_key_once_and_empties_the_table`; the review of `add-tables`.
- **Revisit if:** a host needs prompt release, for example an entity table that is cleared and then never written again.

### D-055 Hash flooding is an open question for a spike, not solved in `add-tables`
- **Answered by D-082:** chains are bounded, and an attacked table keeps insertion order, so order stays the same in every run. What follows is the question as it stood.
- **Decided:** string hashes use a fixed seed (values-and-strings D3) so that traversal order is the same in every run, which replays and lockstep games rely on. A script that knows the hash can therefore build many keys with one main position, and each lookup in that table then walks a long chain: quadratic work that one Lua instruction hides. `add-tables` ships without a defence, as PUC-Rio 5.1 does. Bounding it is left to a spike before M2 completes containment (engine R3, R4): candidates are a per-table fallback once a chain passes a length no honest hash reaches (rehash that table's strings with a random seed, giving up deterministic order only for an attacked table), or a seed the host sets through `LuaEngineOptions`.
- **Alternatives:** a random seed per process (loses deterministic order everywhere); capping chain length with an error (an honest program could hit it by bad luck, however rarely).
- **Evidence:** none yet; the security review of `add-values-and-strings` raised it.
- **Revisit if:** the spike lands, or containment tests in M2 need it sooner.

### D-056 Hot paths pass `LuaValue` by value, not `in`
- **Decided:** table lookups and the helpers under them take `LuaValue` by value. A 16-byte struct with two fields is passed in two registers and promoted by the JIT; taking `in` (its address) makes the JIT keep it on the stack, and the mixed-width reads and writes then stall store forwarding. The interpreter's helpers follow the same rule: `in` or `ref` only for a frame slot that is written through.
- **Alternatives:** `in` everywhere, which looks cheaper and isn't (measured below).
- **Evidence:** with the key passed `in`, 1,000 lookups of fractional number keys took 15.0 µs against the spike's 7.2 µs; by value, 5.5 µs. String keys went to 4.9 µs, against 9.9 µs (ShortRun probe on the machine in "How the results were measured"; the full `TableBenchmarks` numbers are under D-021).
- **Revisit if:** a JIT release promotes address-exposed structs.

## Interpreter (M1)

### D-057 `pcall` is a flag on the frame it protects, and levels count it as PUC-Rio's C frame
- **Decided:** as D-025 chose, `pcall` and `xpcall` called from a Lua instruction push no frame of their own. The protected frame carries the flag, and `xpcall`'s handler waits in the slot below it. PUC-Rio has a C frame there, and messages and tracebacks show it. So everything that counts levels counts one more level below each protected frame: `error(msg, 2)` from a function `pcall` called gives no position; `bad argument` says `'?'` for a function `pcall` called; tracebacks print `[C]: in function 'pcall'`. Tail calls count as levels the same way. One helper does the counting (`LuaErrors.WhereLevel`, after `lua_getstack`), and the traceback uses the same walk. When something other than a Lua instruction calls `pcall` (`pcall(pcall, f)`, or a host), it runs as an ordinary .NET function with a nested loop and its own `catch`. That path is rare, and it counts against the nesting limit like any re-entry.
- **Alternatives:** a real frame per `pcall` (a frame push on every protected call, for messages only); levels that skip `pcall` (messages differ from PUC-Rio's).
- **Evidence:** `FixtureTests` (`calls`, `errors`, `tracebacks`), recorded from PUC-Rio 5.1.5; `EngineTests.Pcall_called_from_NET_protects_its_function`.
- **Revisit if:** coroutines (add-coroutines-and-host-calls) need `pcall` across a yield on the .NET path; that path would then need a continuation.

### D-058 Recursion through a Lua metamethod is "stack overflow", not PUC-Rio's "C stack overflow"
- **Decided:** a metamethod written in Lua runs as a frame of the same loop (design D2), so an `__index` function that reads its own missing key recurses on frames, and fails at `MaxCallDepth` with "stack overflow", as the `script-containment` spec states. PUC-Rio calls metamethods through C and fails at its C-call limit (200) with "C stack overflow". This is the one recorded message that differs. Recursion that really nests .NET (a host function calling Lua that calls it back) still gives "C stack overflow", with no position, as PUC-Rio does.
- **Alternatives:** count metamethod frames against the nesting limit to copy the message (it would cap honest metamethod chains at 200 for no safety gain, since they don't use the .NET stack).
- **Evidence:** `ContainmentTests.Recursion_through_index_is_a_stack_overflow_error` (PUC-Rio's own output was checked by hand); `Mutual_recursion_between_NET_and_Lua_is_a_C_stack_overflow` against `string.gsub` recursion in PUC-Rio.
- **Revisit if:** the official suite (M2) tests the message.

### D-059 A host function is named in messages as its caller named it
- **Decided:** `bad argument #n to 'name'` takes the name from the calling instruction, as `luaL_argerror` does (global, local, field, method or upvalue), not from the name the function was created with. A method call doesn't count `self`, and a bad `self` gives `calling 'name' on bad self`. A function called from .NET, by `pcall` or as a metamethod is `'?'`. The created name is used in tracebacks only where the caller doesn't name it.
- **Alternatives:** always the created name (simpler, but every recorded PUC-Rio message through a local or `pcall` would differ).
- **Evidence:** `FixtureTests.errors` (snippets 87–95), `EngineTests.Host_argument_errors_use_PUC_wording`.
- **Revisit if:** hosts find `'?'` unhelpful; a debug option could append the created name.

### D-060 Dead slots are cleared on return and unwind; the loop's own locals may hold a few values
- **Decided:** design D4: returning from a frame clears the slots from the end of its results to the frame's top. A tail call clears what the replaced frame used above the new one, and unwinding clears everything above the protected frame's results. The values a running loop copied into its .NET locals (an operand, a table it indexed) can stay reachable until that loop overwrites them or returns. Each loop holds a bounded handful, and they don't accumulate. So a weak table can see such an object survive one collection that runs while the loop is still on the stack. The cost of clearing is measured under D-024: 4.6% on `fib`, against a 3% target.
- **Alternatives:** clearing at a safepoint before collections (needs a GC callback, and the window between collection and safepoint is the same); nulling the loop's locals after each slow path (a store per slow path, for a bounded effect).
- **Evidence:** `DeadSlotTests`: tables left only in a returned, tail-called, unwound or host-called frame are collected, and with the clearing removed all four fail; the control keeps a live register's table.
- **Revisit if:** a host relies on prompt collection of values a still-running script just dropped. (Revisited by D-065: a collection a script asks for now runs with the loop off the stack.)

### D-061 Host exceptions become Lua errors, except failures of the process
- **Decided:** an exception from a host function, other than a `LuaException`, becomes a Lua error whose value is the exception wrapped in userdata (D-028), and `LuaException.Message` is the exception's message. `OutOfMemoryException`, `InsufficientExecutionStackException` and `AccessViolationException` aren't converted: `pcall` doesn't catch them (types-and-errors R6). Nor are looah's own invariant failures, which are thrown outside host code, such as a host function claiming more results than it pushed.
- **Alternatives:** convert everything (a script could swallow out-of-memory and keep allocating); convert nothing (one bad host function breaks a script's error handling).
- **Evidence:** `EngineTests.A_host_exception_becomes_a_Lua_error_with_the_original_inside`, `An_internal_fault_passes_through_protected_calls`, `Out_of_memory_is_not_caught_by_pcall`.
- **Revisit if:** generated interop (M3) needs its own exception types to pass through.

### D-062 Loading refuses precompiled code with LuaJIT's wording
- **Decided:** source starting with byte 1B is rejected with `chunk: attempt to load a binary chunk`, a `Rejected` result like a syntax error. PUC-Rio 5.1 loads such chunks. Its message for a refused one (from 5.2's mode argument and LuaJIT) is the closest established wording.
- **Alternatives:** an exception (loading reports bad input as a result, types-and-errors R4); 5.2's longer "(mode is 't')" text (there is no mode argument to name yet).
- **Evidence:** `EngineTests.Precompiled_code_is_refused`.
- **Revisit if:** `load` gains a mode argument in the base library.
- **Revisited (add-luajit-extensions, D-076):** `load`, `loadstring` and `loadfile` now take a mode.
  - With no mode, the message stays as decided here, so existing hosts' messages don't change.
  - With a mode, the messages are LuaJIT's, as recorded: "attempt to load chunk with wrong mode" and "cannot load incompatible bytecode".

### D-063 The interpreter's speed gate: two scripts over 10%, with their causes
- **Decided:** add-interpreter's gate was no spike script more than 10% slower than the spike's resumable interpreter, or the cause explained and logged. Five scripts pass clearly. `strings` doesn't, and `tailcalls` is at the edge (1.00× in the final run, 1.10–1.12× in the two before it). Both stay as they are:
  - `strings` (1.60–1.64×): the product's strings are bytes, and every concatenation result goes through the engine's bounded string cache: a hash over every byte, a probe, and a copy into a new `LuaString` (D-010's M1 answer). The spike used .NET `string`, with no cache and no hash. In exchange looah allocates 58% less (2.0 MB against 4.8 MB) and has fewer gen0, gen1 and gen2 collections. Accurate strings and memory that a script can't exhaust are requirements; the speed isn't the gate's to buy back.
  - `tailcalls` (1.00–1.12×; the spike's own run varies by ±6%): each tail call nils the callee's whole frame, as PUC-Rio's `luaD_precall` does, because the compiler leaves out `LOADNIL` for registers at a function's start. It also clears what the replaced frame left above the new one (D-060). The spike cleared only the missing parameters, which is wrong for the full language.
- **Alternatives:** intern strings in a weak table (D-010: slower to create strings, and the cache is already 12% faster on concatenation of distinct strings); skip the frame clear (wrong results for code the compiler emits).
- **Evidence:** `ScriptBenchmarks`, default job, AMD Ryzen 7 8745HS, .NET 10.0.16, SDK 10.0.405, final run, looah's time ÷ the spike's: `closures` 0.88, `fib` 0.81, `loops` 0.96, `nbody` 0.75, `spectral` 0.94, `strings` 1.60, `tailcalls` 1.00. `fib`, `loops` and `tailcalls` allocate nothing. Before `LuaValue.StoreNumber` (D-017), `loops` was 1.31. In the same run, looah's time ÷ the others': Lua-CSharp 0.45–0.79 (faster on every script), MoonSharp 0.04–0.47, and NLua (native Lua through KeraLua's P/Invoke) 1.27–2.50.
- **Corrected by D-083:** most of the gap in `strings` was processor stalls, not the cache. Without them it is 1.09×.
- **Revisit if:** concatenation shows in real scripts; a rope or builder for `..` chains would cut the cache's work on intermediate strings. Or the IL tier (M4) moves the hot path out of the interpreter.

## Base library (M1)

### D-064 `pcall` stays a frame flag, offered to libraries as a public runtime operation
- **Decided:** add-base-library design D2 planned to rebuild `pcall` on the new "call, then continue" operation, so that the standard library uses only what any host can. It keeps D-057's frame-flag protected calls instead, exposed as the public `LuaEngine.CreateProtectedCall(withHandler)`; `LuaLibraries.Base` installs what it returns. host-ports R9 holds, since the operation is public. "Call, then continue" (`LuaCallContext.CallThen`, `CallProtectedThen`, returning `LuaCallContext.Continue`) is the general form, for hosts' own wrappers and for the base functions that call Lua: `print`, `tostring` and `load`. It nests protected calls on frames, with no .NET recursion, and allocates nothing.
- **Alternatives:** `pcall` through a continuation (a host frame per protected call, where the flag costs nothing); keeping `pcall` internal (breaks R9).
- **Evidence:** `ContinuationTests` (10,000 nested protected calls on a 256 KB thread, zero bytes allocated, errors before and after asking); the base corpus in `tests/conformance/base`. `ScriptBenchmarks`, default job, AMD Ryzen 7 8745HS, .NET 10.0.16, looah ÷ the spike: `pcall_ok` 0.86 (4.29 ms against 4.97 ms, nothing allocated), inside the change's 20% gate; `pcall_error` 1.27 (21.7 ms against 17.0 ms; 608 B per error against 512 B, the positioned message and its exception).
- **Limit:** called from a Lua instruction, a protected call is a frame flag. Called from anywhere else (a host function's nested `LuaCallContext.Call`, or the host), it nests a loop, and the nesting counts against `MaxNesting`.
- **Revisit if:** coroutines need `pcall` across a yield on the .NET path (D-057's revisit).

### D-065 A collection a script asks for runs with the interpreter's loop off the .NET stack
- **Decided:** `LuaEngine.Collect()` called while a loop is running (`collectgarbage`, or any host function a script called) only marks the collection as wanted. After the host call returns, the loop clears the calling frame's registers above the call's results, which the Lua 5.1 compiler guarantees are dead temporaries, and leaves `Execute`. `Run` collects, then enters `Execute` again at the same instruction. Called with no loop running, `Collect` collects at once. `NEWTABLE` and `CLOSURE` build their object in a non-inlined helper that writes the register. The script sees no difference: the collection runs before its next instruction.
- **Why:** the JIT doesn't track every local in a method as large as `Execute`, so an untracked local is reported live for the whole method. The last table a script built, or a key it last stored, then survived `collectgarbage()` while the script ran, and its weak-table entry stayed. That is the commonest use of `collectgarbage` in tests and in the official suite (`gc.lua`). D-060 accepted the effect for collections the host runs on its own.
- **Alternatives:** null the loop's locals after each slow path (a store on every path, and it misses temporaries the JIT makes); a smaller `Execute` (no guarantee the JIT tracks everything); collect from inside the host call (measured: the entry stayed).
- **Divergences:** `collectgarbage("step")` collects fully and returns true, because .NET has no incremental step. A loop that waits for true ends at once. The tuning options are accepted and have no effect, `"stop"` included: a weak entry can go at any time. The official suite's runner keeps the userdata that a script makes after `"stop"`, as `gc.lua` counts on them. `count` is the process's managed heap.
- **Evidence:** `CollectionTests` (tables, closures, keys and weak entries the script dropped, `pcall(collect)`, resuming in the right place); `CollectGarbageTests`; `print.lua` in the corpus. Before the change, all the weak-key cases failed.
- **Cost:** one load and test after a host function returns to `CALL` or `TAILCALL`, and a try/finally in `Run` per entry. `ScriptBenchmarks` in the same run as D-064, looah ÷ the spike: `closures` 0.81, `fib` 0.75, `loops` 0.90, `nbody` 0.69, `spectral` 0.82, `strings` 1.54, `tailcalls` 1.04, each within noise of D-063's run or faster.
- **Revisit if:** a script is nested in a host function's nested call (`LuaCallContext.Call`). The outer loop is still on the stack then, and its locals can keep values alive as D-060 describes.

### D-066 `getfenv` and `setfenv` are opt-in, and level 0 can't be changed
- **Decided:** add-base-library D3 put both in the safe set because "a script can reach nothing with them that it doesn't already have". That holds only while every Lua function shares the globals. A host that loads code with an environment of its own (`LuaEngine.Load(…, environment)`), and lets a script reach that code or be called from it, would hand the script that environment through `getfenv(f)` or `getfenv(2)`, and let it replace it. Both now live in `LuaLibraries.Environments`, outside `Base` and `Safe`, as the security review of this change found. `setfenv(0, t)` is refused with PUC-Rio's "cannot change environment" message, because an engine's globals are fixed. `getfenv(0)` and `getfenv` of a .NET function return the globals.
- **The same review:** `load` gathers pieces in one buffer capped at `MaxStringLength`. A reader that never ends gets PUC-Rio's "memory allocation error: block too big" instead of exhausting memory. `print` adds its line's length in `long` and raises the same error past the cap, instead of overflowing or allocating without bound.
- **Alternatives:** allow only environments equal to the caller's (breaks `setfenv(f, a)` followed by `setfenv(f, b)`, and `getfenv(f)` of a function the script set itself); keep them in `Safe` and document the risk (unsafe by default, against host-ports R1).
- **Evidence:** `ReachabilityTests`; `LibraryTests.Environment_functions_are_opened_apart_from_the_safe_set`, `Setfenv_level_zero_is_refused`, `Load_caps_its_source_at_the_string_limit`, `Print_caps_a_line_at_the_string_limit`; `load.lua` in the corpus, run with `Environments` opened.
- **Revisit if:** M2 adds a module system, whose environments may want a safe `getfenv`; or coroutines give threads their own environments.
  - **Answered for threads (D-078):** the official suite tests `setfenv(0, t)`, so threads now have environments. Both functions stay opt-in, and the engine's globals stay fixed.
  - **`load`'s buffer and cap** moved with D-079: the pieces are compiled as they are read, under the same cap.
  - **Answered for the module system (D-074):** `module` sets only the environment of the Lua function that calls it, through the public `TrySetEnvironment`, and never reads one it didn't make, so no safe `getfenv` is needed. Because `module` can still change a host-loaded function's environment if a script hands it over, `LuaLibraries.Package` stays out of `Safe`, as `Environments` does.

## Front end fixes

### D-067 The front end checks the stack, and rejects a chunk when it runs low
- **Decided:** past the first 16 levels, the parser's syntax-level check (D-046) and the code generator's walk of each statement and expression also ask `RuntimeHelpers.TryEnsureSufficientExecutionStack` (`EnsureSufficientExecutionStack`, caught, in the `netstandard2.0` build). Without room, the chunk is rejected as `chunk has too many syntax levels`, PUC-Rio's message for nesting too deep.
- **Why:** the syntax-level cap bounds the depth, not the stack. A level's frames are larger in tier-0 code, which the tests' separately loaded `netstandard2.0` build often still runs, so the deepest nesting PUC-Rio accepts (196 levels of `f(`) sometimes overflowed a 256 KB thread and killed the test process. A host compiling a script on a small thread would have crashed the same way.
- **Divergence:** on a small thread, nesting PUC-Rio accepts may be rejected. .NET answers "no room" while 128 KB remains on 64-bit, so where the cut falls depends on the construct and the JIT tier: on a 256 KB thread, optimised code accepts 196 levels of `repeat`, unary operators or functions but stops 196 levels of `f(`, `if` or `{` about halfway, and tier-0 code stops sooner. The first 16 levels aren't checked, or a thread smaller than the reserve would reject even `return 1`. A thread of 1 MB or more (the default) accepts every depth PUC-Rio does.
- **Alternatives:** an explicit, smaller nesting cap (diverges for every host, not only those on small threads); an explicit work stack in the parser (a rewrite of the recursive-descent parser for a limit hosts rarely meet).
- **Evidence:** `HostileSourceTests.Compiles_or_rejects_on_a_small_stack` (256 KB for every case and 128 KB for the nesting ones, both builds: each compiles or gets a diagnostic), `Shallow_code_compiles_on_a_tiny_stack` (128 KB) and `Matches_PUC_Rio_on_a_usual_stack` (1 MB, the deep cases compile). Five runs in a row of `Looah.Frontend.Tests` pass, where the crash had appeared in about one run in three. A review probe of 196-deep nesting of eleven shapes on threads of 132–260 KB never overflowed.
- **Revisit if:** a host must compile on threads below 1 MB and needs PUC-Rio's full depth.

## Coroutines and host calls (M1)

### D-068 Typed calls are methods on `LuaEngine`; conversions are strict
- **Decided:** add-coroutines-and-host-calls D5 wrote `function.Invoke<T1, …, TResult>(…)`, but a `LuaFunction` doesn't know its engine, and conversions need one (strings go through its cache, host types through its registry). The typed calls are `LuaEngine.Invoke<T1, …, T8, TResult>(LuaValue function, …)`, beside `Call`, taking any callable value (a `__call` table too). Each argument count from 0 to 8 has four forms: no result (`Invoke(f, a, b)`, for side effects), one result, and two or three as value tuples. The forms differ in type-argument count minus argument count, so no two collide, and calls without type arguments infer the no-result form. They run as `Call` does, on `Current`. Each form is a one-line wrapper over four private shapes (none, one, two, three results) generic over an internal argument struct (`Arguments<T1, …>`), so every signature gets its own code with the conversions inlined and nothing boxed. Arguments are converted into locals and only then written into the rented slots, because a host's converter may call Lua and move the stack.
- **Conversions:** `LuaConvert<T>.ToLua`, `TryFromLua` and `IsSupported`. The built-in types are the ones D5 lists, plus `nint`, `nuint`, `decimal`, `char` (a one-character UTF-8 string) and `LuaObject`. Value types are tested with `typeof(T) ==` checks, which fold. Enums and nullable enums use a kind computed once from `Type.IsEnum` and `Type.GetTypeCode`, then `Unsafe.As` to the underlying type (or its nullable) after a size check. Host types use a `LuaConverter<T>` registered with `LuaEngine.RegisterConversion<T>`, which is stored per engine in an array indexed by a per-type static slot. A missing conversion throws `InvalidOperationException` naming the type and `RegisterConversion`, checked for every argument and result type before the engine is entered.
- **Spec gaps decided:** nothing converts across Lua types: no string-to-number or number-to-string coercion, and only booleans convert to `bool`. M3's bindings may want `luaL_check*`'s coercions for script arguments, as a separate mode. nil converts to nullable value types and `LuaValue` only. A reference type fails on nil, since its nullability isn't visible at run time, so an optional table result is read as `LuaValue`. To Lua, a null reference is nil. `long`, `ulong` and `decimal` beyond 2^53 round to the nearest double, as `lua_pushinteger` does. From Lua, `float` rounds but fails past float's range, and `decimal` must read back as the same double. A failed result is a `LuaException`: `result #1 of 'add' is a table where a number was expected`. The function is named by a global holding it (a raw scan of the globals, on the failure path only), else by a .NET function's name, else as `function <chunk:line>` or `main chunk chunk`. A number is shown with its value (`the number 2.5 where a whole number that fits int was expected`).
- **Alternatives:** an engine field on every `LuaFunction` (a word per closure, and every closure-creating path in the interpreter would have to set it); extension methods taking the engine (the same call with the receiver moved); a dictionary keyed by `Type` for the registry (a hash lookup per conversion of a host type).
- **Evidence:** `InvokeTests` (18) and `ConversionTests` (26). Calling `add` with two doubles for a double 1000 times after warm-up allocates 0 bytes, and so do a four-argument, three-result signature with an enum and a nullable enum, and the conversions alone. The NativeAOT harness publishes with no warnings, and its 12 typed checks print the same as under the JIT. NativeAOT binary size, linux-x64: 2,191,784 bytes before, 2,311,448 after (+119,664 B, 5.5%, for the conversions, the call paths and the harness's 12 checks). A probe adding 10 more typical signatures added 24,816 B, about 2.5 KB per signature.
- **Revisit if:** M3's generated bindings need another call shape (a span of results, or results written to `out` parameters), or a host's signature count makes the 2.5 KB each matter.

### D-069 Coroutines as built: nested resumes, a shared exit flag, and yields everywhere but across .NET
- **Decided:**
  - A resume runs the coroutine's loop as a nested .NET call, counted toward `MaxNesting` (design D1). Past the limit, the resume fails with "C stack overflow" and the coroutine stays suspended, as PUC-Rio's `lua_resume` does.
  - A yield is a request a .NET function returns, like `CallThen` (add-base-library D2). When the interpreter starts it, the function's frame keeps its continuation and the slot the resume's values go to. The thread is marked as yielding, and `LuaEngine.Interrupted` is set. Every loop on the coroutine leaves at its next host-call return, leaving the stack as it is. This is the flag D-065's collection exit already tested, so a call instruction still tests one field. The next resume runs the continuation, then the frames below.
  - A yield is refused only on the main thread, and while .NET code on the coroutine waits for Lua: a per-thread count of `CallAt` entries (design D2). That covers host functions calling `ctx.Call`, metamethods run from .NET code, and error handlers. So an `xpcall` handler can't yield, and its failed yield gives "error in error handling".
  - The message is "attempt to yield across a .NET call boundary" (the spec's wording), where PUC-Rio says "attempt to yield across metamethod/C-call boundary". Scripts recorded from PUC-Rio don't depend on either.
  - `ctx.Yield(values, then)` drops design D3's state argument. Values pushed before the yield stay on the frame and carry the state, as with `CallThen`. A state object would box, or cost every frame a field.
  - `coroutine.create` and `wrap` accept .NET functions (D2), but keep PUC-Rio's "Lua function expected" for other values.
  - `LuaEngine.Call`, `TryCall` and `ctx.Call` run on the thread running now, so a call made inside a coroutine belongs to it. Before, they always used the main thread.
  - Thread reuse (D4, D-040) lives in the runtime, as `LuaEngine.CreateCoroutineFunction`, which `coroutine.wrap` returns. A dead wrap forgets its thread. The thread is reused unless code read `LuaCallContext.Thread` while it ran, which is the only way a wrap thread becomes a Lua or .NET value (`coroutine.running`).
- **Alternatives:** one loop switching threads (design D1's alternative); a separate yield flag tested after every host call (a second load on the call path); a public "return this thread" API for StdLib's `wrap` (a host could recycle a thread it still holds).
- **Evidence:**
  - `CoroutineTests` (17 cases, including the same script with and without a yield in each of 35 metamethod and iterator calls); `YieldingFunctionTests`; `ThreadReuseTests`; `CoroutineMemoryTests`, with 925 B per suspended coroutine against the 2 KB budget, and no added threads.
  - `tests/conformance/coroutines/library.lua` and `tailcalls/coroutines.lua` match PUC-Rio.
  - A warm resume and yield, through `coroutine.resume` and through a wrap, allocates nothing.
  - `ScriptBenchmarks` `coroutines` (10,000 resumes, then 100 wraps of 100 yields; default job, AMD Ryzen 7 8745HS,
    .NET 10.0.16; `docs/benchmarks/m1.md`):
    - **Time:** looah 2.54 ms. Against that, the spike took 2.12 ms (looah is 1.19x slower), NLua 1.45 ms (1.75x),
      Lua-CSharp 4.77 ms (0.53x) and MoonSharp 30.7 ms (0.08x).
    - **Allocation:** looah 25,600 B, 256 B per wrap with the threads reused. The spike allocated 201,600 B and
      Lua-CSharp 121,720 B.
    - **The cost against the spike** is the nested `Run` per resume, the price of this design over the one-loop
      alternative.
- **Revisit if:** a script needs a yield inside an error handler or a .NET metamethod; or the IL tier (M4) needs a cheaper way out than returning to `Run`.

### D-070 Frame workload budgets as measured in M1
- **Decided:** `FrameWorkloadTests` holds each frame to a budget:
  - `particles` 152,000 B (D-041's 152 B per record; measured 136,000);
  - `ai` 2,150 B (D-041's 2.1 KB; measured 2,115);
  - `ui` 37,500 B (the spike's 37,427; measured 17,122);
  - `events` 13,200 B (measured 13,096). D-041 gave no number: the spike measured 12,584. The difference is the product's closures, which carry an environment and an upvalue array.
  - A host-to-Lua call allocates 0 B.
  - The checksums after 300 frames equal PUC-Rio's.
- **Alternatives:** the spike's numbers as exact budgets (they measured a different table and closure layout).
- **Evidence:** `FrameWorkloadTests` (100 frames after 200 warm-up frames, `GC.GetAllocatedBytesForCurrentThread`).
- **Revisit if:** closures or tables change size.

## String library (M2)

### D-071 The string library as built: the pattern budget, indexing from .NET, and a sampled format corpus
- **Decided:**
  - **`MaxPatternSteps` defaults to 100 million**, add-string-library D2's provisional figure.
    - The design's rule (100 times the largest honest call) gives about 15 million. But `gsub` takes one to two steps per subject byte, so 15 million would refuse an honest `gsub` over about 10 MB. 100 million allows about 50–80 MB per call and takes about 225 ms.
    - A host that allows strings near the 256 MB limit should raise it too.
  - **The matcher** (D1):
    - Its backtrack stack starts at 64 entries and doubles up to 2^18 entries; past that the call fails with "pattern too complex".
    - It shrinks back after a call that grew it past 2^16, even when the call fails.
    - Capture opens and closes push an undo record only when something could backtrack to them.
    - The stack is shared by nested calls, because a match never calls Lua: `gsub` reads its captures before it calls a replacement.
  - **PUC-Rio 5.1.5 quirks kept:**
    - a pattern ends at its first zero byte;
    - a malformed pattern raises its error only when matching reaches the bad part;
    - a `%` at the end of a replacement adds a zero byte;
    - a back-reference to a position capture never matches;
    - `gsub` checks argument 4 before argument 3;
    - `gfind` is the same function as `gmatch`.
  - **`LuaCallContext.Index(value, key)` is new public runtime API:** indexing through `__index`, with the interpreter's own helper (`LuaOps.Index`).
    - `gsub`'s table replacement needs `lua_gettable`. The runtime had no public indexing with metamethods, and copying the rules into StdLib would write them twice (engine R2).
    - A function metamethod runs as a nested call.
  - **`format`:**
    - .NET 10's `"E"` and `"F"` formats are exact and round half to even, so `%e` and `%f` need no correction for ties.
    - `%g`'s choice of style, its trailing zeros, `#`, padding and signs are written in StdLib. One glibc quirk is kept: with `#`, a `%g` that rounds up to 10^P keeps no fraction digits (`%#g` of 999999.5 is `1.e+06`).
    - Integer conversions give what gcc's x86-64 casts give (`%x` of NaN is `8000000000000000`).
    - Every NaN prints as `nan`, where glibc prints `0/0` as `-nan`. This is the same as `tostring` (D-049), and it is the only difference from PUC-Rio's output.
  - **The format property test samples:**
    - The design's million random doubles at every precision would be hundreds of megabytes of recorded output. Instead, 12,810 doubles are recorded: boundaries, ties, every power of two, the powers of ten and their neighbours, and 8,000 doubles from a deterministic generator.
    - Each value is checked at every precision from 0 to 99 (27 precisions for the powers), as a digest per value: about 2.9 million conversions, from 1.1 MB of fixtures. The full text is kept for 18 values, so a failure shows the expected output.
    - `tools/record-format-fixtures.sh` re-records the fixtures from lua5.1.
- **Alternatives:**
  - a 15-million step default, which refuses honest `gsub` over a few megabytes;
  - a copy of the `__index` rules in StdLib (the patterns agent's first version);
  - committing full text for every conversion (hundreds of MB).
- **Evidence:**
  - **Step counts:** the largest single call takes 66 steps in the conformance scripts and 33 in `PatternTests`. 100,000 `a?` items take 100,001 steps. The deliberately expensive raised-budget test takes 12,582,911. Synthetic `gsub`, log-parser, template and scan workloads over 64 KB take 77k–147k.
  - **Differential fuzzing:** about 140,000 random `find`, `match`, `gsub` and `gmatch` cases, error messages included, gave the same results as lua5.1 (not committed).
  - **Tests:** `PatternTests`, `PatternContainmentTests`, `PatternAllocationTests`, `FormatPropertyTests`, and `AllocationTests` (zero bytes for warm `byte`, `len`, `sub`, `upper`, short `rep`, plain and capture-less `find`/`match`, and short `format` results); `tests/conformance/string/*.lua`.
- **Benchmarks:** `StringBenchmarks` (since renamed `LibraryBenchmarks`), a full default job, run on an AMD Ryzen 7 8745HS with .NET 10.0.16. Each figure is looah's time ÷ the other engine's.

  | Script | looah | NLua | Lua-CSharp | MoonSharp | looah allocates |
  |---|---|---|---|---|---|
  | `str_gsub` | 2.57 ms | 1.48 | 0.58 | 0.30 | 131 KB, the two 64 KB results |
  | `str_gmatch` | 1.34 ms | 1.34 | 0.64 | 0.16 | 304 B, the iterators |
  | `str_format` | 4.49 ms | 0.89 | 1.02 | 0.10 | 78 B per result, each a new short string |
  | `str_method` | 7.08 ms | 1.73 | 0.66 | 0.40 | 104 B per `upper`, since 43 bytes is past the cache |

  - **Where looah is slower:** than NLua on every script except `format`, and than Lua-CSharp only on `format`, by 2%, within noise.
  - **Open question 1, settled:** the pattern workloads are within 1.5 times NLua (gsub 1.48, gmatch 1.34), so patterns stay interpreted.
  - **Open question 3, settled:** copying a 64 KB result out of the scratch buffer is one `memcpy` of a few microseconds, under 1% of `str_gsub`. So no direct-write string API is added.
  - **Why `str_method` is the slowest against NLua:** each call through the string metatable runs a .NET host call, and `upper` allocates a long string.
- **Revisit if:** the official suite's `pm.lua` or `strings.lua` (add-official-test-suite) needs more steps; a host reports an honest pattern refused; or the benchmarks (add-string-library 5.3) show the matcher needs compiling or a literal-prefix fast path.

### D-072 The table and math libraries as built: LuaJIT's generator, per-comparison fast sort, and platform math kept
- **Decided:**
  - **The generator is LuaJIT 2.1's, exactly** (add-table-and-math-libraries open question 1).
    - `LuaRandom` is L'Ecuyer's four-component Tausworthe generator, written from the paper, with LuaJIT's mapping from a seed and to a double. `lib_math.c` was read only for the seed constants and their order.
    - 1,000 values plus range draws were recorded from `luajit` 2.1.1761786044 for no seed and for 0, 1, 42, −1.5, 2^53, 0.25 and −1e300. All eight blocks match bit for bit (`RandomSequenceTests`, fixture recorded by `tools/record-luajit-random.sh`). The xoshiro256** fallback isn't needed.
  - **`RandomSeed` defaults to 0** (open question 2): LuaJIT's unseeded state is `randomseed(0)`'s, since the "none" and "0" blocks are identical.
  - **Every NaN seeds as x86-64's 0/0** (`0xFFF8…`). LuaJIT seeds from the NaN's bits, and ARM64's 0/0 is `0x7FF8…`, so without this the sequence would depend on the platform.
  - **`RestoreState` refuses an impossible state** (one whose component would stick at zero, e.g. 32 zero bytes) with `ArgumentException` and leaves the generator unchanged. That is an addition to the design's D7.
  - **Transcendental functions stay `System.Math`** (open question 3). No portable implementation is added now.
    - **Exact on every platform:** abs, ceil, floor, sqrt, fmod, ldexp, frexp, modf, min, max, deg, rad and random. `nbody` and `spectral` use only `sqrt`, so they are bit-identical everywhere already, and the task's "benchmark them with both" would measure nothing. A microbenchmark replaced it.
    - **Can differ in the last bit between C libraries:** sin, cos, tan, their inverses, the hyperbolic functions, exp, log, log10 and pow. pow backs `^` too, and the front end folds constant `^` with `Math.Pow`, so compiled output can depend on the compiling machine.
    - **How often:** a throwaway managed fdlibm-style prototype (under 1 ulp, not correctly rounded) against glibc over 2 million inputs differed in the last bit for 3.1% of sin and cos inputs, 9.7% of exp and 0.19% of log, never by more than 1 ulp. Lockstep across platforms would desync on `System.Math`.
    - **Cost**, a full BenchmarkDotNet job per call (Ryzen 7 8745HS, .NET 10.0.16): sin 6.9 → 8.1 ns (1.17×), cos 6.8 → 7.2 ns (1.06×), exp 3.7 → 4.0 ns (1.06×), log 2.8 → 4.2 ns (1.50×). A correctly rounded version (CORE-MATH-like) was not built; about 2× glibc is an estimate from its published figures, not a measurement.
    - **Why not now:** the cost is small, but nothing in M2 needs it and it must cover `^` and the front end's folding through one helper every tier uses (engine R2). It becomes an opt-in engine option (e.g. a portable-math mode) when a lockstep host asks, or with the IL tier, whose folding must agree.
  - **`sort`'s fast path is per comparison, not a pre-scan** (D2 as built). Two numbers or two strings compare inline; any other pair goes to the new public `LuaCallContext.LessThan`, which compares numbers and strings the same way before it looks at a metatable. Every comparison gets the general path's answer, and there is no scan.
  - **`LuaCallContext.LessThan(a, b)`** is new public runtime API, as `Index` was for `gsub` (D-071): `sort` must compare with `__lt` without reaching runtime internals (host-ports R9).
  - **host-ports R9 now lets `Looah.StdLib` expose its internals to `Looah.StdLib.Tests`, and to nothing else** (the user's decision, for test coverage). The rule's point is that the library reaches no runtime internals, since a host's own library can't either, and a test hook doesn't change that. `LayerTests` checks that the runtime still exposes nothing to the library and that the library's only `InternalsVisibleTo` is its tests.
    - The hook is `SortProbe`: with one, `sort` wraps its order in a counting `Counted<TOrder>` struct, and `GeneralOnly` swaps the inline order for one that sends every pair through `LessThan`. Without a probe the orders run bare, so production sorts pay nothing for it.
    - `SortDifferentialTests` compares the inline path, the general path and a Lua comparator on 10,000 random arrays: the same order, error and comparison count on all three.
  - **`insert` below zero moves only the keys present.** PUC-Rio shifts one key at a time, so `table.insert(t, -2^31, v)` takes about 2 billion steps (about 20 s) inside one host call, which nothing can interrupt. looah collects the integer keys in `pos..0`, clears and moves them, with PUC-Rio's result (recorded in `table/functions.lua`) at the table's size in cost.
  - **`concat` formats each number twice, on the stack,** once to measure and once to write, so it can refuse a bad value or an oversized result before building anything (D4). It uses the new public `LuaEngine.FormatNumber` (tostring's `%.14g` into a span, with `MaxNumberLength`), so neither pass creates a string or touches the string cache; the first version went through `ToText` twice.
  - **Left for later** (from review): `sort`'s inline number and string comparison repeats `LuaOps.LessThan`'s fast part. The general fix splits `LuaOps.LessThan` into an inlined fast part and a cold rest, which the interpreter's `LT` shares, and needs a before-and-after benchmark (engine R14). A `LuaTable.RawSet(int, …)` fast path and an array-part move for `insert`/`remove` are runtime changes that would help `tbl_build`.
  - **The table library has its own `StringState` per engine:** the string library's is private to its installation.
- **Divergences:**
  - **From PUC-Rio:**
    - `random`'s sequence is LuaJIT's rather than the C library's `rand()`, and `randomseed` keeps the seed's fraction (5.1 truncates it to an integer).
    - `sort` with an inconsistent comparator that would run past the range raises "invalid order function for sorting", where 5.1.5 can complete and write outside the range (`table.sort({5,5,5,1,5,5}, function(a, b) return a <= b end)` loses `t[5]` and writes `t[7]`). LuaJIT 2.1 raises here, as looah does, so the design's "both references agree" holds only for consistent comparators.
  - **From LuaJIT:** `randomseed()` without an argument raises "number expected, got no value", where LuaJIT seeds from entropy. `random` raises "interval is empty" and truncates non-integer bounds, as 5.1 does, while LuaJIT does neither. With integer bounds within 32 bits, the values are identical.
- **5.1.5 details found by recording:** `atan2`, `fmod`/`mod`, `ldexp` and `pow` check their second argument first, because gcc evaluates the C call's arguments right to left. `math.mod` is the same function as `math.fmod`.
- **Benchmarks:** `LibraryBenchmarks`, a full default job (BenchmarkDotNet 0.15.8, AMD Ryzen 7 8745HS, Ubuntu 26.04, .NET 10.0.16). Each figure is looah's time ÷ the other engine's.

  | Script | looah | NLua | Lua-CSharp | MoonSharp | looah allocates |
  |---|---|---|---|---|---|
  | `tbl_sort` | 62.8 ms | 0.90 | 0.81 | 0.14 | 9.4 MB, the script's 100,000 strings and 20,000 records; `sort` itself allocates nothing |
  | `tbl_build` | 12.7 ms | 1.27 | 0.77 | 0.009 | 2.8 MB, the script's tables and the joined strings |

  Before `concat` formatted numbers on the stack, `tbl_build` took 15.8 ms and allocated 4.9 MB (1.57 × NLua). The string scripts, re-run in the same job, are within 3% of D-071's figures. `ScriptBenchmarks` now opens `LuaLibraries.Math` (through `Safe`) instead of a hand-made `math` table, and `check` shows every engine agreeing on every script.
  - **Where looah is slower:** than NLua on `tbl_build`. Each `insert`, `remove` and `concat` is a .NET host call, as `str_method`'s calls are (D-071).
- **Proof:** the whole suite passes (1,419 tests), the corpus runs `language/strings.lua`, `language/lua51.lua` and `tables/traversal.lua`, and the NativeAOT harness prints what the JIT prints, with no warnings.
- **Revisit if:** a lockstep host needs portable math; the official suite's `sort.lua` or `math.lua` (add-official-test-suite) disagrees; or `tbl_build` matters enough to make host calls cheaper.

### D-073 The io and os libraries as built: a component walk for links, glibc's modes, and an exit that unwinds
- **Decided:**
  - **`LuaFolder` walks the path one component at a time** instead of calling `ResolveLinkTarget(returnFinalTarget: true)` (add-host-libraries D3 as built).
    - It starts from the root's real path and follows each symbolic link or junction it meets, including links inside link targets. It applies `..` after a link physically, as the kernel does. Up to 40 links are followed (Linux's `MAXSYMLINKS`), and past that it fails with `ELOOP`.
    - `ResolveLinkTarget` resolves only the last component, and only if it exists. A link in a parent, or a dangling link a create would follow, slipped past it.
    - A Windows junction's `\??\X:\` target is taken as a drive path, and `\??\UNC\` as `\\`. Any other NT-namespace target is refused.
    - Names compare ordinally (`LuaPath.IsWithin`), so on a case-insensitive file system a differently cased root is refused, which is the safe direction.
    - `Remove` and `Rename` act on a final link itself, as C does, but its target must be inside too.
  - **Every refusal is `nil, "<path>: path not allowed", 13`** (`EACCES`), whether the policy or a link refused it. A script can't tell them apart.
  - **Links that stay inside the root are followed** (open question 1), so a host can link an asset folder into a mod's root.
  - **The race between check and open stays open** (open question 2). Only a program other than the script can create a link, and `docs/embedding.md` says not to point a `LuaFolder` at a folder another untrusted program can write to.
    - **Closing it would take P/Invoke.** On Linux, `openat2` with `RESOLVE_BENEATH | RESOLVE_NO_MAGICLINKS` (kernel 5.6 and later) does it in one call. macOS needs `openat(O_NOFOLLOW)` per component, and Windows needs `FILE_FLAG_OPEN_REPARSE_POINT` with a handle-relative walk.
    - **What the walk costs:** about 0.85 µs per component under the root, against about 4.6 µs to open and close a file (throwaway Stopwatch loop, 100,000 iterations, tmpfs; not a decision benchmark). That is 20–60% on an open one to three levels deep.
    - **Revisit:** when a host shares a mod folder with other writers.
  - **Ports report stream failures as `IOException` with a POSIX `HResult`.** A code from 1 to 133 is that error number, and any other `IOException` is `EIO`. `LuaMemoryFileSystem` uses this for a full capacity (`ENOSPC`), and a host's archive-backed port can do the same.
  - **`LuaMemoryFileSystem` has a capacity,** 64 MiB by default. Without one, a script could seek far past the end, write a byte, and make the host allocate the hole. The io quota (`MaxBytesWritten`) counts the holes a seek leaves, for the same reason.
  - **Modes follow glibc's `fopen`, not D4's "invalid mode".** 5.1.5's `io.open` passes the mode string to `fopen` unchecked, so a bad mode is `nil, "<path>: Invalid argument", 22`. `x` makes a create exclusive, and glibc's leniency (`rt`, `rw` and trailing letters it ignores) is kept. All of this was recorded from PUC-Rio.
  - **`a+` reads from the start,** as glibc's does. In both append modes the io library seeks to the end before each write, so a port's stream need not append by itself.
  - **Reading a file opened only for writing gives `nil, "Bad file descriptor", 9`**, and so does writing one opened only for reading. D8 said a Lua error; 5.1.5 returns the C library's failure (recorded).
  - **Lines keep their zero bytes.** 5.1.5's `fgets` loop cuts a line at a zero byte (fixed in 5.2), and LuaJIT keeps them. Keeping them is the useful behaviour, and no 5.1 script relies on the cut.
  - **Handles have no `__gc` until M3** (D-031; built in D-097). A replaced default file, or an `io.lines` loop left unfinished, stays open until the engine is disposed. `MaxOpenFiles` (64 by default) bounds how many. After `Dispose`, `io.open` and `io.tmpfile` give "Bad file descriptor", so nothing can be opened that no one would close.
  - **A script's file count on disk is the host's to bound** (the user's decision, from review). `MaxBytesWritten` counts bytes and holes, not files, so a script with a writable `LuaFolder` can create files with `io.open` and `os.tmpname` until the volume runs out of entries, and they survive `Dispose`. `docs/embedding.md` says to use a volume with a quota, clear the folder, or pass `ReadOnly`. A per-engine creation limit would need a counter that the io library and the os files piece share. `LuaMemoryFileSystem` charges each entry and its name against its capacity, so it has no such gap.
  - **New public API, from review and simplification:**
    - `LuaEngine.TryParseNumber(ReadOnlySpan<byte>, out double)`, so `read("*n")` parses without making a Lua string (host-ports R9).
    - `LuaIoResult.FromException(Exception)`, one mapping from a stream's exception to a POSIX number for every port. A Windows full disk during a write is now `ENOSPC`, not `EIO`.
    - `LuaFileModes`, extension members on `LuaFileMode` (`CanRead`, `CanWrite`, `Appends`, `Creates`, `Truncates`): each mode's meaning in one place.
    - `LuaMemoryFileSystem.EntryOverhead` and `EntrySize(path)`: every file and directory costs 256 bytes plus twice its path's length against the capacity, and `Used` counts them. Before this fix, empty files with long names cost nothing: a script held about 413 MB with `Used == 0`.
    - `LuaIoResult.FileTooLarge` (27). On Linux, `FileStream` reports `EFBIG` as `ArgumentOutOfRangeException`. io's write, flush, close and seek treat that as `nil, "File too large", 27`, and so does a memory write past what an array can hold. A seek to 2^45 still succeeds, where PUC-Rio's `lseek` gives `EINVAL`: `FileStream` makes no syscall there, so the failure comes at the write.
  - **Disposing drops a script file's stream failure,** as PUC-Rio's `io_gc` ignores `fclose`'s result. Without that, a file the script left open could make `LuaEngine.Dispose` throw at the host. A port bug (any exception other than an IO one) is still rethrown.
  - **`"wx"` probes for the file with a read open,** and only "not found" or "not a directory" lets the create go on. Anything else is `EEXIST`, so a write-only file is no longer emptied.
  - **`LuaFolder` renames directories as `rename(2)` does:** onto an empty directory it replaces it (deleting it first, so not atomically), onto a non-empty one it gives `ENOTEMPTY` 39, onto a file `ENOTDIR` 20, and into its own subdirectory `EINVAL` 22. All checked against lua5.1.
  - **Messages name the path up to its first zero byte** in io and os alike, as liolib's `%s` does (`io.open("ab\0cd")` gives `ab: …`, recorded from PUC-Rio).
  - **`LuaEngine` is `IDisposable`, with `Own(IDisposable)`.** It disposes what it owns in reverse order, each once, keeps going past one that throws, and then rethrows the first exception. `Own` after `Dispose` throws `ObjectDisposedException`.
  - **`LuaExitException` is not a `LuaException`.** `Interpreter.IsHostError` excludes it, as it does out-of-memory, so `pcall`, `xpcall` and coroutines pass it to the host, and the engine stays usable.
  - **`ILuaProcess.Execute` returns the exit code, and the os library returns the wait status.** That is the code × 256, as PUC-Rio's raw `system()` result is on Linux; −1 (no shell) stays −1. `os.execute()` returns the port's answer unchanged. Converting in the library makes every platform's result the same.
  - **The os clock piece:**
    - `os.clock` is the clock's elapsed time since the piece was opened, not CPU time, so it pauses with a game's clock (D5).
    - `strftime` runs per conversion, so glibc's flags such as `%-d` print as a bad conversion does.
    - `mktime`'s memory of the last offset, which picks between two candidate times at a transition, is per engine. glibc's is per process. Within one script, the results are the same.
    - `os.date`'s result is capped by `MaxStringLength`.
- **Divergences from PUC-Rio:**
  - `os.tmpname` returns the port's relative path (`.tmp/lua_1`), not `/tmp/lua_XXXXXX`.
  - `os.setlocale` knows only the C locale. `""` returns `"C"` where PUC-Rio gives the environment's locale, and other names return nil.
  - `%Z` comes from .NET's zone names. Australia/Lord_Howe gives `LHDT` where glibc gives `+11`, and the names depend on the UI culture. A host can pass a `TimeZoneInfo` whose names are the abbreviations it wants (tested).
  - America/New_York before 1883-11-18 is −04:57:00, because .NET rounds local mean time to the minute; glibc gives −04:56:02. That range is left out of the corpus.
  - A path the policy refuses, including one with a zero byte, fails where PUC-Rio would touch the real file system.
- **The recorder runs each script in an empty temporary directory,** with `TZ` from a `-- tz:` header (UTC by default) and `LOOAH_CONFORMANCE=1` set. The runner gives the same script a memory file system, a fixed clock at 2026-01-01 in that zone, that one environment variable, and a process that reports a shell. Re-recording the 37 earlier scripts changed nothing.
- **Checked against glibc:** both 2026 New York transitions, every minute of the skipped and repeated hours with `isdst` nil, false and true, and years up to 10000. A throwaway differential over Europe/London, Lord_Howe and Asia/Kolkata for 2025–2027 matched in 31,104 lines, apart from Lord_Howe's `%Z`.
- **CI gains a `windows` job** for the path policy, junctions and line endings. It first ran on this change's PR.
- **Proof:** the whole suite passes, and the NativeAOT harness prints what the JIT prints for the io and os scripts over a memory file system and a fixed clock, with no trim or AOT warnings (2,727,048 B).
- **Revisit if:** a host shares a mod folder with other writers (close the race with `openat2` and its kin), or a host needs locales or exact zone abbreviations.

### D-074 Test hosts run without concurrent GC, so zero-byte allocation tests are exact
- **Problem:** zero-byte and budgeted allocation tests (testing R5) failed now and then, by 72–8,168 bytes, in tests nothing had changed. Locally that was 3 of 20 full runs, and CI failed for it on main twice and on #40's first run, on Linux and Windows. testing R8 forbids retries, so it needed a cause.
- **Cause:**
  - **Not an allocation:** the bytes come from background (concurrent) gen2 GCs. Their pauses retire every thread's allocation context. `GC.GetAllocatedBytesForCurrentThread` then jumps by up to one 8 KB allocation quantum, the context's unused rest as we read it, though the measured code allocated nothing.
  - **Evidence:**
    - Interpreter instrumented per instruction: each jump fell between two instructions, whatever they were, an empty loop included.
    - Every jump came with `GC.GetTotalPauseDuration` rising by 288–3,000 µs while `GC.CollectionCount(0)` stayed the same, which is a background GC's pause.
    - A console program without xUnit or looah reproduced it under background GCs. With blocking gen2 GCs, or `DOTNET_gcConcurrent=0`, the count stayed exact.
  - **Why earlier checks missed it:** they made only gen0 GCs, which are blocking.
  - **Ruled out:** JIT tiering, PGO and OSR, the cast cache, event listeners and the synchronization context.
- **Decided:** `tests/Directory.Build.props` sets `<ConcurrentGarbageCollection>false</ConcurrentGarbageCollection>` for every test project. testing R5 says why.
  - Product code and hosts keep whatever GC mode they choose; only the measuring changes.
  - There is no retry and no measuring helper: with only blocking GCs the count is exact.
  - **Proof:** 30 full runs in a row were green on Linux, against 3 failures in 20 before (logs under the task cache). CI's Windows job confirms it on this PR.
  - **Rejected:**
    - Tiered compilation off: it still failed.
    - A retry that passes on any zero: testing R8 forbids it.
- **Revisit if:** a test needs concurrent GC itself, or BenchmarkDotNet's allocation column shows the same noise. That column comes from a separate process, which this change doesn't touch.

### D-075 debug, package and hooks: a generic loop pair, host hooks, and where 5.1 was silent
- **Problem:** add-debug-and-package-libraries left three questions open, and building `debug` and `package` turned up places where the design and 5.1's manual say nothing.
- **Open question 1, the hook loop: the generic pair (`Execute<HooksOff>` and `Execute<HooksOn>`).** The single loop was to be kept only if it stayed within 2% on every script.
  - **How it was measured:** `ScriptBenchmarks`, looah only, on a Ryzen 7 8745HS under Ubuntu and .NET 10. It ran once with a full job per variant, and then in three interleaved rounds (main, single, generic, `--job medium`, pinned to one core). Other work shared the machine, with load averages from 0.1 to 12, so generic against main serves as the noise estimate.
  - **Interleaved rounds, best of three, against main:**
    - Generic: −1.3% to +2.7% on every script but `strings`, which was +4.8% and noisy in all three variants.
    - Single: slower on 12 of 14 scripts: `frame_events` +6.4%, `tailcalls` +6.3%, `frame_particles` +4.8%, `frame_ai` +4.4%, and 2.0–3.3% on five more.
  - **The full jobs** ran in sequence with main under the heaviest load, so they don't compare well with main. Single against generic agrees with the rounds, though: `frame_events` +6.9% (sd 0.7%) and `tailcalls` +3.5%.
  - **NativeAOT harness size:** main 2,792,888 B, generic 2,821,560 B (+28,672, +1.0%), single 2,801,080 B.
  - **Decided:** single fails the 2% bar in every data set, by more than the noise, on the same scripts each time, so the generic pair stays and the single variant is removed. The raw logs are under the task cache (`bench-hooks/`).
  - **The cost:** a second instantiation of the loop.
  - **How it works:** a thread with no hook runs `HooksOff`, whose hook tests fold away. `SetHook` makes the running loop leave and re-enter in the other form. A test checks that a thread whose hook is cleared returns to the unhooked loop and allocates nothing.
- **Open question 2, a host instruction budget: in M2, through the public hook API.** The host calls `LuaThread.SetHook(function, LuaHookMask.Count, count)` and needs no `debug` library. `docs/embedding.md` shows the sample, and it runs as a test.
  - **Inheritance:** a hook the host sets (`inherited: true`, the default) is inherited by every coroutine created after it, recycled `wrap` threads included, so a script can't escape a budget by running in a coroutine. One `debug.sethook` sets is not inherited, as in PUC-Rio.
  - **One countdown across coroutines:** a coroutine that inherited the resumer's count hook (same function, mask and count, both `inherited`) takes the resumer's countdown when resumed and hands it back when it yields, returns or fails. This happens in `Coroutines.Resume` only, so the loop is unchanged. Without it each coroutine started a fresh countdown, and `while true do coroutine.wrap(function() for i = 1, 999000 do end end)() end` under a 1,000,000 budget ran about 1.6·10^11 instructions before the hook first fired. PUC resets the count per thread (`lua_newthread`); looah keeps that for `debug.sethook` hooks, which aren't passed on.
  - **A hook runs at the limits:** while a hook runs it may use a small reserve beyond `MaxNesting` (4 levels), `MaxCallDepth` (8 frames) and `MaxStackSlots` (320 slots), `LuaEngine.HookNestingReserve` and the rest. Without it, a script that recursed to the deepest frame or nesting level that fits and then spun inside `pcall` made every count event a catchable "stack overflow", and the host's budget never ran. The reserve stays bounded, because a hook never runs inside itself (`InHook`). After a hook returns, the frames and slots it grew into are given back, so the script's own limits are as they were. An error leaving the hook gives the frames back when its frames are dropped, and may leave up to 320 stack slots of slack. PUC needs no reserve for a C hook, which runs with no `CallInfo`. A Lua hook there fails with "C stack overflow" at the C-call limit; in looah it gets the reserve too.
  - **When a change takes effect:** a hook set by a .NET function takes effect when that function returns, also when it continues with `CallThen` and when it is a metamethod. The loop tests `Interrupted` after a host call or metamethod returns. In the unhooked form those are the paths off the plain Lua-to-Lua path: `CallOther` pushing a frame, a continuation finishing, and the slow paths of the table, arithmetic, comparison, length and concatenation opcodes (the `AfterSlow` label). Only a change between no hook and some hook makes the loops leave: the hooked form reads the mask, count and function live, so a budget hook that re-arms itself costs no re-entry.
  - **Threads:** `SetHook` must be called on the thread that drives the engine (engine R8), before or between calls, or from a .NET function or hook the script runs. It is not a watchdog that another OS thread can use: its fields aren't synchronised, and the unhooked loop never reads them. A host that wants a time limit sets a count hook before the run and checks its clock there.
  - **`xpcall`'s handler runs with hooks on:** otherwise a handler that loops forever would escape the budget.
- **Hook events, against PUC-Rio 5.1.5:**
  - **A test and its jump are one instruction.** The JMP after EQ, LT, LE, TEST and TESTSET (and after a comparison metamethod) is taken inside the test, as PUC's opcodes take it, so it isn't counted or traced. Only the hooked loop does this; the unhooked loop still runs the JMP, which is the same jump. A count of 1 over `for i = 1, 10 do if i > 5 then x = i end end` gives PUC's 33; it gave 38.
  - **A generic `for` with a Lua iterator** gives a line event for the loop's line on every step, as PUC's does. The step stores the jump target as the frame's pc, which hid the jump back from the line test; `LuaThread.TracePc` keeps TFORLOOP's pc for the next trace, as PUC's `savedpc`.
  - **`debug.gethook`** reports the function after `sethook(f, "", 0)` and the count as given (`sethook(f, "c", -5)` gives -5), as PUC's does. `LuaThread.GetHook` reports them the same way.
  - **A tail call's "call" event** comes after the frame was replaced, so during it level 2 is the callee and the replaced function is gone. In PUC the hook runs inside `luaD_precall`, before `OP_TAILCALL` moves the frame down, so level 3 is still the function being replaced. Kept: replacing the frame first is what keeps tail calls from growing the stack (D-042).
- **Open question 3, a safe `require`: not now.** `Package` stays out of `Safe`, because every loader but `preload` needs a module source from the host anyway. A `Require` without `module` and `seeall` can be split out if a host asks for it.
- **Debug, where 5.1 was silent or looah differs:**
  - **The entry level:** the main thread has one .NET level below its bottom frame, standing for the host, as PUC's `pmain` C frame does. From a main chunk, `getinfo(2)` is a C record and `getinfo(3)` is nil, as in PUC. `getfenv(2)` there gives the globals, and `setfenv(2, t)` fails with "cannot change environment"; PUC succeeds there.
  - **Negative levels** act as lost tail calls, as `lua_getstack` treats them. `traceback(msg, -k)` prints k "(tail call): ?" lines, capped at 100 (engine R4); PUC has no cap.
  - **Traceback truncation counts absolute levels,** as `db_errorfb` does. An error's `LuaTraceback` is the view an `xpcall` handler gets (offset 1), so it is unchanged. A coroutine's traceback no longer ends in `[C]: ?`, because in PUC nothing is below a coroutine's function.
  - **`pcall` and `xpcall` levels have no function** (`getinfo(n, 'f').func` is nil; PUC gives the function). `xpcall`'s handler overwrites the slot that would say it, and keeping it would cost a `CallInfo` field on the hot path.
  - **.NET frames have no locals (since D-078, they show their arguments) and .NET functions no upvalues:** PUC shows a C frame's slots as `(*temporary)`, and its `ipairs`, `pairs` and `gmatch` have C upvalues.
  - **Environments:** only Lua functions (and, since D-078, threads) have environments that can be changed. `debug.getfenv` of a userdata is nil, and `debug.setfenv` on a .NET function fails. PUC gives the globals and succeeds.
  - **`getinfo` refuses a `>` option given with a level:** in PUC that form reads an arbitrary stack value; the probe crashed `lua5.1`.
  - **`debug.setlocal` can't write an unnamed temporary** and returns nil. PUC allows it, but a script could then overwrite a register the interpreter is about to use as a table (`SETLIST`), and the fault escaped `pcall`. A temporary can still be read.
  - **`debug.traceback` with a message** is refused with "string length overflow" the moment it would pass `MaxStringLength`, as the string library's results are (`StringState`).
  - **`debug.traceback` from a coroutine** reads the thread through `LuaCallContext.Traceback`, which leaves a `wrap` thread reusable (design D4).
- **Package and file loading, where 5.1 was silent or looah differs:**
  - **Fixtures:** `<script>.files/` beside a conformance script holds its files, and `<script>.stdin` its standard input. The recorder and the runner both honour them, and neither is a script.
  - **Overrides** are source bytes by module name, compiled with chunk name `=name`. A syntax error reads `error loading module 'ai' from override:` and then the diagnostic, following the file form's wording.
  - **A template candidate the path policy refuses** is listed as `no file '../x.lua'`, and the source is never asked for it.
  - **`package.loaded`** gets the libraries already open when `Package` is opened, so it is opened last (documented). Libraries opened after it aren't added.
  - **Raw writes:** `module` and the `findtable` walk write raw, where 5.1 honours `__newindex`. That differs only if the globals or a script's table has `__newindex`. Reads honour `__index`.
  - **`loadfile()` with no standard input** returns nil and "cannot open stdin: No such file or directory".
  - **Yielding:** `dofile` and `require` may yield, as in LuaJIT; PUC 5.1 raises the C-call boundary error.
  - **One file loader:** `loadfile`, `dofile` and `require`'s Lua loader share `ChunkFiles`: one read capped at `MaxStringLength` + 1 bytes, `luaL_loadfile`'s `#` first-line skip and its binary check. A module file starting with `#!` now loads, as in PUC; it failed with a syntax error.
  - **Size limits:**
    - A file or module longer than `MaxStringLength` fails with "memory allocation error: block too big". `ILuaModuleSource.TryRead` takes a `maxLength`, so a source never reads a whole oversized file (a public API change).
    - `require`'s "not found" message and each `package.path` candidate are capped by the same limit before they grow.
    - Every message `require` and `module` build is too, through the library's `StringState`: one that would pass the limit (a module name and a "not found" list each near it) is "string length overflow" rather than a string over the limit.
  - **`seeall` refuses a module whose metatable is protected** (`__metatable` set), where PUC replaces it. Otherwise a module could have a protected metatable taken over.
  - **Directories:** opening one reads as `cannot read d: Is a directory`, and a refused `loadfile` path as `cannot open ../x.lua: path not allowed`.
- **New public API:**
  - **Runtime:**
    - `LuaCallLevel` gains `What`, `Source`, `ShortSource`, `CurrentLine`, `LineDefined`, `LastLineDefined`, `UpvalueCount`, `Name`, `NameWhat`, `GetName` (both names for the cost of one), `GetLocal` and `SetLocal`.
    - `LuaThread.GetLevel`.
    - `LuaFunction` gains `What`, `Source`, `LineDefined`, `InstructionLines`, `UpvalueCount`, `GetUpvalue` and `SetUpvalue`.
    - `LuaEngine.Traceback(thread, message, level)`, `LuaCallContext.Traceback(message, level)` and `LuaEngine.MainThread`.
    - Hooks: `LuaThread.SetHook(function, mask, count, inherited)`, `GetHook()`, the same two on `LuaCallContext`, `LuaHookMask` and `LuaHook`.
  - **StdLib:**
    - `ILuaModuleSource`, `LuaModuleSources.FromFileSystem` and `FromDictionary` (bytes or strings), and `LuaPackageOptions.Overrides`.
    - `LuaPath.TryNormalize(string, out string?)`, beside the byte form.
    - `LuaLibraries.Package(source, options)`, `LuaLibraries.FileLoading(files, io)` and `LuaLibraries.Debug`.
- **Proof:**
  - The whole suite passes.
  - The 17 new scripts under `tests/conformance/{debug,package,files}`, recorded from PUC-Rio 5.1.5, match on every tier, as does the corpus's `-- needs: debug` script.
  - The NativeAOT harness prints what the JIT prints, with no trim or AOT warnings.
- **Revisit if:**
  - a dedicated-core machine puts the single loop within 2% (simpler code);
  - M3's scheduler wants budgets per script rather than per thread;
  - a host asks for `require` without `module`;
  - a script needs `pcall`'s function from `getinfo`;
  - a host needs a watchdog from another OS thread: a volatile `LuaEngine.RequestInterrupt()` tested at backward jumps in both forms, benchmarked against the 2% bar;
  - the libraries' open order starts to bite: an engine-owned `loaded` table that every library's `Install` fills, so `Package` needn't be opened last (left out here: it reaches into every library);
  - a profiler host calls `getinfo` per event: Lua-string `Source` and `ShortSource` on `LuaFunction` and `LuaCallLevel`, made once per proto, would make `'S'` allocate nothing;
  - the loop is benchmarked again for its own sake: a combined `EnterLua<THooks>` for the push-and-call-hook pairs, the hook fields as one struct, separate flags for each reason `Interrupted` is set (collection, yield, hook change), and the `Interrupted` read in the host-iterator step. Each touches the unhooked loop, so each needs a `ScriptBenchmarks` run;
  - M4 brings build-time compiled modules: `TryCompiledModule` is their seam, a stub until then.

### D-076 LuaJIT 2.1's extensions: the pinned reference, what follows LuaJIT, and what stays PUC-Rio
- **Problem:** add-luajit-extensions adds LuaJIT 2.1's default extensions: syntax, `goto`, `bit`, and the library additions. Its open questions needed a pinned build to answer, and the recordings contradicted the design in a few places.
- **The reference (open question 1):** vanilla LuaJIT, commit b82d612 on `v2.1`, built with default options (D-019).
  - Recording it showed that 40 of the 64 PUC-Rio scripts print something different under LuaJIT.
  - Three of them use listed extensions, and their lines moved into recorded `luajit/` scripts. The others were changed to avoid the behaviour: `%q` written by a 5.1 helper, getinfo showing only 5.1's fields.
  - The other 37 differ only on things LuaJIT's extensions page doesn't list, mostly argument-error wording and removed 5.1 functions. Those stay PUC-Rio's.
- **Open question 2, binary literals: in.** `0b101` comes from LuaJIT 2.1 proper (commit eb050f9e, 2015), through the scanner that the lexer and `tonumber` share. So source, `tonumber` and coercion all accept it (D-048).
- **Open question 3, `table.new` as a field: yes.** The recording shows `require "table.new"` sets `table.new`, and `table.clear` likewise.
- **Open question 4, the LuaJIT 3.0 backports: on by default, and a follow-up change.** Since commit a2ce8114 (2026-07-20), LuaJIT 2.1 parses:
  - bit operators;
  - `!`, `&&`, `||` and `!=`;
  - `?:`, `?.` and `??`;
  - compound assignment;
  - `continue` and `const`;
  - short function expressions;
  - underscores in numbers;
  - semicolons anywhere;
  - line directives.

  They only make former syntax errors valid, and no 5.1 corpus script changes meaning. They are a large front-end addition, so a later change adds them, as the design proposed. (Added in M3: D-098.)
- **Where the recordings overruled the design:**
  - **`bit` is in `package.loaded`, not `package.preload`,** like the other standard libraries.
  - **`math.log(x, base)`:** `log2(x) * (1 / log2(base))` for every base, not `Log10` for base 10.
  - **`table.move` is raw** (no `__index` or `__newindex`), truncates keys, and copies backwards when the ranges overlap.
  - **`loadstring` and `load` are two functions** that behave alike (`loadstring == load` is false), so the base-library requirement says "behaves as".
  - **`%a` and `%A`** are recorded across 19 formats and 23 values, since C libraries differ.
  - **NaN:** a NaN under `format`'s `+` flag prints `nan`, following LuaJIT's listed "canonicalize NaN and ±Inf". Everything else already printed `nan` (D-049).
- **Front end:**
  - **`goto`:** follows LuaJIT 2.1's 5.2 rules, with messages recorded:
    - the duplicate check covers only the current block;
    - a trailing label takes its block's level, except before `until`;
    - jumps into a local's scope are reported when the label is parsed.
  - **A `goto` that leaves captured locals** compiles to `JMP` with A set (D-044).
  - **A `break` after a label closes by what the whole block captures.** Without labels, code after the `break` can't have run yet, so only captures before it count. A `goto` back to a label can run the `break` after a closure that comes later in the source. So once a function has a label, its breaks use the finished blocks' captures (`luajit/goto/breaks.lua`).
  - **`goto` and labels resolve in near-linear work.** Each function indexes them by name, and a pending `goto` passes the blocks it leaves by path compression. Scanning the lists instead took time quadratic in the source, which a script chooses (engine R4). LuaJIT scans, and caps the lists together with its variables at 65,476 entries. looah has no cap, since the source's length already bounds the work.
  - **Names:** bytes 128–255 are name characters. The IR keeps a name as its UTF-8 decoding, with each byte outside valid UTF-8 mapped one-to-one into U+DC80–U+DCFF, so the bytes survive. Run-time errors, the `debug` library and tracebacks give Lua those bytes (`luajit/debug/names.lua`). .NET strings, such as `LuaCallLevel.Name` and `LuaTraceback`'s text, hold the mapped form, and `LuaEngine.CreateNameString` turns it back.
  - **Escapes and tokens:**
    - `\x`, `\z` and `\u{}` follow LuaJIT, malformed forms included.
    - `\q` (the character itself) and `\256` (escape too large) stay 5.1's: LuaJIT's rejections aren't listed, and changing them would reject valid 5.1 code.
    - `::` is always one token.
- **Libraries, where 5.1 was silent or looah differs:**
  - **`table.move` is bounded by its tables' entries, not by its range.**
    - It copies element by element while that pays. Each nil source spends one of 1,024 credits and each value earns one, so a dense range costs what the plain loop costs.
    - When the credits run out, or the range leaves the 32-bit keys, it works from the entries that exist: list the ones to copy, clear the target's in range, write the list. Only then does it allocate. The result is the same as copying element by element (`TableMoveTests` compares the two on random ranges).
    - One key read for 2^20 targets or more (a source position outside the 32-bit range) raises "table overflow". LuaJIT raises it at 2^26.
    - LuaJIT loops instead, which it can afford: its `table.move` is bytecode, so a count hook still fires inside it. looah's is one .NET call that no hook can interrupt, so looping over `table.move(t, 1, 1/0, 1)` would stall the host past its budget (engine R4, D-075).
  - **`table.new` presizes** to at most 2^20 array and 2^16 hash slots (engine R4). Lua can't observe this.
  - **`coroutine.isyieldable`** is looah's own yield test, so it is false inside a `__tostring` called by `tostring()`, where LuaJIT's is true.
  - **`load`:**
    - A reader's binary chunk is refused once its 12-byte header is read, as in LuaJIT (D-079).
    - A non-table `env` is ignored, as in LuaJIT.
  - **`package.searchpath`** reads a candidate through `ILuaModuleSource.TryRead`, capped at `MaxStringLength`, to learn that it exists.
  - **`debug`:**
    - `upvalueid` and `upvaluejoin` on a .NET function fail, because .NET functions have no upvalues (D-075).
    - namewhat `"metamethod"` appears in `getinfo` only; error messages and tracebacks keep PUC-Rio's names.
  - **`os.exit(code, close)`** passes `close` to the host in `LuaExitException.Close`. The library never disposes the engine itself.
  - **Wording kept from PUC-Rio:** argument errors for `format`'s missing value, a closed file's `lines` and `xpcall`'s checks. LuaJIT's caller-position prefix on argument errors also stays out. None of these is a listed extension.
- **The `JMP` cost: none we can measure.** `ScriptBenchmarks`, looah only, in three interleaved rounds against main (`--job medium`, pinned to one core, Ryzen 7 8745HS, Ubuntu, .NET 10). Other work shared the machine, so the figures compare BenchmarkDotNet's medians, best of three.
  - `loops` is −0.4%, and no script is more than 1.7% slower (`tailcalls`), which is inside the ±3% noise D-075 measured the same way.
  - **Alternative:** a `CLOSE` before a plain `JMP`, which leaves the interpreter alone. A `goto continue` out of a block with captured locals would then pay an extra instruction on every iteration, for no gain elsewhere.
- **NativeAOT harness size:** 2,887,624 B (linux-x64), with no publish warnings and output equal to the JIT's.
- **Breaking for 5.1 code (`!`):** each of these follows a listed extension.
  - `"\x41"` is `A`.
  - `%q` escapes control characters as LuaJIT does.
  - `load("src")` loads a string.
  - `assert(false, nil)` raises nil.
  - A file's `lines` returns one nil at the end, and `read("x")` is an invalid format.
- **New public API:**
  - **Runtime:**
    - `LuaTable.Clear()` and `LuaCallContext.IsYieldable`.
    - `LuaEngine.CreateNameString`.
    - `LuaExitException(int, bool close = false)`, in place of the constructor with only a code, and `.Close`.
    - `LuaFunction.ParameterCount`, `IsVararg`, `GetParameterName`, `GetUpvalueIdentity` and `JoinUpvalue`.
    - `LuaCallLevel.ParameterCount` and `IsVararg`, and negative (vararg) indexes for `GetLocal` and `SetLocal`.
  - **StdLib:** `LuaLibraries.Bit`, which is in `Safe`.
- **Revisit if:**
  - **The 3.0 backports:** a host's mods start using them (the follow-up change).
  - **Syntax-error bytes:** a host shows syntax errors containing bytes outside UTF-8. `LuaLoadResult.Rejected` passes on a .NET string, so those bytes become U+FFFD; carrying bytes there is a Runtime API change. The same goes for chunk names, which are .NET strings: `loadstring`'s default one, made from the source, loses such bytes.
  - **`LuaEngine.Load`:** a host needs a mode, or loads large strings often enough to want a public `LuaString.AsMemory`. Both are Runtime API additions, and `load` copies the string until then.
  - **Registering a library:** the engine owns `package.loaded` (D-075's follow-up). One registration helper then serves every library, and replaces the lookup by which the table and package libraries add `table.new` to `package.preload`.
  - **A `#` first line:** skipping it stays with file loading. Moving it into the lexer would change `loadstring("#…")` (D-048).
  - **The numeral scan's order of tests:** a lexer benchmark shows it matters. It tests for letters before digits; none has been run.
  - **`searchpath` cost:** it reads large modules. Add an optional `Exists` to `ILuaModuleSource`.
  - **LuaJIT's argument-error wording:** a test suite or host compares it.
  - **Re-pinning:** LuaJIT moves on. Re-pinning to a newer commit is its own change, with the whole corpus re-recorded and reviewed.

## Official test suite and closing M2

### D-077 The official 5.1 suite: how it runs, and what is skipped
- **Decided:** each file `all.lua` runs is a test of its own per tier. `official-skips.txt` lists the lines that can never pass, with a hash, a category and a reason. Files that a bug stops go in a separate list, `official-known-failures.txt`, whose tests fail once the file passes or stops at another line, so a bug never looks like a skip. That list is empty when a milestone closes.
- **Where the suite differs from what the design expected:**
  - No file of the 5.1 archive reads `_U`; that advice is for later suites. The runner sets it anyway. 5.1's own switch is `_soft`, which shortens tests, and it isn't set.
  - The runner also checks the results `all.lua` expects from `attrib`, `locals`, `events`, `verybig`, `calls` and `big`.
  - It leaves out two parts of `all.lua`: sending every file through `string.dump` (D-062), and a userdata whose `__gc` remakes itself (D-031).
  - `checktable.lua`'s users aren't skipped. Without `testC` it defines a stub, and they pass.
  - PUC-Rio's own `lua5.1` fails `main.lua` and `big.lua` on 64-bit Linux, so "PUC-Rio passes it" has to be checked per line.
- **Skips that needed a judgement:**
  - `db.lua:237` and `243` write a temporary, which D-075 refuses for containment. They are `limit`.
  - `closure.lua:26-29` polls a weak entry in a tight loop until a collection clears it. The loop's own .NET locals can hold what it read last (D-060), so it may never end. A real script that waits this way would hang too.
- **Result:** all 19 files that aren't skipped whole pass on the interpreter tier. Triage found seven bugs, none in the interpreter loop (D-078, D-079).
- **Evidence:** `OfficialSuiteTests`, `SkipListTests`, `SuiteManifestTests`.
- **M3 (D-097):** the lines skipped for `__gc` run now, in `gc.lua` and `files.lua`.
- **Revisit if:** a new tier fails a file the interpreter passes.

### D-078 Threads have environments, .NET frames show their arguments, and failed coroutines keep their stack
- **Problem:** `locals.lua`, `closure.lua` and `db.lua` test three things D-066 and D-075 had left out.
- **A thread's environment** is the default for what a script loads on that thread (`load`, `loadstring`, `loadfile`, `dofile`, `require`), and what level 0 of `getfenv` and `setfenv` names. A new coroutine copies its creator's.
  - `LuaEngine.Globals`, functions already loaded and the host's own `LuaEngine.Load` never change, so a script can't redirect the host.
  - The main thread keeps its environment between host calls. If a host runs several scripts on one engine, one script's `setfenv(0, t)` affects what the next one loads, as in PUC-Rio (documented in `embedding.md`).
  - **Divergence:** in PUC-Rio, C functions use the thread's environment too: `print` looks up `tostring` there, and `module` and `package.seeall` treat it as the globals. looah's keep using `Globals`.
- **A .NET frame shows its own arguments,** read-only, as `(*temporary)`. PUC-Rio shows the whole C stack and lets a script write to it. looah's library functions may keep objects there that no script should reach.
- **A coroutine that a Lua error ended keeps its frames,** so `debug.traceback(co)` works.
  - What it holds is bounded by what a suspended coroutine of the same depth would. Slots above the live frames are cleared, and arrays that grew are trimmed, though never below a new coroutine's sizes, since `wrap` reuses threads.
  - Its captured variables stay shared with the closures using them, as in PUC-Rio, so a closure that escapes it keeps the stack alive.
  - A `wrap` thread no script can see drops everything when it dies.
- **Known gap:** when the error came from a callback that .NET code called (`gsub`, `sort`, `tostring`), the traceback starts at that .NET function. PUC-Rio also shows the callback. The frames are dropped while the error passes through .NET, before the resume sees it. The message still has its position.
- **New public API:** `LuaThread.Environment` and `LuaCallContext.ThreadEnvironment` (which leaves a `wrap` thread reusable).
- **Evidence:** `debug/{thread_env,host_frames,dead}` and `package/thread_env` in the corpus; `CoroutineMemoryTests`, `ThreadReuseTests`, `DebugLibraryTests`. The zero-allocation tests for resume and yield are unchanged.
- **Revisit if:** a host needs the callback's frames in a dead coroutine's traceback. `Interpreter.RunOuterHandler` could copy them when nothing on the coroutine catches the error.

### D-079 `load` compiles as it reads; `setvbuf` flushes; `gcinfo` and `newproxy` join `Base`
- **`load` with a reader function** compiles while it reads and asks for nothing after the first syntax error, as `calls.lua` tests. The lexer has a subclass that asks a delegate for more at the end of what it holds.
  - The reader is a nested call, so a yield in it fails and `load` returns nil and the message, as in PUC-Rio. looah allowed it before.
  - Errors the reader raises go through the handler of the `xpcall` around `load`, as in PUC-Rio.
  - An empty first piece is asked for twice, as in PUC-Rio. A byte-order mark is skipped only if the first piece holds all of it, as in LuaJIT.
  - The source is still capped at `MaxStringLength`, but its syntax tree now grows while it is read. With a 16 MB cap, an endless reader giving `x=1 ` peaked at about 1 GB. `loadstring` of a string that long already cost as much. The memory budget has to cover compiling.
  - **Alternative:** compile what has been read each time it doubles. It needs no front-end change, but it reads past the error and passes the suite only because the error is at the second piece.
- **`file:setvbuf`:** `"no"` flushes the port's stream after each write and `"line"` after each line. A failed flush is the write's failure. The size is ignored. `ILuaFileSystem.Open` now says that `Flush` must make writes visible to the file's other streams.
- **`gcinfo` and `newproxy` (add-official-test-suite D4): added,** because `gc.lua` and `events.lua` use them outside skipped lines. `gcinfo()` is the process's heap in whole KB (D-065). `newproxy(p)` shares only a metatable that `newproxy(true)` made, which each engine records weakly, so nothing grows (engine R4). A proxy's `__gc` runs since D-097.
- **New public API:** `LuaSourceReader`, `LuaEngine.Load(LuaSourceReader, …)` and `LuaCallContext.CaughtValue`.
- **Evidence:** `base/{load-pieces,newproxy}`, `debug/load-reader`, `io/setvbuf` and `luajit/base/load-pieces` in the corpus; `PieceTests`, `LoadReaderTests` (endless, failing and re-entrant readers, on 256 KB threads too), `ReachabilityTests`. Compiling a string allocates what it did before.

### D-080 A memory budget measured by tracing
- **Decided:** an engine charges what its scripts allocate against `LuaEngineOptions.MaxMemory`, 256 MB by default (add-official-test-suite's open question 1). When the charges run out, it traces what its scripts can reach and starts again from that size. It raises "not enough memory" only if the allocation still doesn't fit. The trace frees nothing, so what it misses costs accuracy, not safety.
- **What it doesn't bound:** an engine can pass the limit by an eighth between traces, and garbage .NET hasn't collected comes on top. Scripts hitting a 256 MB limit 20 times in a loop took a process to 1.5 GB. With .NET's heap limit at 700 MB, the five attacks tried still ended cleanly. A host that needs a hard bound on the process sets both (`embedding.md`).
- **Alternatives (design D5), at 64 MB:**

  | Strategy | Attacks contained | Honest high-churn programs passed |
  |---|---|---|
  | A budget per period, reset by the host | 32 of 32 | 0 of 7 |
  | Recount after a .NET collection | 32 of 32 | 2 of 7, and it depends on collector settings |
  | The same, forgetting small charges | no, held up to 260 MB | 2 of 7 |
  | **Trace** | 32 of 32 | 7 of 7 |

  Caps per object can't bound many small objects (argued, not built). A slack of a quarter instead of an eighth would halve the tracing near the limit and double the excess.
- **Weak tables depend on the collector.** A weak key's value counts until .NET has collected the key, since a value that leads to its own key is never freed (D-081). Before a refusal that such values could prevent, the engine forces one full collection and measures again, at most once per eighth of the limit charged (since D-090 a quick one first, and a full one per sixteenth). `AllowCollect = false` turns that off, at the price of false refusals. What still varies between runs:
  - when a refusal comes in an engine whose weak tables grow or hold values under dead keys. Without weak tables, it comes at the same allocation every time;
  - a dead chain loses one link per collection, so nearly all of it still counts.
- **Time near the limit:** each measurement comes out of a count hook's countdown, so an instruction budget sees it. A script's own count hook then runs early for a while. A pure allocation loop took about twice as long with 75% of the budget live.
- **Speed:** the first version made `fib` 9 to 17% slower and `closures` about 10%. Against the commit before the budget, `fib`, `closures`, `coroutines` and `frame_events` are now within 1% or faster; `nbody` is 3.3% slower and `frame_ui` 3.9% (medians of three to six interleaved medium-job rounds, noise about 3%). `nbody`'s gap vanishes with PGO, tiering or on-stack replacement off, so it is most likely how the JIT lays out `Execute`. `frame_ui`'s wasn't investigated. Two rules come from it:
  - a method with a `try` that `Execute` calls is `NoInlining`, since inlining one keeps the loop's variables out of registers;
  - open upvalues stay a linked list, as an array of them per thread was slower.
- **A trace's marks** are kept where they cost nothing, so they wrap around: a closure's after 128 traces (the spare last element of its upvalue array), a string's after 255. An object last visited exactly that many traces ago, and unreachable in all those since, can be missed by one measurement.
- **Compiling** is bounded by a weight per token, since the front end is pure and holds a tree no root shows. Every piece a reader gives counts, the first included, and so does a message that quotes a long token.
- **Refusals inside one operation:** a change of `__mode` builds the new storage beside the old one with ordinary charges, then swaps it in. `table.insert`, `table.remove` and a sparse `table.move` add the keys they lack before they clear any. They also look at the entries, and not at each position, where a table has few of them: keys at powers of two make a border of 2^29. A refusal then leaves the table as it was. **Not covered:** `table.move`'s element-by-element loop may stop part-way, as LuaJIT's does, whose `table.move` is such a loop in Lua. What it overwrote can't be brought back without a copy, or a look at every target first, which each ordinary move would pay for.
- **Names a script chooses** are charged where a message repeats them, from 256 bytes. A traceback can't be refused, so it cuts a function's name to 256 bytes and `...`. **Divergence:** PUC-Rio shows it whole.
- **The default** is a judgement: the largest file of the official suite holds 32 MB at its peak and the frame workloads 0.3 MB.
- **Consequences:**
  - Every script-driven allocation is charged before it happens, and .NET state holding Lua values reports it through `ILuaMemoryHolder` (engine R4).
  - A path longer than 32,767 bytes is refused as "path not allowed".
  - With the opt-in `debug` library, a script can make `upvalueid`'s ids keep themselves alive. The budget still holds, but the host must then drop the engine.
- **New public API:** `LuaEngineOptions.MaxMemory`; `LuaEngine.ChargeMemory`, `AddMemoryHolder` and `MeasureMemory`; `ILuaMemoryHolder`; `LuaMemoryMeter`; `LuaPath.MaxLength`. **Removed:** `LuaTable`'s public constructors.
- **Evidence:** `MemoryBudgetTests`, `WeakBudgetTests`, `MemoryAttackTests`, `MemoryLayoutTests` (the size of each type, under NativeAOT too). The spike's probe is in history at 04f805a. A trace took 13 ms per million objects.
- **Revisit if:** a host needs budgets per script rather than per engine, or M3's userdata holds large .NET objects the engine can't see.

### D-081 Weak keys hold their values strongly, as Lua 5.1 does; no dependent handles
- **Decided:** an entry with a weak key holds its value until the key dies, as in PUC-Rio 5.1 and LuaJIT, so a value that leads to its own key keeps the entry. This replaces D-024's ephemerons.
  - Weak tables use weak handles only. `DependentHandle` and `ConditionalWeakTable` are banned in `src/`, and `tostring`'s ids, `newproxy` and `debug.upvalueid` no longer use them.
  - A `WeakSweeper` per engine drops the values of dead keys: all of them in `Collect`, and otherwise at most 32 slots per weak-table write, in a pass that starts after a full collection. An entry whose value died keeps its key while the key is alive, so a traversal can go on from it.
  - The weak handles are short: they give nothing once .NET finds the object dead. A long one could give back a table whose finalizer had freed its handles. Only a key that is a userdata with a finalizer has a long one (§2.10.2, D-097).
- **Why:** a script could hang the host. A chain of 10,000 entries (`hold[k] = n; k = n`) stopped the process for 15 s inside a collection, where no hook or budget reaches (engine R4). .NET resolves dependent handles by rescanning every one in the process until nothing changes, and its 16-slot mark queue makes a chain cost about 16 scans per link. Insertion order, splitting the chain over tables, the generation and server mode don't change that. 5.1 has no ephemerons, so its programs can't rely on them.
- **Alternatives:**
  - at most 64 ephemerons per engine: 0.4 ms worst pause, but which entries are ephemerons depends on insertion order;
  - an error at a limit: breaks big object maps that 5.1 runs;
  - ordering the handles: no effect with .NET's default collector;
  - values stored on their keys: 8 B per object, and leaks 5.1 doesn't have;
  - no sweeper: a table filled once would keep dead keys' values for ever.
- **Evidence:** `tables/weak-chains`, recorded from PUC-Rio; `gc.lua:161` of the official suite, no longer skipped; `WeakSweepTests` and `UpvalueIdsTests`, which count work rather than time; `spikes/weak-chains`. A 4,000-link chain took about 1,600 ms per full collection before and 0.2 ms after; 200,000 links take 10 ms. A weak-key cache whose keys die runs about 11% slower; the other weak-table scripts measured are within 4%. The NativeAOT harness's output equals the JIT's.
- **Consequences:** an engine that writes no weak table and never calls `Collect` keeps dead keys' values.
- **Not measured:** background collections. The attempts to induce one ran as blocking collections.
- **Revisit if:** 5.2 semantics are added, which include ephemerons, and .NET resolves dependent handles in linear time; or a script gets long uninterruptible work from switching a big table's `__mode` back and forth, which copies every entry each time.

### D-082 Colliding keys: a bounded chain, then insertion order and a keyed hash
- **Decided:** a chain in a table's nodes holds at most 32 keys. An insert that would pass that makes the table *keyed*: its entries are kept in insertion order and found through buckets of a hash keyed by .NET's per-process secret. Every other table keeps the fixed hash. This answers D-055.
  - Order never depends on the secret, so it is the same in every process, for attacked tables too.
  - A dead node leaves its chain before it is reused. Otherwise chains that are each short enough can be joined without limit.
  - Weak tables always keep insertion order, chained from buckets, with the same bound and second hash.
  - Shapes and pinned constants are only shared as an optimisation: past 32 in a chain, or 32 probes, a table uses nodes and a constant isn't shared.
  - The front end's names and constants, and `debug.upvalueid`'s map, always use the keyed hash, since nothing shows their order. In the generators the front end keeps FNV-1a.
  - The string hash ends with one more multiply. Without it, honest numbered names make chains of up to 32; with it, 10.
  - When a rehash finds removed keys, or shrinks the array part, it leaves at least a quarter of the nodes free, and one free node per 32 array slots. Each insert takes at most one free node, so this bounds the slots a rehash visits per insert. Tables that only grow keep Lua 5.1's sizes, and an array with no other keys gets no nodes.
- **Why:** 100,000 crafted string keys took 91 s to insert and look up, inside instructions no hook interrupts, and a chunk of 80,000 crafted constants slowed every other script's string creation 24 times. A table with one free node rehashed at nearly every insert after a removal; with 2^20 array items and 2 other keys, 3,000 replacements caused 1,073 rehashes of all 2^20 slots.
- **Alternatives:**
  - a seed, per table or from the host, with the present hash: defeated for every seed, even a secret one;
  - SipHash-1-3 with a host's seed: defeated once the seed is known;
  - an error at the cap: honest tables pass it (`x * 2^32 + y` as a key: a chain of 111 at 65,536 keys);
  - nodes for 1/16 of the array's length, used or not: when other keys fill most of them, few are free and the bound is lost;
  - a balanced tree: about ten times the comparisons.
- **Evidence:** `spikes/hash-flooding/RESULTS.md`, whose times are single runs on a busy machine; `HashFloodingTests` and `RehashTests`, which count comparisons and slots; the NativeAOT harness, where two processes hash differently and traverse alike.
- **Cost for honest scripts:** none that could be measured, at 77b6e75 against f74fe55 (three alternating rounds, medium job, on a machine with other work, where one script's rounds differ by 5 to 15%). Number keys were 5% slower, which is within that spread, and may be the walk when an insert collides. String keys were 10% faster, a script that replaces keys was level, and weak tables were 14 to 22% faster but allocate 11 to 16% more. The scripts and library workloads measured were level or faster.
- **Consequences:**
  - The traversal order of tables with string keys changes once. Weak tables traverse in insertion order.
  - A weak table's slot takes 68 bytes instead of 56. A keyed table takes 4 more bytes per node. A table with other keys beside an array takes up to 2.5 more bytes per array slot once keys were removed.
  - A string's trace mark has 8 bits, the other 24 being its keyed hash, so that strings are no larger.
- **Known gaps:**
  - A script can still make one lookup compare 32 keys, and read 32 long strings if they share a hash. That is a bound, not a cost of zero.
  - Past an engine's shape limits (64 transitions from one shape, 4,096 shapes), whether a dead shape has made room decides if a table keeps its shape, and so its order. That depends on when .NET collects. It is older than this decision, and found by reading, not demonstrated.
- **Revisit if:** .NET stops keying `string.GetHashCode` per process (tests check, under NativeAOT too); a script needs more than 16 million nodes in one keyed table; or a lockstep game reaches the shape limits.

### D-083 Slower than the spike: store-forwarding stalls, and what remains
- **Found:** most of what `strings`, `frame_ui` and the lexer lost to the spike was one processor effect. A value written in narrow pieces and at once read back in one wide load can't be forwarded from the store buffer, so the load waits for the stores to finish. Two shapes in C# cause it:
  - A method with both a span parameter and a `stackalloc`. The JIT's stack protection copies the parameter, in two 8-byte stores, and reads it back as 16 bytes, on every call, whether the `stackalloc` is reached or not. `LuaNumber.Format`, `LuaString.Hash` and `LuaOps.Join` had it.
  - A large struct filled field by field and then returned or copied whole. The lexer's `Token` (48 bytes) and the result of a coroutine's resume had it.
- **Decided:** hot methods avoid both shapes (`engine.md`, anti-patterns). Buffers move to a rare path's own method, tokens are written in place, and `Coroutines.Resume` returns the parts of its result. `Join` also formats each number once instead of twice when the result is sure to fit its buffer. Hashes, messages and allocations are unchanged.
- **Alternatives:**
  - `ref` parameters or raw pointers instead of spans: not needed once the buffers are out of the way.
  - Writing the code generator's `ExpDesc` in place too: 3% off compiling, for changes to every expression method.
- **Evidence:** `ScriptBenchmarks`, `LibraryBenchmarks` and `FrontEndBenchmarks`; AMD Ryzen 7 8745HS, .NET 10.0.16, Linux, three launches of six 250 ms iterations on two cores; two or three rounds for the scripts, one for the spike, the library and the front end. Medians of launches; `perf` profiles showed the waiting loads.

  | | Before | After | Change | After ÷ spike |
  |---|---:|---:|---:|---:|
  | `strings` | 4.22 ms | 2.73 ms | −35% | 1.09 |
  | `frame_ui` | 51.2 µs | 40.3 µs | −21% | 0.88 |
  | `coroutines` | 2.48 ms | 2.44 ms | −2% | 1.13 |
  | `str_gsub` | 2.59 ms | 2.29 ms | −12% | |
  | `str_gmatch` | 1.31 ms | 1.21 ms | −8% | |
  | `str_method` | 7.07 ms | 6.53 ms | −8% | |
  | lexing `all` | 103.8 µs | 73.6 µs | −29% | 1.17 |
  | compiling `all` | 428 µs | 403 µs | −6% | 1.78 |

  The other scripts are within 3%.
- **`nbody` did not get slower in M2.** Its one long call per iteration first runs in .NET's intermediate on-stack replacement of the interpreter loop, about 60 ms, and only after about two seconds in the final code. BenchmarkDotNet's launches mix the two. Once in the final code, the means of six launches are 54.1 ms at the end of M1, 53.7 before the memory limit and 54.2 with it, and each version's launches spread over 3 to 4 ms. It takes 0.7 times the spike's time.
- **Still slower than the spike, and kept:**
  - `pcall_error` (1.27×): the time is in .NET's exception handling. An `error` that the interpreter unwinds without a .NET exception would avoid it, but is a change of its own (made since: D-084).
  - `coroutines` (1.13×): the nested loop per resume (D-069). `tailcalls` (1.07×): clearing frames (D-063). `strings` (1.09×): the hash and the cache. `frame_ai` (1.04×) is within what runs differ by.
  - Compiling (1.78×): no single cause. It allocates 1.5 times the spike's bytes, and about a quarter of the time is in .NET's allocation and collection. The rest is spread over what the spike didn't keep (D-037).
- **Slower than at the end of M1, and kept:** `frame_particles` by about 3%, with the memory limit (D-080), and table inserts of new keys by 10 to 27% in `TableBenchmarks`, probably the bounded chains and the memory limit (D-080, D-082; not profiled). Tables are still faster than the spike's.
- **Not done:** the number formatters behind `string.format` have the first shape, several deep for `%g`. The spike had no `string.format` to compare with.
- **Revisit if:** .NET stops copying span parameters in methods with a `stackalloc`, or a profile shows a hot load waiting on a store.

### D-084 An error raised by a function and caught in its loop needs no .NET exception
- **Decided:** a .NET function can raise an error by returning `context.Raise(value)`, a third kind of request beside a call (D-064) and a yield (D-069). If a protected frame is in the same interpreter loop, the loop leaves as it does for a yield, with every frame in place, and unwinds to that frame. If not, the error has .NET frames to pass, so a `LuaException` is thrown there as before. `error`, `assert` and the function `coroutine.wrap` returns raise this way. This revises D-028 for these errors only.
- **What stays an exception:** errors the runtime raises itself (indexing nil, a bad argument, a limit), an error that ends a coroutine, and one that passes .NET code, such as a metamethod called from a host function. Making those cheap needs the check after every operation that D-028 rejected.
- **Alternatives:** a return value of its own for an error, instead of the one every request returns (a second comparison on each host call); unwinding inside `error` itself (a host function couldn't do the same, against host-ports R9).
- **Evidence:** `RaiseTests` runs each case with a function that throws and one that raises, and compares; a caught error makes no exception and allocates nothing. `ScriptBenchmarks` and `LibraryBenchmarks`; AMD Ryzen 7 8745HS, .NET 10.0.16, Linux, three launches of six 250 ms iterations on two cores, two rounds alternating with `main` (one for the library). `pcall_error`, 10,000 caught errors: 21.4 → 1.05 ms and 5.4 MB → 0 bytes, so 105 ns per error where it was 2.1 µs, and 0.06 times the spike's time (it was 1.27). No other script changed beyond the spread of its launches.
- **Cost:** 16 bytes per coroutine, for the error's value.
- **Fixed with it:** a hook set in a loop that an error then left through .NET code was missed by the loop that went on, which kept running its unhooked form (D-075). A loop left by an error now always makes the one that catches it choose again.
- **Limit:** a function can't call Lua between `Raise` and its return, for example in a `finally` block, because the request is still pending.
- **Revisit if:** scripts catch many of the runtime's own errors in hot loops, or errors ending coroutines show in a profile.

### D-085 .NET objects cross through per-engine bindings that the index operation calls directly
- **Decided:** a class is exposed by an `LuaObjectBinding<T>`, one per engine, written by hand or by the M3 generator.
  - **Dispatch:** the binding's `__index` and `__newindex` are a `MemberAccessor`, which the shared index helpers call with no frame. A table per binding maps a name to a method's function or a property's number, and the binding switches on the number. This revises D-016.
  - **Identity:** a map per binding from an object to a weak handle on its userdata, as D-081 proposed. It revises D-031. `identity: false` turns it off, and `==` then compares the objects.
  - **Own objects only:** a binding's methods, properties, arguments and conversions accept only userdata it made. Otherwise a script could use a full binding's method on an object whose own binding hides it, or pass the object through a property and get it back with the full view.
  - **Script arguments convert strictly:** `context.Argument<T>` refuses `"10"` for a number. Overloads are to be chosen by Lua type (D-029), which coercion would make ambiguous.
  - **Metatables are protected:** `getmetatable` gives the type's name.
- **Alternatives:** an ordinary `__index` function that finds the name in a table, or by comparing bytes in a generated `switch`; no identity map; accepting any object of the right type.
- **Evidence:** `MemberDispatchBenchmarks` and `IdentityBenchmarks`; AMD Ryzen 7 8745HS, .NET 10.0.16, Linux, three launches of six 250 ms iterations on two cores. A script loop that uses a member 1,000 times, 0 bytes in every case:

  | | Binding | `__index` function, bytes compared | `__index` function, table |
  |---|---:|---:|---:|
  | read a property | 20.1 µs | 45.3 µs | 47.9 µs |
  | assign to it | 20.9 µs | 37.4 µs | 38.8 µs |
  | call a method | 38.9 µs | 64.9 µs | 72.3 µs |

  Passing one object to Lua:

  | | With the map | Without |
  |---|---:|---:|
  | still held by a script | 4.2 ns, 0 B | 9.7 ns, 40 B |
  | new (its own 48 bytes included) | 116 ns, 113 B | 13 ns, 88 B |

  `ScriptBenchmarks` before and after, two rounds each: every script's median is between 0.93 and 1.03 times what it was, within the spread of the launches, and allocations are the same.
- **Costs:**
  - An accessor can't yield, since it has no frame. A method can.
  - An object passed only once costs more with the map than without.
  - An object under a derived class's binding isn't accepted where the base class is expected, unless that binding extends the base's (D-086).
  - How many dead entries the map holds depends on when .NET collects. With a memory limit or a count hook, a replay that is given objects can stop at a slightly different place, as with weak tables (D-081).
- **Breaking:** `LuaUserdata`'s constructor is no longer public. `LuaEngine.CreateUserdata` replaces it, so that every userdata is charged to the memory limit.
- **Revisit if:** member lookup shows in profiles (cache it at the instruction, as shapes would allow), or a type's objects are mostly passed once (turn identity off for it).

### D-086 Bindings are generated from attributes, and one that extends another only adds to it
- **Decided:** `[LuaObject]` on a partial class generates its binding (D-085) as the nested class `LuaBinding`. `[LuaBinding(typeof(T))]` makes a partial class the binding of a class the host doesn't own. Only marked or included members are reachable.
  - **Names are snake_case by default,** the maintainer's choice (2026-12-24). A member can give its name, and an assembly can choose `CamelCase` or `AsDeclared`. Two members with one name are a build error.
  - **Conversions:** the first that applies of `[LuaMarshal]` on the member, an assembly's `[LuaMarshaler]`, a `[LuaObject]`'s own binding, the assembly's one `[LuaBinding]` for the type, and `LuaConvert<T>`.
  - **A derived class's binding extends its base's.** It offers the base's members, and the base's binding accepts its objects.
  - **An object crosses under its own class's binding,** whatever type a member declares: the generated `ILuaObject.GetLuaBinding` says which. It is then one value and one table key.
  - **A binding can't redefine a member it inherits,** and one that extends another refuses an object whose own binding shares a base with it. In both cases a script could otherwise pass the object through the base's binding and get what the first one hides. They are build errors where the build can tell, and exceptions otherwise. To hide members, a binding extends nothing.
  - **What can't be bound is an error at its place,** LUA001 to LUA007. Overloads and optional, `params`, `ref` and `out` parameters were refused until D-091.
- **Alternatives:** names as declared, or camelCase; generating inherited members again in each class, which can't reach a base's private ones; the declared type's binding, which gives one object two identities; letting a derived binding redefine members and documenting that this is no restriction.
- **Evidence:** `MemberDispatchBenchmarks` and `MemberComparisonBenchmarks`; AMD Ryzen 7 8745HS, .NET 10.0.16, Linux, three launches of six 250 ms iterations on two cores, with other work on the machine. A script loop that uses a member 1,000 times:

  | | Generated | Written by hand | Inherited from a base's binding |
  |---|---:|---:|---:|
  | read a property | 23.8 µs | 23.4 µs | 30.9 µs |
  | assign to it | 18.6 µs | 19.1 µs | 31.2 µs |
  | call a method | 41.8 µs | 41.4 µs | 44.4 µs |

  0 bytes in every case. Against other implementations, each with its own way to bind a class:

  | | looah | Lua-CSharp 0.5.8 | MoonSharp 2.0.0 | NLua 1.7.9 |
  |---|---:|---:|---:|---:|
  | read a property | 20.8 µs, 0 B | 72.8 µs, 120 B | 145.6 µs, 401 KB | 206.1 µs, 160 KB |
  | assign to it | 18.4 µs, 0 B | 71.1 µs, 120 B | 123.9 µs, 281 KB | 148.3 µs, 136 KB |
  | call a method | 39.0 µs, 0 B | 104.4 µs, 120 B | 199.8 µs, 705 KB | 183.7 µs, 48 KB |
- **Costs:**
  - An inherited property costs 7 to 13 ns more per use than an own one.
  - Classes the host doesn't own have no `ILuaObject`, so an object given out under two of their bindings is two values.
  - What a derived binding's `GetItem` or `SetItem` refuses can still be reached through the base's. That is documented, not checked.
  - The generator doesn't see private marked members of a base class in another assembly. A clash with one is an exception when the binding is made.
- **Revisit if:** hosts need a restricted view that shares a base with the full one (the base could then give an object back under the binding it came in with).

### D-087 Tables convert by copying, through marshaler structs that compose, within limits
- **Decided:** `[LuaTable]` on a partial type generates its conversion, the nested struct `LuaShape`. Arrays, lists and dictionaries of convertible types are copied too.
  - **Every conversion is an `ILuaMarshaler<T>`, and they compose as type arguments:** `LuaListMarshaler<Item, Item.LuaShape>`. The generator names a type and writes no loop. This changes the interface: reading goes through a `LuaReading`, which has the engine, the limits and the place of a failure.
  - **One conversion is bounded,** as no hook can interrupt it: `MaxNesting` tables deep; `MaxConvertedEntries` entries in all, 10 million by default, with empty slots visited and long strings counting too; and `MaxMemory` for all it makes. Dictionaries with more than 32 number keys hash them with the process's secret (D-082).
  - **Conversions are raw.** No metamethod runs, so a table can't change meanwhile.
  - **A missing key leaves a member's default,** those of `init` members included: their setters are called through an `UnsafeAccessor`, only if the table has the key. A `required` member must be there.
  - **A list with nils goes on to the last value in the array part,** where `#` may stop at the first nil. A table with only other keys isn't a list. Two dictionary keys that become one are an error, both ways.
  - **What can't be converted is an error at its place,** LUA008 for the type itself. An abstract class can be marked for its members' attributes, and gets no conversion.
- **Alternatives:** a generated loop per collection, which repeats the bounds in every host; the reading's state in the engine, which an exception from a host's marshaler would leave wrong; an initializer for `init` members, which loses their defaults, or a build error for those with one, which misses defaults from a constructor or another assembly; following `__index`, which runs script code inside a conversion.
- **Evidence:** `TableCopyBenchmarks`, against code by hand that checks types but bounds nothing. AMD Ryzen 7 8745HS, .NET 10.0.16, Linux, three launches of six 250 ms iterations on two cores, with other work on the machine:

  | | Generated | Written by hand | Allocated by each |
  |---|---:|---:|---:|
  | a configuration with 5 tables in it, to Lua | 390 ns | 322 ns | 1,048 B |
  | the same, from Lua | 192 ns | 131 ns | 464 B |
  | 1,000 numbers, to Lua | 2.68 µs | 3.00 µs | 16,104 B |
  | the same, from Lua | 0.97 µs | 1.41 µs (1.09 to 1.11 in other runs) | 8,024 B |
  | 1,000 strings, from Lua | 14.8 µs | 11.1 µs | 40,024 B |

  Using a member of a bound object, which went through the changed code, costs what it did (D-086): 23.3, 18.8 and 41.9 µs for 1,000 reads, assignments and calls.
- **Costs:**
  - The limits cost about 10 ns a table and 4 ns a string.
  - The loop over a list is a method of its own. Inlined with the rest into its caller, the JIT's inlining budget ran out before the conversion of an item, and it took twice as long.
  - A script that gets a list has a copy, and changing it has no effect on the host's. Views come with `add-generated-views`.
  - A list's nulls at the end are lost.
  - An `init` member of a generic base class can't be named by an `UnsafeAccessor`, so an optional one there is a build error.
  - A key type a host converts itself is hashed by its own `GetHashCode`, which a script may be able to make collide. The guide says so.
  - An error in a member of a marked base class is reported again for each marked class derived from it.
- **Revisit if:** hosts need tables of classes they don't own (a `[LuaTable(typeof(T))]`, as `[LuaBinding]` has).

### D-088 Live views are bindings over a collection's interface, and what scripts add is budgeted
- **Decided:** a member of type `IList<T>` or `IDictionary<TKey, TValue>`, or one marked `[LuaCollectionView]`, crosses as a userdata over the host's own collection. This builds D-030.
  - **A view is an `LuaObjectBinding`** (D-085) of the interface, generic over the marshalers of D-087. The generator only names a marshaler. A list is one value whether it is declared `IList<T>` or `List<T>`.
  - **Read-only views** come from `[LuaCollectionView(ReadOnly = true)]`, or the attribute on `IReadOnlyList<T>` or `IReadOnlyDictionary<TKey, TValue>`, which are still copied without it. One isn't accepted where a view that can be changed is expected.
  - **Assigning nil to a list's element doesn't remove it.** It stores a null or is an error. `insert` and `remove` are methods.
  - **A dictionary's entry `iter` hides the method,** and calling the view iterates whatever it holds.
  - **A view is accepted where a copy is, and a table where a view is.** Otherwise, turning a member into a view would break scripts that pass it on.
  - **What scripts add to a collection counts against `MaxMemory`** for as long as it is there. An engine keeps an entry, with a weak reference, for each collection scripts added to, for each one made from a script's table, and for each object made as an element. The entry has the storage the collection grew by, the size of the elements, and the Lua values nested in them.
    - **What isn't known counts for too much, not too little,** as a script picks what it replaces. A struct with a string in it tells no size, so replacing one takes off the least that any of them took, and nothing while it could be the host's. What that leaves can't add up: the elements never count for more than their number times the largest.
    - **A measurement runs none of the host's code.** It looks into a `List<T>`, an array and a `Dictionary<TKey, TValue>`, and counts no more than is there. Another class is looked at when a script next uses its view. Lua strings and objects are refused in one if there is a limit, as nothing could mark them.
  - **LUA009, a warning,** is reported for a bound property that copies a collection on each read, and can be suppressed for one member. Shapes are left out, against D-030's proposal: they have no view to turn to, and a position is one. So are parameters, for which a table is the natural argument.
- **Alternatives:** a generated binding per collection type; `iter` as an ordinary member, which hides an entry of that name without a sign; a limit on the count of elements, which long strings evade; charging an added element for good, which in the end refuses a script that fills a queue the host drains; taking off the average for an element of unknown size, with which a script hides large elements behind small ones; a method of every marshaler that measures a value, which would run a host's property getters during a measurement.
- **Evidence:** `CollectionViewBenchmarks`, on a list of 1,000 numbers and a dictionary of 100 entries. AMD Ryzen 7 8745HS, .NET 10.0.16, Linux, three launches of six 250 ms iterations on two cores, with other work on the machine. Nothing allocates:

  | | View | Binding by hand | Lua table |
  |---|---:|---:|---:|
  | sum 1,000 by index | 20.2 µs | 19.7 µs | 9.7 µs |
  | sum 1,000 by `iter`, or `ipairs` | 34.0 µs | | 34.4 µs |
  | assign 1,000 | 18.2 µs | 12.8 µs | 7.7 µs |
  | append and remove 1,000 | 103 µs | | 62.9 µs |
  | read 300 entries by name | 8.9 µs | | 2.9 µs |
  | assign 300 entries by name | 9.2 µs | | 2.3 µs |

  The binding by hand checks no index and no budget. Before and after the change, 1,000 uses of a generated member take 22.0 and 21.8 µs to read, 17.5 and 17.5 µs to assign, and 38.9 and 38.7 µs to call; copies of tables differ by no more than their spread. Two reviews of the budget found ways round it, most of them now tests in `CollectionViewMemoryTests`; the costs below list those that are left.
- **Costs:**
  - Each object or collection made for a view has an entry of about 200 bytes, which counts too.
  - Structs that hold strings of very different lengths can count for up to the largest each, until the collection is empty. So can text that a host replaces in place in a collection of its own class.
  - What is nested in a table that became a collection, such as the lists of `{ {s}, {s} }`, counts until that collection is empty.
  - A string of the host's that a script replaces takes its size off what the scripts' strings count, if scripts put in at least as many elements as there are. A host that keeps writing such strings lets a script keep as much more.
  - .NET hashes a number to itself, so a script can make the keys of a host's `Dictionary<int, T>` collide. `LuaMarshal.KeyComparer<TKey>()` prevents it, and the guide says when to use it. A dictionary the view makes from a table has it.
  - Each `for` over a dictionary allocates its iterator.
  - What a host's own marshaler or `LuaConverter<T>` keeps in a .NET object, Lua values or other memory, isn't seen, unless it converts it with looah's marshalers.
- **Revisit if:** hosts want sets or queues as views, or `pairs` over a view (LuaJIT has `__pairs` only in its 5.2 mode).

### D-089 A view of a Lua table is a generated type with partial properties, over raw access
- **Decided:** `[LuaTableView]` on a partial struct or class gives its partial properties bodies that read or write one entry each, converted by the marshalers of D-087. This builds the views of D-016.
  - **Struct or class, as the host chooses.** A struct allocates nothing, also when nested. C# refuses `unit.At.X = 5` if `At` is a struct (CS1612), and a class allows it for an allocation at each read.
  - **Raw and uncached.** No metamethod runs in a property, so no script code does, and a view always shows what is in the table.
  - **nil is null** for a type that can be null, and otherwise an error at the read. There are no other defaults, as `?? 1` gives one.
  - **A wrong entry is a `LuaException`** that names the view and the entry, as the table is the script's. A view without a table, `default`, is the host's mistake, an `InvalidOperationException`. So a `[LuaTable]` shape requires its struct views, or a script could cause it by leaving one out.
  - **A view converts to its table and any table to a view,** without a look at the entries. A view knows its engine and isn't given to another.
  - **Records are refused,** as their `ToString` reads every property: a script's `t.self = t` would overflow the stack of a host that logs a view, and a missing entry would make logging throw. So are structs with fields of their own, which C# gives no order (CS0282).
- **Alternatives:** interfaces that the generator implements, which box or dispatch and leave no type to construct; metamethods in reads, which could yield, fail or change the table within a property; a default per property by an attribute.
- **Evidence:** `TableViewBenchmarks`, per use of one entry. AMD Ryzen 7 8745HS, .NET 10.0.16, Linux, three launches of six 250 ms iterations on two cores, with other work on the machine:

  | | View | Raw access by hand |
  |---|---:|---:|
  | read a number | 3.0 ns | 2.0 ns |
  | assign a number | 2.5 ns | 2.1 ns |
  | read a number in a nested view | 7.3 ns | 4.2 ns |
  | read a string of 3 characters | 11.7 ns, 32 B | 9.4 ns, 32 B |

  A copy of the whole table, five entries and a nested object, takes 97 ns and 184 B. The nanosecond more is mostly what bounds a conversion (`LuaReading`), which a number doesn't need. A special case for numbers was left out as not worth its code.
- **Costs:**
  - A collection or shape in a view is copied at each read and written whole.
  - A table that a script assigned to a host object's property wasn't counted against the memory limit there. D-090 closed that gap.
- **Revisit if:** hosts want a live list over a table's array part, or defaults other than null.

### D-090 What scripts give to the host counts against their memory limit, through weak handles
- **Decided:** the engine keeps a weak handle on each object a conversion gave to the host: Lua values, bound objects, and strings, copied collections and shapes from 256 bytes on. A measurement counts those still alive, once everything else is counted. This holds for properties, method arguments, table views, `Argument<T>`, `Convert<T>` and the results of `Invoke`. By chaining tables through a `LuaTable` property, a script held 114 MB under a limit of 8 MB before.
  - **Handles are used again** once .NET has collected their objects, so passing a new table at each call allocates nothing here once warm.
  - **A quick collection comes before a full one** when garbage could be the cause of a refusal. The quick one isn't limited. A full one comes at most once per sixteenth of the limit charged, or per 16 refusals; once per eighth refused honest scripts near their limit. `Load` and `MeasureMemory` called by the host allow one at once.
  - **Values of weak keys** are counted last, so that they count also in a table that only the host holds.
- **Alternatives:** bindings that report their properties, which would run the host's getters at any allocation and miss what a method stores; only property assignments, which leaves methods open; strong references until the next measurement, which would age the host's garbage.
- **Evidence:** `HostKeptBenchmarks` and `TableViewBenchmarks`, per use. AMD Ryzen 7 8745HS, .NET 10.0.16, Linux, three launches of six 250 ms iterations on two cores, with other work on the machine:

  | | Before | After |
  |---|---:|---:|
  | assign a table already known | 20.5 ns | 23.8 ns |
  | pass a table already known | 39.0 ns | 41.5 ns |
  | pass a bound object | 39.9 ns | 41.5 ns |
  | pass a new table each time | 58 ns, 120 B | 124 ns, 121 B |
  | assign a string of 1,000 characters | 96 ns | 154 ns |
  | pass 100 numbers as an array | 167 ns | 211 ns |
  | read a number in a nested table view | 7.0 ns | 8.9 ns |

  Numbers and short strings cost the same within the spread: 1,000 uses of a generated number property take 21.6 and 22.6 µs to read, 17.6 and 17.8 µs to assign, and 38.6 and 39.1 µs to call. Two reviews found ways round it and false refusals, now tests in `HostKeptMemoryTests`.
- **Costs:**
  - When such a script is refused depends on .NET's collector, as with weak tables.
  - Shortly after a full collection, a script can be refused for older garbage, mostly for a large request. With `AllowCollect = false`, a small limit can refuse one that passes a new table at each call.
  - A bound object counts as 64 bytes, and a struct leaves out up to 256 bytes for each member. What a host stores of many short strings or small arrays, or reads with `c[0]` or `Check…`, is still for it to report.
  - The storage of a copied list is charged twice, so an engine is measured a little more often.
- **Revisit if:** a host passes so many new tables that 65 ns each matter, or .NET offers a cheaper way to learn that an object is gone.

### D-091 Overloads are tried in one order fixed at build time, by converting their arguments
- **Decided:** marked methods of one name are overloads. This builds D-029, with these changes and additions:
  - **Trailing nils don't count as arguments,** as Lua rarely tells them from missing ones. An overload is tried if it takes the number of arguments that is left.
  - **One order for all calls,** compared by parameters from left to right, narrower first. A host's own marshaler comes first and `LuaValue` last. It doesn't depend on the order of declaration.
  - **Trying is converting:** the first overload whose arguments all convert is called, so nothing is converted twice. Scalars and objects are converted before strings, and strings before tables.
  - **`float` and `double` can't be told apart,** nor can any pair that takes the same values at some number of arguments: LUA003 at the later one.
  - **If none fits,** the error lists what each takes, and is raised without a .NET exception. If no other overload takes as many arguments, the error names the wrong argument.
  - **Results:** the return value, then `ref` and `out` parameters in order. After a `false`, the `out` value is still there, as the generator can't know what the method means by it.
  - **Spans** of numbers and other plain values use .NET's shared pool up to 16 KB. The memory limit doesn't see those, so nested calls can hold 3 MB more. Longer ones, and those of strings and objects, are arrays that count for as long as the call uses them. In a first version that counted less, a script held 616 MB under a limit of 64 MB by nesting calls.
  - **A `Span<T>` is stored back** only if the method returns. One of shapes or collections is refused, as storing copies would replace the script's own tables.
  - **The marked method is the one that is called:** C# can prefer a sibling in a class further down, so the object is then cast to the class that first declared the method. Where a cast doesn't help, it is a build error: a protected or covariant override, an obsolete base method, or a sibling with `[OverloadResolutionPriority]`, each with a sibling that takes the same arguments.
  - **A table view comes after lists and dictionaries,** as it takes any table.
  - **`[LuaInclude]` takes all of a method's overloads,** or with `Parameters` one. One that can't be bound is an error and isn't left out silently.
- **Alternatives:** the order of declaration, which changes with a refactoring; scoring candidates at each call; testing tags before converting (D-029), which does the work twice for the overload that is called; C#'s own rules, which rest on static types.
- **Evidence:** `MethodShapeBenchmarks`, per call from a script's loop, loop included. AMD Ryzen 7 8745HS, .NET 10.0.16, Linux, three launches of six 250 ms iterations on two cores, with other work on the machine:

  | Call | Time | Allocated |
  |---|---:|---:|
  | one method, a number | 40.1 ns | 0 |
  | two overloads, told apart by hand | 44.1 ns | 0 |
  | two overloads, generated | 42.8 ns | 0 |
  | twelve overloads, called with an integer and with a function | 46.1 and 50.4 ns | 0 |
  | a missing optional argument | 37.9 ns | 0 |
  | an `out` parameter and a result | 45.5 ns | 0 |
  | 16 numbers read by hand | 60.1 ns | 0 |
  | 16 numbers as a `ReadOnlySpan<double>` | 72.0 ns | 0 |
  | the same as a `Span<double>`, stored back | 109.2 ns | 0 |
  | the same as a `double[]` | 72.2 ns | 152 B |
  | three numbers as `params ReadOnlySpan<double>`, and as `params double[]` | 62.3 and 58.6 ns | 0 and 48 B |

  What existed costs the same within the spread: 1,000 calls of a method without overloads take 39.1 µs before and 39.0 µs after, passing 100 numbers as an array 217 and 205 ns, and copying 1,000 numbers from a table 0.99 µs both times.
- **Costs:**
  - A host's marshaler that takes any value hides the overloads after it, which can't be known at build time. So does a `[LuaTable]` type without required members, for tables.
  - `F(Monster?)` and `F(Boss?)` are refused, as nil could mean either, though `Boss` derives from `Monster`.
  - A method that stores strings from a span over a script's view of a list isn't charged for them once the list has let go of them, as with an array.
  - Generated code that uses a member with an `[Obsolete]` or `[Experimental]` diagnostic ID of its own reports that ID, as before.
  - An overload that converts a list and then fails on a later argument has done that work for nothing. Tables are converted last to make that rare.
  - A rented buffer isn't returned if a later argument of the same overload doesn't fit. The collector takes it.
- **Revisit if:** a host needs an overload that ambiguity forbids and can't rename it (add `[LuaPreferred]`), or a long walk over overloads shows up in a profile.

### D-092 A class object is a userdata with static members and constructors; enums are plain tables
- **Decided:** a binding has a class object, `ClassObject`, which the host puts where scripts find it. This builds the rest of D-030 but for events, and the generic methods of D-029, with these changes and additions:
  - **It is a userdata, not a table with `__type`.** Mods share it, and with a table one mod could replace `Player.new` for all others, or pass a table of its own off as a type. Its members are a second binding, private to the first and made when first asked for. `getmetatable(Player)` gives `"class Player"`.
  - **Static members aren't inherited,** and an object and its class have names of their own. So a base class's constructor can't be mistaken for one of the derived class.
  - **Constructors are `new`,** under every naming policy, and overloads of each other. A marked static method `New` joins them. A constructor of an abstract class is refused, as is one that leaves `required` members unset.
  - **In a `[LuaBinding]` class** a marked static method takes the object first, as before. `[LuaMember(Static = true)]` puts it on the class object instead, where marked static properties and fields always are. `[LuaInclude("new")]` takes the bound class's constructors.
  - **`[LuaEnum]` generates `<Enum>Lua.CreateTable(engine)`,** which makes a new table of numbers at each call. It is the host's to share or to give to one script. What can't be given is LUA011, as is a value that a double doesn't hold exactly.
  - **Generic methods are closed by `[LuaGeneric(typeof(...))]`,** or by `TypeArguments` of `[LuaInclude]`. The closed methods are overloads whose first arguments name the types, by class object or by name. A type is always named, even if there is one closing, so that adding a second breaks no script. Two types of one name are refused, though their class objects differ, as the name would silently mean the first.
  - **A closed method can have a sibling that C# prefers:** for `string`, an unmarked `Get<T>(string)` over a marked `Get<T>(T)`. That is LUA004, as scripts would reach what isn't marked.
  - **Interfaces with static abstract members can't be bound** (LUA002), unless a derived interface implements them. Their bindings never compiled.
  - **An obsolete member whose use is an error** is refused at its place, and no longer an error in generated code.
- **Alternatives:** class tables (D-030), with the faults above; a read-only proxy table, whose `rawset` still works; one binding for both sides, which would let `player.new` and `Player.health` resolve; choosing a generic method by its value arguments, which says nothing for `Get<T>()`.
- **Evidence:** `ClassObjectBenchmarks`, per use in a script's loop, loop included. AMD Ryzen 7 8745HS, .NET 10.0.16, Linux:

  | Use | Time | Allocated |
  |---|---:|---:|
  | a static method, `C.one(i)` | 36.7 ns | 0 |
  | the same function in a table | 27.3 ns | 0 |
  | an object's method, `o:own(i)` | 40.2 ns | 0 |
  | a static property, and an object's | 17.2 and 17.8 ns | 0 |
  | a constructor, without and with an argument | 147 and 149 ns | 94 and 96 B |
  | a generic method with one closing | 44.4 ns | 0 |
  | one of three closings, by class object and by name | 46.2 and 49.3 ns | 0 |

  What existed costs the same within the spread (`MemberDispatchBenchmarks`): 1,000 generated calls take 39.0 µs before and after, reads 21.7 µs both times, and writes 17.7 µs both times.
- **Costs:**
  - `pairs(Player)` doesn't work, and a script can't add its own functions to a class.
  - A static method costs 9 ns more than a function in a table. A script can keep it in a local.
  - A script can change an enum's table if the host shares it between scripts.
  - Roslyn has no public check of generic constraints, so the generator does its own. What it misses is the compiler's error in generated code.
- **Revisit if:** hosts want scripts to extend classes, or list their members.

### D-093 Events are `add_` and `remove_` methods; one handler object per function makes delegates equal
- **Decided:** a marked event `Damaged` gives scripts `add_damaged(f)` and `remove_damaged(f)`, named by the naming policy, and on the class object if it is static. A method's delegate parameter takes a Lua function. This builds the last part of D-030, without its cache of delegates:
  - **One generated `LuaHandler` object per function, delegate type and binding** in each engine, found by weak handles. Each delegate is made anew over it, and .NET's own equality (target and method) lets `-=` find the one that `+=` added.
  - **Only functions are taken,** not callable tables. For `(object sender, T e)` the sender is an object of this binding or nil, and a plain `EventArgs` is left out.
  - **A subscription counts against the memory limit, at 112 B, until .NET has collected its delegate.** A script's removal doesn't end it, as the host's accessor may have failed or taken off an equal delegate. Nor does the source object's death, as the object can be a view that forwards to another.
  - **Each handler call costs one instruction, and a removal one for each of the engine's entries,** as .NET searches the event's list for it.
  - **`Dispose` takes all handlers off their events.** They are detached first, so that no script runs. The host's remove accessors do run, and the first exception is rethrown at the end. The work is bounded: an object with more than 16,384 subscriptions keeps handlers that do nothing, as do all once .NET has copied 2 GB of lists.
  - **`LuaEngineOptions.HandlerError` gets the Lua errors of handlers,** those of converting arguments and results included, and the handler then returns the default value. Without it they reach the code that raised the event. Only the engine's outermost handler reports: a nested one fails into the handler around it. Otherwise a host function that raises its own event could make 2ⁿ calls that no limit sees. A handler knows before the call which it is, so none catches an error to throw it again: that nested .NET's exception handling at each level and overflowed the stack on Windows after 43 (D-025).
  - **An error's object never enters another engine.** A table, function, thread or userdata becomes text there, with the original as `InnerException`. One engine's looah fault can't be caught by another's `pcall`.
  - **Refused at build time:** delegates with by-ref, span or pointer parameters or results (LUA004); delegates as properties, results or inside other types (LUA001); clashes with a method or a base's `add_` and `remove_` (LUA003).
- **Alternatives:** one cached delegate per function (D-030), which equality makes needless; a cap on subscriptions, when the memory limit already bounds them; dropping an entry on removal, which is wrong for equal delegates and accessors that throw; reporting nested errors but for "C stack overflow", which misses the frame and memory limits; swallowing errors by default, which hides bugs.
- **Evidence:** `EventRaiseBenchmarks` and `EventUseBenchmarks`. AMD Ryzen 7 8745HS, .NET 10.0.16, Linux. No raise allocates:

  | Raise | 1 handler | 8 handlers |
  |---|---:|---:|
  | the host's own delegate calling `Invoke` | 31.8 ns | 238 ns |
  | `Action<int>` | 42.1 ns | 327 ns |
  | `Func<double, double>` | 47.3 ns | 367 ns |
  | `EventHandler` with its sender | 47.9 ns | 390 ns |

  | Use in a script's loop | Time | Allocated |
  |---|---:|---:|
  | `e:add_hit(f) e:remove_hit(f)` | 210.5 ns | 128 B |
  | `e:apply(f)` | 154.0 ns | 64 B |
  | `e:apply(function … end)` | 258.1 ns | 139 B |

  What existed costs the same within the spread (`MemberDispatchBenchmarks`): 1,000 generated calls take 39.9 µs before and 38.8 µs after, reads 21.8 µs both times, and writes 17.5 and 17.8 µs.
- **Costs:**
  - A generated handler costs 10 to 19 ns more per call than a delegate the host writes over `Invoke`.
  - A host event that holds its handlers weakly loses a script's handler, as nothing else holds the delegate.
  - Delegates of one function are equal only within a binding and delegate type. `Action<string>` and `Action<string?>` are two.
  - Engines that share an object share its event's list. A script pays only for its own engine's handlers when it removes one.
  - A tight loop of adding and removing pays for its garbage: removals get dearer until the next collection.
  - `Dispose` can't take back a callback that the host kept from a method's argument. The delegate stays with the host, and does nothing.
- **Revisit if:** hosts need callable tables as handlers, delegates as properties, or handlers that yield.

### D-094 A class marked `[LuaModule]` becomes a library
- **Decided:** the generator makes a partial class a `LuaLibrary`, so a host opens it as it opens the standard ones: `engine.Open(new GameApi(world))`. This replaces the `[LuaExport]` static methods and `RegisterLua(table)` that D-027 planned:
  - **The host makes the object, with its own constructor.** What a module can reach is visible where it is opened (host-ports R1). A static class can't be a library, and is refused with that advice.
  - **It is a plain table of functions,** new at each `Install`, as those of the standard libraries are. Marked methods are functions whether static or not, and their overloads and parameters are read and printed as those of a class object (D-091, D-092).
  - **Constants and readonly fields are values,** converted once. Properties and fields that can change are refused (LUA004), as the table would hold a copy that looks live.
  - **One object can be opened in several engines.** Its functions take the engine from the call.
  - **`Type` with `[LuaInclude]` takes static members of a class the host doesn't own,** such as `MathF`. `Global = true` leaves out the table. The partial method `OnInstall` adds what isn't generated.
  - **An event's sender is nil,** as scripts have no object for the module. A callback such as `Action<object, int>` no longer counts as having a sender (D-093), in any class: only events and `EventHandler` do. In a module its value was always lost, and elsewhere unless it was an object of the class. It is now LUA001.
  - **A class that can't be a module is LUA012.**
- **Alternatives:** static methods only, which pushes the host's state into statics that all engines share; a userdata like a class object, which scripts can't change, but which `pairs` doesn't list and which would differ from `string` and `math`; live properties through a metatable, which `[LuaObject]` already gives.
- **Evidence:** `ModuleBenchmarks`, a script's call in a loop. AMD Ryzen 7 8745HS, .NET 10.0.16, Linux:

  | Function | By hand | Generated | Allocated |
  |---|---:|---:|---:|
  | static, two numbers | 34.2 ns | 35.8 ns | 0 B |
  | of the object, one number | 30.2 ns | 30.6 ns | 0 B |
  | a string | 44.2 ns | 41.1 ns | 32 B, the .NET string |

  The differences are within the spread.
- **Costs:**
  - A script can change a module's table for all scripts that share the globals.
  - A module replaces a global of its name, `string` too.
  - `require` doesn't find modules, as `package.loaded` lists only the standard libraries.
  - `[LuaInclude]` takes all overloads of a name, and refuses those a call can't tell apart. `MathF.Round` needs `Parameters` to pick some, as an enum and a whole number are both numbers.
- **Revisit if:** hosts want read-only modules, or modules through `require`.

### D-095 `[LuaContract]`: a generated class implements an interface with a Lua table
- **Decided:** `[LuaContract] interface IPlugin` gives `sealed class IPluginLua : LuaContract, IPlugin` beside it. A method calls the table's function with the table as self (`PassSelf = false` leaves that out), and a property reads and writes its entry. This is the adapter D-027 planned:
  - **Members are found through metatables, at each use,** as `object.name` finds them. A view (D-089) is data and reads raw entries, but a contract is an object, and Lua's classes keep methods in a metatable. A script can replace a method for the host too.
  - **A member with a body in the interface is optional.** C# lets no class call such a body once it implements the member, so a small nested class per optional member forwards all the others and lacks that one. What the body calls is the script's again. The body's `this` equals the contract, but for its own member it is always the body, so a host should keep the contract and not a body's `this`.
  - **A body counts as a call from Lua does,** one instruction and one level of nesting. Which bodies call each other, and how deep, is up to a script's tables: a table that is its own `next` would otherwise overflow the .NET stack and end the process.
  - **A missing member is an error when it is used,** not when the table is converted, as scripts fill tables later, and looking would run their `__index`.
  - **Errors are `LuaException`s for the caller,** never `HandlerError`'s: the host makes the call and can catch.
  - **Contracts of one table are equal.** The table goes back to scripts as itself. Another implementation of the interface has no table, so giving it to scripts is an `InvalidOperationException`.
  - **What can't be bound is an error, even with a body:** LUA013 for the interface, LUA004 and LUA001 for a member. Otherwise a script's function of that name would silently never run. `[LuaIgnore]` says that the body is meant. Another assembly's interface can't be marked, so there such members are left out, but a body that the contract gives a base's member can be marked for it.
  - **A call counts as one instruction,** and so does a use that goes through a metatable: a script's call can make the host use many objects, and host functions have no instructions to count.
- **Alternatives:** finding the functions once, which is faster but misses what scripts change; raw access, which fails for every Lua class; `DispatchProxy`, which needs dynamic code; checking all members at the conversion.
- **Evidence:** `ContractBenchmarks`, an object whose method is in its class's table, one number in and out. AMD Ryzen 7 8745HS, .NET 10.0.16, Linux, three launches of six 250 ms iterations on two cores. Nothing is allocated:

  | Use | Time |
  |---|---:|
  | `Invoke` of a function the host kept | 47 ns |
  | `Invoke` of one looked up in the class's table by hand | 49 ns |
  | a contract's method | 63 ns |
  | an optional method the table lacks | 23 ns |
  | read, write a property | 6 ns, 12 ns |

  The method's 14 ns more are the way through the metatable. 3 of the optional one's are for counting it.
- **Costs:**
  - The generated code grows with the optional members times all members.
  - Until D-108, an interface with a `Task` result couldn't be a contract.
  - The contract object itself counts in its conversion, as 64 bytes, but not afterwards (D-090). It takes about 40, 8 more for each optional member, and 48 for each whose body has run: 1.2 kB with 21 of them. A host that stores one at every call, of one table, reports that itself.
  - A body's own steps count, but the count hook runs only at the next Lua instruction, or when a contract is used or a job starts (D-108). A host's body that walks a script's tables in a loop needs its own bound, as one that walks a view does.
- **Revisit if:** hosts call contracts so often that 14 ns matter, or want a check of all members up front.

### D-096 `LuaScheduler`: jobs that the host pumps, and methods that return tasks
- **Decided:** `LuaScheduler` runs functions as coroutines, called jobs, as D-028 planned. The host calls `Tick(seconds)` once a frame, or `RunPending()`. A bound method that returns `Task`, `Task<T>`, `ValueTask` or `ValueTask<T>` puts the job that called it to sleep until the task is done:
  - **Time is what the host passes.** The scheduler reads no clock, so a paused or replayed game needs nothing special. A tick resumes the jobs whose task is done, then those whose time has come, then those that yielded before it, and none twice.
  - **Each pump looks at the tasks that jobs wait for,** and Lua runs on the thread that pumps. The spike had tasks call back and queue their coroutine (D-028). Such a callback goes to the thread pool where there is a `SynchronizationContext`, or if the task was made with `RunContinuationsAsynchronously`, and then misses a tick that follows at once. It also keeps a stopped job for as long as its task runs.
  - **A wait counts once the coroutine has yielded for it.** A host function can ask for one and then throw, and the script can catch that and wait for something else.
  - **Only the scheduler resumes a job.** A script can get its thread with `coroutine.running()`. If it could resume it, a `wait` would return early, and its timer would later wake the job from some other yield. `coroutine.resume` therefore refuses, as for a coroutine that isn't suspended.
  - **Only a job can wait, not a coroutine it made.** Passing such a wait on to the scheduler would change what the script's `coroutine.resume` returns. A task that is done already gives its result anywhere.
  - **`wait` is opt-in,** with `engine.Open(scheduler)`, and scripts can't start jobs: their number is the host's.
  - **Errors go to somebody.** Those of `RunAsync` go to its task. Those of `Start` go to `HandlerError`, as an event handler's do (D-093), and with none set are thrown by the call that ran the job.
  - **A running job that is stopped ends when it next waits,** so that a creature's script can remove the creature. A cancellation token can be cancelled on any thread, so it only has the next pump stop the job.
  - **`ref`, `out` and `Span` parameters can't be combined with a task** (LUA004): the call that they belong to is over before the task is. Nor can an operator return one (LUA005), as .NET code waits for its result.
- **Alternatives:** a clock of the scheduler's own, which a host can't pause; a `SynchronizationContext` that runs Lua, which hides when scripts run; returning the task to scripts as an object with an `await` function, which every script would have to call; letting `wait` block outside jobs.
- **Evidence:** `SchedulerBenchmarks` and `ScriptBenchmarks`. AMD Ryzen 7 8745HS, .NET 10.0.16, Linux, three launches of six 250 ms iterations on two cores:

  | Work | Time | Allocated |
  |---|---:|---:|
  | a tick, 10,000 jobs wait for a time and none is due | 6 ns | 0 B |
  | a tick, 10,000 jobs wait for tasks and none is done | 39 µs | 0 B |
  | a job resumed by its time, 2,500 of 10,000 due | 188 ns | 0 B |
  | a job resumed that yielded | 88 ns | 0 B |
  | a task made, awaited and completed | 98 ns | 96 B, the task's |
  | a job started that ends at once | 81 ns | 88 B, the `LuaJob` |

  With callbacks from tasks and simpler queues, a resume took 163 and 72 ns, and an await 131 ns and 208 B. `coroutine.resume` has one more check. It doesn't show: two runs of the `coroutines` script took 2.39 and 2.42 ms before, and 2.43 and 2.41 ms after.
- **Costs:**
  - Every pump looks at every awaited task, 4 ns for each.
  - A job whose task never completes stays until the host stops it.
  - A job has the count hook that the main thread had when it started, as any coroutine has. A host that sets an instruction budget later doesn't bind the jobs it has.
  - Time is a sum of `double`s: ten ticks of 0.1 aren't quite 1, and `wait(1)` takes eleven.
  - An awaited task's result counts against the memory limit when the job gets it, and not before.
  - Stopping a job doesn't cancel the .NET task that it waits for.
  - A host that blocks on `RunAsync`'s task on the pumping thread waits for ever, and code after its `await` isn't on that thread unless a `SynchronizationContext` sees to it.
  - A method whose task isn't done has been called by the time a caller that is no job gets its error.
- **Revisit if:** hosts want `IAsyncEnumerable`, or tasks cancelled with their job; or have so many jobs awaiting tasks that looking at them shows.

### D-097 Finalizers: `__gc` runs on the engine's thread, from a queue that .NET's finalizers fill
- **Decided:** as D-031 planned, with the details that it left open (`add-userdata-finalizers` has the full design):
  - **A small object beside the userdata has the .NET finalizer,** so other userdata don't pay for one. It only puts the userdata in a queue without locks, which brings it back.
  - **A userdata has one if its metatable has a `__gc` when it gets it,** as from Lua 5.2 on, or if `newproxy` made it with a metatable. 5.1 looks when the userdata dies, but .NET must know before. `KeepForFinalizer` is for a host whose `__gc` comes later. Bound objects have none: an object could cross again while its old userdata waits.
  - **Handlers run** in `collectgarbage`, `Collect`, `RunFinalizers` and the scheduler's pumps, and when a script makes another such userdata or has its memory measured while some wait. The newest go first, each once, and none once the engine is disposed.
  - **Errors** in `collectgarbage` are raised in its caller. Others go to `HandlerError`, or without it to whoever caused the pass.
  - **A weak table keeps a dead userdata as a key until its handler has run** (§2.10.2), through a weak handle that still gives an object .NET has found dead. A weak table that comes back with a userdata keeps its handles: its finalizer waits once for another collection, and then leaves the store to the engine's thread, which empties it if a measurement doesn't reach it.
  - **Dropped files are closed,** and a function that opens one at the open-file limit has .NET collect first.
- **The memory limit was the hard part.** Garbage doesn't count, so neither can a userdata that waits, or scripts are refused memory because .NET has just found what they dropped. But a script can still store data under it. An early version let a script hold 200 MB under a limit of 8 MB. Reviews found four ways:
  - filling waiting userdata, which a script reaches through weak keys, or through metatables it kept: their growth counts;
  - the same in a loop without .NET calls, where no handler can run: the same;
  - dropping weak tables beside such userdata, each of which kept every dead table waiting: a table waits only once;
  - moving data from one dead userdata to the next in handlers, so that it is garbage at every measurement: now and then .NET collects before and after a pass, and what waits after it counts in full. If that is too much it is dropped, with "not enough memory" unless an error or an exit ended the pass: raised over an `os.exit`, it let a script catch its own exit.
- **Alternatives:**
  - Running handlers on .NET's finalizer thread: it races with the engine.
  - A finalizer on every userdata: .NET charges for it at each allocation.
  - Counting all that waits: the stress run below was then refused memory under the server collector.
  - Counting none of it: the attacks above.
- **Evidence:** `base/finalizers`, recorded from PUC-Rio; six lines of the official suite no longer skipped; `FinalizerTests`. A stress run of a million handlers with weak tables, under .NET's workstation and server collectors, found nothing wrong. CI found a script refused memory for its garbage where .NET's young generation is large, so the runtime's and library's tests also ran with one of 256 KB and of 256 MB (`DOTNET_GCgen0size`). The NativeAOT harness's output equals the JIT's. `FinalizerBenchmarks`, `BindingBenchmarks` and `ScriptBenchmarks` before and after, two runs each. AMD Ryzen 7 8745HS, .NET 10.0.16, Linux, three launches of six 250 ms iterations on two cores:

  | Work | Before | After |
  |---|---:|---:|
  | 1,000 `newproxy()` | 34 µs, 39 KB | 33 µs, 47 KB |
  | 1,000 `newproxy(p)`, no `__gc` in the metatable | 45 µs, 39 KB | 184 µs, 121 KB |
  | 1,000 `newproxy(p)` whose `__gc` runs | not run | 337 µs, 125 KB |
  | 1,000 writes of a new weak key | 177 µs | 174 µs |
  | a new .NET object crosses to Lua | 112 ns, 116 B | 118 ns, 124 B |

  The scripts `fib`, `closures`, `coroutines`, `strings` and `frame_ai` are within 2%, less than the difference between runs, and allocate the same.
- **Costs:**
  - A userdata has a field more, 8 bytes, and one with a finalizer costs 64 bytes and about 0.3 µs in all.
  - When a handler runs depends on .NET's collector, so a replay can differ.
  - An engine that runs finalizers has .NET make a full, blocking collection for each half of its limit allocated, but no more than .NET makes by itself, and a second if dead userdata held much. `AllowCollect` doesn't prevent these. An engine can hold several times its limit in between.
  - What a handler brings back isn't in all ways what it was: the design lists the differences from 5.1.
  - A dropped engine with both finalizers and weak tables goes in three collections.
- **Revisit if:** a host shows that these collections cost it frames, or needs `__gc` on bound objects.

### D-098 LuaJIT 3's syntax, as LuaJIT 2.1 has it
- **Decided:** all of the syntax that D-076 left for later is on by default (`add-luajit-3-syntax` has the full design). The pinned LuaJIT decides what compiles, what it does and what the messages say. 5.1 code compiles to the same instructions and lines as before.
- **Answers to the design's open questions:**
  - **A line directive can rename a chunk the host loaded,** as in LuaJIT. `ChunkName` on `LuaFunction` and `LuaCallLevel` keeps the name the host gave.
  - **The bit operators refuse numeric strings,** as the binary does, although LuaJIT's documentation says otherwise.
  - **A method call in `a ? || -> o:m() : c` is rejected,** and so is `|| -> n += 1`. A `goto` past a `const` jumps into a local's scope. A directive's largest line is 2147483379.
- **What follows LuaJIT though it looks odd:** `a +== 1` adds 1; `return f?.()` gives one result; `?:` can't be nested in its middle without parentheses; after `(c ? t.a : t.b)()` the error names `b` whichever was called.
- **What differs from LuaJIT:**
  - `const` or `continue` with `(` on the next line keeps 5.1's "ambiguous syntax" error, as every other name does.
  - `a, b = 9, f?.()` loses the 9 in LuaJIT, which is a bug there.
  - A function defined on line 0 isn't a main chunk, and a file's first line `# a comment` or `# 2024 My script` is still skipped.
  - 5.1's hidden `arg` may be assigned in a function under `const arg`.
  - Nesting keeps 5.1's limit (D-046), and jumps reach further.
- **Long chains compile in linear time.** PUC-Rio and LuaJIT add each jump of `and`, `or`, `elseif`, `break` and `?.` at the end of a list that they walk. looah adds it at the front, which gives the same code. For 60,000 `and`s that is 0.04 s, not 3.5 s, and nothing can interrupt a `load`.
- **The bit operators are one case of the interpreter's loop, which calls a helper** (design D10's fallback). With a case each in the loop, scripts that don't use them got slower.
- **Naming the variable in an error is a loop, not recursion.** It follows a jump for each term of `g == nil and g == nil and ...`, which is flat in the source, so no nesting limit bounds it. A recursive version overflowed a 1 MB stack at 30,000 terms, before the change landed.
- **Alternatives:** calling the `bit` library's functions for the operators (a global can be replaced, and a call costs more); an opcode that tests for nil (each tier would carry it, and `EQ` with nil is exact).
- **New public API:** `LuaFunction.ChunkName`, `LuaCallLevel.ChunkName`, `LuaEngine.StartsWithLineDirective`, `LuaBits.ToInt32`.
- **Evidence** (AMD Ryzen 7 8745HS, .NET 10.0.16, Linux; `ScriptBenchmarks`, `BitOperatorBenchmarks` and `FrontEndBenchmarks` with 3 launches of 6 iterations a round; before is 6a050e4):
  - **Behaviour:** the scripts in `luajit/syntax` and `luajit/debug/directives.lua` match the pinned LuaJIT. So did about 36,000 random programs and 160,000 mutated token sequences, compared once in review, apart from the differences above and faults that were then fixed.
  - **Scripts:** other work on the machine slowed whole runs of both versions, by up to twice, so this compares each script's fastest launch over all rounds. With the helper (4 rounds) every script is within 2% of before, with the same allocations. With a case each (2 rounds), nbody and strings were 4% slower, and by the median 6%.
  - **Bit operators:** 100,000 rounds of 11 operations take 6.3 ms and allocate nothing, against 34 to 36 ms through the `bit` library. A case each took 6.2 ms.
  - **Compiling 5.1 code is about 12% slower** (a 44 µs script takes 50 µs) and allocates 2% more. No single step accounts for it: there are more tokens, operators and node fields.
  - **Growth:** twice the source takes twice the time for chains of `and`, `&&`, `||`, `?.`, `elseif` and `break` of 10,000 to 60,000 parts.
  - **NativeAOT:** the harness prints what the JIT prints, with no publish warnings. It is 5,126,888 B, from 5,098,056 (+0.6%).
- **Revisit if:** LuaJIT changes the syntax before 3.0 (the pinned build decides until then), the slower compiling shows in a host's load times, or a tier that compiles can put the bit operators inline.

### D-099 The runtime compiler returns to the loop, and is bounded in stack, size and memory
- **Decided:** `Looah.IlTier` compiles hot functions as D-032 and D-033 chose, with these differences (`add-il-tier` has the full design):
  - **Compiled code never nests an interpreter loop and has no `try`.** For whatever it can't do directly it saves its frame and returns to the loop, which enters it again at the saved `pc`. Yields, raised errors, collections, metamethod frames and `pcall` then need nothing of their own, a running loop can go on compiled, and `MaxNesting` counts the same in each tier.
  - **Its use of the .NET stack is measured, not counted in frames:** it starts only within 64 KB of the engine's outermost loop (32 KB in a 32-bit process), which is half of what .NET makes sure of before a nested loop.
  - **Functions that the .NET JIT wouldn't optimize stay interpreted.** The JIT gives up past fixed counts of IL bytes, instructions, basic blocks and uses of locals, and the emitter counts the same. That is from about 400 Lua instructions on, depending on what they do.
  - **The JIT runs on the compiling thread,** through `RuntimeHelpers.PrepareDelegate`. `CreateDelegate` alone leaves it to the first call, on the engine's thread.
  - **Compiled code has a limit of its own,** 32 MB for each engine as looah estimates it. Under `MaxMemory`, a script could run out of memory in one tier and not in the other.
  - **A thread with a hook is interpreted,** so a host that always sets an instruction budget gains nothing yet.
- **Alternatives:**
  - The spike's nested loops: each reason to leave a loop would need handling twice, and nesting errors would differ between tiers.
  - A limit of 128 compiled frames: a test with the largest functions overflowed a 256 KB stack with 18.
  - Saving the `pc` before each instruction that can run out of memory: a store on the hot path, for one line of a traceback. So that line isn't exact in either tier, and can differ between them.
- **New public API:** `LuaRuntimeCompiler`, `LuaIlCompiler`, `LuaIlCompilerOptions`, `LuaEngineOptions.Compiler`.
- **Evidence** (AMD Ryzen 7 8745HS, .NET 10.0.16, Linux; `ScriptBenchmarks` with 3 launches of 6 iterations a round, medians; before is b470f1b; other work ran on the machine during the first rounds):
  - **Behaviour:** the conformance corpus, the official suite and the tests of the runtime, the library and the generators pass with every function compiled at its first call, and soon after.
  - **The interpreter is unchanged** (2 rounds): each script takes 0.95 to 1.01 of the time before, with the same allocations. `frame_ui` isn't comparable, since its runs before were disturbed.
  - **Compiled against interpreted** (1 round): loops 8.1 against 21.2 ms, tailcalls 62 against 88, nbody 44.7 against 59.2, frame_particles 0.095 against 0.123, fib 13.7 against 17.3, frame_events 0.0104 against 0.0130, spectral 20.0 against 24.3, closures 8.4 against 10.2, frame_ui 0.034 against 0.040, strings 2.49 against 2.77, frame_ai 0.0140 against 0.0154, coroutines 2.40 against 2.58. pcall_error (1.11 against 1.05) and pcall_ok (4.74 against 4.22) are slower: each `pcall` leaves the compiled code and enters it again. Allocations are equal.
  - **NativeAOT:** the harness prints what the JIT prints, with no publish warnings and nothing of the compiler in the binary. It is 5,143,304 B.
- **Since D-100:** fields, globals, calls and `pcall` are faster in compiled code, and `pcall` doesn't leave it any more.
- **Since D-101:** a thread whose hook has only count events runs compiled code too.
- **Revisit if:** a new .NET version moves the JIT's limits.

### D-100 Compiled code remembers where each field was, by number, and has short paths for calls
- **Decided** (`speed-up-compiled-code` has the full design):
  - **Each instruction with a constant name has a `FieldSite`:** the id of a layout (D-038) that has the key and its slot, or the index of a node; and the ids of the last two layouts without the key, for inherited methods. It is a hint, tested at each use, so nothing is told when a table changes.
  - **Ids, not references.** A site that held a layout would keep it alive, and with it room under the engine's cap. An engine never uses an id twice.
  - **The first 128 sites of a function are inline.** Each takes some of the 1,024 locals that the JIT keeps in registers; with 700, a frame took 13 KB. The rest call a helper, which uses the site too.
  - **Calls, returns and tail calls have a short path** for a fixed number of arguments, no varargs and at most one result. `pcall`, `xpcall` and `__call` run a compiled function without the loop.
  - **Handlers of `__gc` run at the same instructions in each tier.** So an access that no metamethod can affect doesn't look at whether the loop is to be left, and a store to a table with a metatable does.
- **Alternatives:**
  - Checking the key found in the remembered slot instead of an id: one more load each time, and nothing for absent keys.
  - Several layouts for each site: more code at each access, and no script measured needs it.
  - Clearing only the new frame's registers that the caller didn't have: wrong, since old temporaries of a larger frame further down can lie there. The official suite found it in a Debug build.
  - Sites in the interpreter: left out, as they need room in the bytecode or beside it.
- **Evidence** (AMD Ryzen 7 8745HS, .NET 10.0.16, Linux, a quiet machine; `ScriptBenchmarks`, 2 rounds in turn, each 3 launches of 6 iterations; medians; before is dc6798b):
  - **Compiled, before and after, in ms:** fib 13.6 and 11.2 (0.82), nbody 45.0 and 37.6 (0.84), pcall_ok 4.54 and 3.82 (0.84), closures 8.10 and 7.03 (0.87), spectral 19.9 and 17.6 (0.88), frame_events 0.0104 and 0.0092 (0.88), frame_ui 0.0342 and 0.0313 (0.92), tailcalls 61.6 and 58.0 (0.94), coroutines 2.40 and 2.29 (0.96), frame_ai 0.0139 and 0.0134 (0.97), frame_particles 0.0959 and 0.0934 (0.97), pcall_error 1.05 and 1.03 (0.98), strings 2.47 and 2.46 (0.99), loops 8.09 and 8.10 (1.00).
  - **The interpreter** takes 0.97 to 1.02 of the time before, except coroutines with 1.04 (2.50 and 2.60 ms). fib takes 1.02. Their instructions grew by less than 1%, and the loop itself didn't change, so the rest is probably where the JIT put the code.
  - **Allocations** are the same in both tiers.
  - **Behaviour:** `tables/fields-from-one-place.lua`, recorded from PUC-Rio, sends one instruction through every kind of table and change. A review compared the tiers on 2,640 generated scripts. It found one difference, in when a `__gc` handler runs, which is fixed and tested.
- **Revisit if:** scripts are found whose instructions meet many layouts, or profiles show the frame's bookkeeping, which is still most of a call, holding real scripts back (registers in .NET locals).

### D-101 Under a count hook, a second compiled form counts its instructions ahead
- **Decided** (`compile-under-count-hook` has the full design), because a host that runs untrusted scripts always sets an instruction budget, and D-099 left those interpreted:
  - **A function has two compiled forms,** one that counts and one that doesn't, each compiled when it is needed. Code without a hook costs what it did.
  - **Instructions without a jump in or out between them pay together, at their start.** If an event would come within them, the code returns to the loop, which interprets up to the event and runs the hook. So the hook comes before the same instruction as in the interpreter, with the same frames.
  - **Whatever can see the countdown finds it exact.** What always calls into the runtime ends such a segment, and a slow path in the middle of one gives the rest back first.
  - **Only for hooks with count events alone.** Under line, call or return events everything is interpreted, and compiled code that is running is left when a hook gets one of those.
- **Alternatives:**
  - One form that tests for a hook: every script would pay.
  - Counting only at jumps back and calls: cheaper still, but the hook would come elsewhere than without a compiler, and tiers must not differ.
- **Evidence** (AMD Ryzen 7 8745HS, .NET 10.0.16, Linux, a quiet machine; 2 rounds, each 3 launches of 6 iterations; medians; before is 4065000):
  - **With a hook every 10,000 instructions** (`BudgetBenchmarks`), interpreted and compiled, in ms: loops 22.1 and 8.63 (0.39), nbody 60.5 and 39.3 (0.65), fib 18.0 and 12.0 (0.67), closures 10.8 and 7.25 (0.67), tailcalls 90.6 and 62.2 (0.69), frame_events 0.0132 and 0.0092 (0.70), spectral 24.7 and 17.8 (0.72), frame_particles 0.126 and 0.097 (0.77), frame_ui 0.0405 and 0.0320 (0.79), pcall_ok 4.35 and 3.60 (0.83), coroutines 2.65 and 2.25 (0.85), frame_ai 0.0155 and 0.0133 (0.86), strings 2.70 and 2.40 (0.89), pcall_error 1.06 and 0.96 (0.90). Allocations are the same.
  - **What counting costs compiled code:** from 0.98 to 1.07 of the time without a hook.
  - **Without a hook:** the interpreter takes 0.99 to 1.01 of the time before. Compiled code takes 0.91 (pcall_ok) to 1.02 (fib, 11.3 and 11.6 ms).
  - **With a hook every few instructions** (a stopwatch, five scripts), compiled is no gain below about 20: 1.00 to 1.08 of the interpreter's time at 1, and 1.03 to 1.21 at 5. At 100 it is 0.49 to 0.81.
  - **Behaviour:** `CountHookTests` compares each event over the conformance corpus at three counts; with the give-back off by one, 267 of its 366 cases fail. A fuzzer compared events, frames, registers and output on generated programs whose hooks change, stop or raise. It found one difference, a hook that gets line events while compiled code runs, which is fixed and tested; 10,000 more programs then showed none.
- **Revisit if:** hosts want line or call events from compiled code.

### D-102 Scripts compiled at build time come as explicit sets with their source, and are checked by a fingerprint
- **Decided** (`add-build-time-lua` has the full design). D-035's third back end and D-036's lookup order stand, with these differences:
  - **An assembly has each script's source, not its IR.** The engine compiles the source as any other, and uses the generated methods only if they were made from the same instructions, which a fingerprint tells. So there is no second format of a chunk to verify, and a library built with another version of looah is interpreted, not wrong.
  - **A set is a class marked `[LuaScripts("folder")]`,** which the host gives to `engine.Load` or to the `package` library. The spike registered scripts in a static list from a module initializer: every engine would see every library's scripts, and R9 forbids it.
  - **The generated code calls the IL tier's helpers,** which become public in `Looah.CompilerServices`, hidden from code completion. An engine without a compiler runs the tiered loop once it has loaded such a script.
  - **A Debug build has only the sources.** .NET wouldn't optimize the methods, so they would be slower than the interpreter, and compiling them is most of the build's cost.
  - **A function that .NET wouldn't optimize is interpreted,** from about 500 to 3,000 Lua instructions on, and the build says so.
  - **What each load binds to the generated code** (a delegate, field sites and entry points per function) isn't script memory, so that a script runs out of that in every tier alike. An engine holds 32 MB of it at most, by estimate. Scripts loaded past that are interpreted until earlier loads are collected.
  - **A script that isn't UTF-8 is an error.** Roslyn has decoded the file before the generator sees it, so its bytes are lost. As a warning, the missing script would show only when something requires it.
- **Alternatives:**
  - The IR as a blob: loading would be faster, but the runtime can't check it against anything.
  - Private helpers with `UnsafeAccessor` in the generated code: the same access with more steps, and names that nothing checks.
  - A counting form of the generated code (D-101): twice the size. Under a count hook these scripts are interpreted, or compiled by the IL tier where there is dynamic code.
- **New public API:** `LuaScriptsAttribute`, `LuaScript`, `LuaScriptSet`, `LuaEngine.Load(LuaScript, …)`, `LuaPackageOptions.Scripts`, and the namespace `Looah.CompilerServices`.
- **Evidence** (AMD Ryzen 7 8745HS, .NET 10.0.16, Linux; `ScriptBenchmarks`, medians of 3 launches of 6 iterations, 2 rounds for what is compared with 5ad95cc):
  - **Build-time code against the interpreter, under the JIT:** loops 0.39, closures 0.67, tailcalls 0.67, fib 0.69, frame_events 0.69, nbody 0.71, spectral 0.72, frame_particles 0.78, frame_ui 0.80, coroutines 0.86, pcall_ok 0.88, frame_ai 0.88, strings 0.91, pcall_error 0.95 of its time. That is the IL tier's speed, within 5% for all but nbody (0.63 there). Allocations are the same.
  - **Under NativeAOT** (`Looah.AotHarness bench`, a stopwatch, one run): loops 0.42, bitops 0.51, fib 0.60, nbody 0.60, closures 0.65, tailcalls 0.65, frame_particles 0.67, frame_events 0.69, spectral 0.71, frame_ui 0.76, frame_ai 0.89, strings 0.91. Scripts that spend their time in the string library gain nothing.
  - **The interpreter and the IL tier** take 0.97 to 1.02 and 0.96 to 1.03 of the time before.
  - **Loading** costs 8% more than from source: nbody 50.1 against 46.4 µs, and 113 against 108 KB.
  - **Size:** the corpus and the bench scripts, 281 KB of Lua, add 3.5 MB to a NativeAOT binary. The corpus alone, 267 KB, becomes 8.1 MB of C# and 1.45 MB more of IL, and adds about 2 to 3 s to its project's build.
  - **Behaviour:** the corpus and the official suite pass on generated code, and the harness prints the same under NativeAOT and the JIT.
- **Revisit if:** hosts can't ship their scripts' text, load time shows, or size keeps real script sets from being compiled.

## Releases

### D-103 Two packages: Looah, and the optional Looah.IlTier
- **Decided** (`add-packages`):
  - **`Looah` has the front end, the runtime, the standard library and the generators.** The runtime uses the front end's internals, and generated code calls the runtime's helpers, so they must be of one version. In one package they always are. Opening the standard library stays the host's choice, whatever is in the package.
  - **`Looah.IlTier` is a package of its own,** as it is an assembly of its own (D-034), and depends on exactly its version of `Looah`, whose internals it uses.
  - **Symbols are in the assemblies.** GitHub Packages takes no symbol packages.
  - **The contents are a hand-written `.nuspec`** in `packaging/`, since a project file can't express the exact dependency without relying on NuGet's internal targets.
  - **Pushes to `main` publish previews to GitHub Packages.** Only releases go to nuget.org, where a version can't be deleted. It is reached by trusted publishing, without a stored key.
- **Alternatives:**
  - One package per assembly: `Looah.Frontend` would have no public type, and NuGet would accept versions that don't fit together.
  - Everything in one package: hosts that can't use dynamic code would ship the compiler too, unless they trim.
- **Evidence:** `tools/pack.sh` installs both in a project outside the repository, which runs under the JIT and as a NativeAOT binary, using each generator. `Looah` is 0.8 MB and `Looah.IlTier` 30 KB.
- **Revisit if:** hosts want the runtime without the standard library.

### D-104 The agent plugin lives here, and its samples are tested
- **Decided** (`add-agent-plugin`):
  - **One plugin, `looah`, with three skills:** embedding, sandboxing and scripting. The person who writes a mod isn't the one who writes its host.
  - **In this repository,** so that a change to looah and to what agents are told about it is one pull request.
  - **Built the way of the maintainer's `agent-plugins` repository,** with its tool copied unchanged: canonical sources, and committed packages for Claude Code and Antigravity, which both install from the repository as it is.
  - **Its C# samples are the guide's,** checked by the same test. **Its Lua samples run on looah,** and their output was recorded from LuaJIT.
  - **No release of looah for it.** The plugin has a version of its own, raised by hand.
- **Alternatives:**
  - In `agent-plugins`: nothing there would notice a sample that a change here breaks.
  - One skill for everything: an agent would read about bindings to write ten lines of Lua.
  - Samples of its own: a second set to test, for no gain.
  - An instruction budget as the setup for mods, as the guide had it: it doesn't bound time. The guide and the skill now start with a time limit, a clock checked in the count hook.
- **Evidence:**
  - `claude plugin validate` and `agy plugin validate` accept both packages.
  - **The time limit** (AMD Ryzen 7 8745HS, .NET 10.0.16, Linux, a stopwatch): of ten hostile scripts under 50 ms, with the sample's options, the worst returned after 250 to 296 ms in three runs (`gsub` in a loop), the others within 103 ms. Under a budget of 1,000,000 instructions and similar limits, a loop over a backtracking pattern ran for more than 12 s.
- **Revisit if:** `agent-plugins` changes its tool or its layout, or another agent needs a package.

### D-105 The public API shows people what is for people
- **Decided** (`tidy-public-api`), in the review of `docs/api.md` before the first release:
  - **What only generated code calls is in the namespace `Looah.Interop`.** The call context's members for it are static methods of `LuaCallSupport`, which take the context by reference. `ILuaMarshaler<T>` and `LuaReading` stay in `Looah`, as hosts write conversions with them.
  - **A conversion is an `ILuaMarshaler<T>`,** whether an attribute names it or a host registers it. `LuaConverter<T>` is gone, and with it a conversion that keeps state in an object of its own.
  - **What only libraries need of the engine is on `ILuaLibrarySupport`,** which the engine implements explicitly, so it shows only after a cast. The standard library still uses nothing that another library can't.
  - **What throws is named `Throw…`,** beside `Raise`, which returns.
  - **`ReadOnly` on a method, an event or in a contract is a build error** (LUA004). It did nothing there.
  - **Public XML documentation has no numbers of decisions, rules or designs.** They are in ordinary comments beside it.
- **Alternatives:**
  - Hiding these members with `[EditorBrowsable]`: Visual Studio hides them only from other solutions, and they stay in the documentation of the type.
  - An interface on the call context too: it is a `ref struct`, which can't be cast to one.
- **Evidence:** not benchmarked: the methods moved with their bodies unchanged.
- **Revisit if:** hosts need a conversion that holds state.

### D-106 The short ways into the engine, and a time limit
- **Decided** (`add-host-conveniences`), the rest of the review of `docs/api.md`:
  - **`Run` runs a script and returns its first result; `LoadOrThrow` gives the function.** Both throw a syntax error as a `LuaException`. `Load` keeps its closed result, for hosts that treat a syntax error apart. `Run` takes a file's plain name; the others keep Lua's `@` and `=`.
  - **`SetGlobal` and `GetGlobal` convert as typed calls do,** and are raw, as the host's other access to tables is.
  - **A `[LuaObject]` class needs no registration.** Each object gives its own binding. From Lua, a userdata converts only if that binding made it or one that extends it, so that a round trip through the host uncovers nothing. A registration still decides for the type it names, and only for that.
  - **`LuaEngineOptions.TimeLimit`, off by default, bounds time rather than instructions.** It is a count hook of the engine's own, every 1,000 instructions, over a `TimeProvider`. Each entry from the host starts the time anew, and an entry inside another doesn't. So a tick's jobs share one limit, and each handler of an event has its own, as .NET raises the event and the engine doesn't see it. Nothing else can set a hook then.
  - **Its exception derives from `LuaExitException`,** which no script can catch, so that hosts have one type to let through.
  - **A disposed engine throws** when asked to load, call or resume. A running script goes on to its end; delegates of its functions do nothing, as before (D-093).
- **Alternatives:**
  - `MaxInstructions`, as the review first proposed: it doesn't bound time (D-104), and a count hook gives it already.
  - A default limit: a tool that runs a script of its own for a minute would fail, and only on slow machines.
  - Generating the registration: the engine would have to be told of each assembly.
- **Evidence:** not benchmarked, as the user asked: without a limit an entry still tests one flag. The figures for a hand-written limit of the same form are in D-104.
- **Revisit if:** hosts want a time limit and a hook of their own at once.

### D-107 A job's task fails with what stopped the job
- **Decided:** an exception that no script can catch (a time limit, `os.exit`, out of memory) fails the task of `RunAsync`. The call that ran the job still throws it. Before, the task was cancelled (D-096), and the code that awaited it couldn't tell a time limit from a stop by the host. `Stop`, a token and disposal still cancel it.
- **Consequences:** a job that awaits such a task (`c.Await`) is stopped by the same exception, as if it had called the function. No `pcall` catches it there either.
- **Alternative:** an `OperationCanceledException` around it, which a script that awaits could catch: a script could then outlive the limit of a job that it waits for, but not of a function that it calls.

### D-108 A contract's methods can return tasks, on the scheduler it is registered with
- **Decided** (`add-contract-tasks`): a method of a `[LuaContract]` interface that returns `Task`, `Task<T>`, `ValueTask` or `ValueTask<T>` runs the table's function as a job, as `RunAsync` does.
  - **`RegisterContract` takes the scheduler,** one for each interface and engine. An engine can have several, such as one for the game and one for menus, so it can't choose. Without one, registering an interface that has such methods is an `ArgumentException`.
  - **A contract looks its scheduler up at each call,** by its class, as contracts are also made without the registration: as parameters, as members of others, and with `new`. For a class that was never registered, the call throws an `InvalidOperationException`.
  - **What the script does wrong fails the task,** also what goes wrong before there is a job, such as a missing function. The call throws what the host does wrong, and what no script can catch (D-107). An `async` body in the interface has that in its own task, so the generated method looks there and throws it.
  - **Starting a job counts as an instruction and runs a due count hook,** as does each use of a contract. Errors that fail tasks don't unwind, so a host function that starts two jobs that call it again made 2^200 calls without one Lua instruction, which no time limit or budget saw. It was so for `RunAsync` in a host function before.
  - **An exception that no script can catch passes nested jobs in a filter.** Each job caught it and threw it again, which takes more stack at each level: 60 nested jobs ended the process on a stack of 1 MB.
- **Alternatives:** the first scheduler made for an engine as its default, which would silently be the wrong one for menus; a scheduler for the whole process, which would mix up engines; one for each object, which a conversion has no way to give.
- **Costs:** the host can stop such a job only by disposing the scheduler, as the caller has no `LuaJob` and no token. A property can't be a task. `[LuaMarshal]` on such a method converts what the task gives, as for a bound method. A host's own `async` method, outside a contract, still has such an exception only in its task.
- **Evidence:** `TimeLimitTests` and `GeneratedContractTaskTests` have both cases. A contract without such methods has the same generated code as before, but each use now also tests whether a count hook is due. `ContractBenchmarks` and `SchedulerBenchmarks.StartShort`, before and after, on the machine of D-095, the mean of three alternating runs of ten 250 ms iterations on two cores. No use of a contract allocates, and a job as much as before, 88 bytes:

  | Use | Before | After |
  |---|---:|---:|
  | a contract's method | 63 ns | 66 ns |
  | an optional method the table lacks | 24 ns | 25 ns |
  | read, write a property | 6 ns, 13 ns | 6 ns, 12 ns |
  | start a job that ends at once | 82 ns | 86 ns |

  The last row includes a charge of 256 bytes against the memory limit, for what a job takes beside its thread. Before, only a measurement counted them, so jobs started between two of them could pass the limit by that much each.
- **Revisit if:** hosts want to pass a `CancellationToken`, or need one interface on two schedulers.
