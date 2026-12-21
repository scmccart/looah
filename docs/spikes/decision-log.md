# Spike decision log

Decisions taken while running the M0 spikes (`openspec/changes/spike-*`) without the maintainer in the loop. Each entry: what was decided, the alternatives, the evidence, and when to revisit. Newest last. Results files (`spikes/*/RESULTS*.md`) hold the full numbers.

## Process

### D-001 Run spikes sequentially in dependency order
- **Decided:** values → generated marshalers → interpreter dispatch (mini-vm) → table layout → interop calls and coroutines → interop type coverage → tiered IL compiler → build-time compiler. One squash-merged PR per spike.
- **Alternatives:** parallel worktrees with subagents (faster, more tokens, benchmarks competing for CPU).
- **Evidence:** maintainer chose the default (2026-12-20).
- **Revisit if:** a spike blocks for long on something external.

### D-002 Spike PRs use non-releasable commit types
- **Decided:** spike PRs are titled `test(<scope>): …` or `chore(<scope>): …`, not `perf`/`feat`/`fix` as the proposals' follow-ups suggested.
- **Alternatives:** `perf(...)`, which would make release-please open a `0.1.0` release PR for throwaway code.
- **Evidence:** `release-please-config.json` changelog sections; `perf` is a releasable type.
- **Revisit if:** spike code ever becomes product code (it shouldn't).

### D-003 Benchmark depth
- **Decided:** BenchmarkDotNet `ShortRun` for exploratory comparisons; default (full) jobs only for the benchmarks that decide a recommendation. Machine and runtime recorded in each results file.
- **Alternatives:** full runs everywhere (hours of CPU on the maintainer's machine).
- **Evidence:** maintainer chose the default.
- **Revisit if:** a deciding result is within noise of the runner-up; then rerun it with a full job.

### D-004 Shared spike build settings and CI
- **Decided:** `global.json` pins SDK 10.0.405 (roll forward within 10.0 feature bands) and selects Microsoft.Testing.Platform for `dotnet test`. `spikes/Directory.Build.props` (warnings as errors, not packable) and `spikes/Directory.Packages.props` (central versions) are shared by every spike. `.github/workflows/spikes.yml` builds and tests every `spikes/*/Spike.slnx`; benchmarks are not run in CI.
- **Alternatives:** per-spike package versions (drift between spikes); running benchmarks in CI (noisy shared runners).
- **Evidence:** xUnit v3 docs: MTP for `dotnet test` on SDK 10 is selected through `global.json`; `xunit.v3.mtp-v2` targets MTP v2.
- **Revisit if:** product projects arrive (they get their own props and CI).

### D-005 Changes stay unarchived until reviewed
- **Decided:** spike changes are applied and landed but not archived; the maintainer archives after reading the results.
- **Evidence:** maintainer chose the default.

## Value representation (`spike-value-representation`)

### D-006 Test projects set `OutputType` themselves
- **Decided:** removed the `IsTestProject` → `OutputType Exe` condition from `spikes/Directory.Build.props`; each test csproj sets `<OutputType>Exe</OutputType>` (and `<Using Include="Xunit" />`).
- **Alternatives:** keep the condition (it never fires: `Directory.Build.props` is evaluated before the csproj sets `IsTestProject`); move it to `Directory.Build.targets`.
- **Evidence:** the values test project failed with "must be executable" until the csproj set it.
- **Revisit if:** there are enough test projects that a `.targets` file pays for itself.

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

### D-009 Value layout: C (16-byte NaN-boxed, `default` is nil), B as fallback
- **Decided:** `{object? Ref; ulong Bits}`, scalars NaN-boxed and XOR-keyed so all-zero bits decode to nil.
- **Alternatives:** A (16 B, sentinel objects as tags: pays a GC write barrier on every number store); B (24 B, explicit tag: same store cost as C, fastest arithmetic, 50% larger); D (8 B, boxed: allocates on arithmetic, +24% time and +62% allocation on the workload).
- **Evidence:** `spikes/value-representation/RESULTS.md`: micro tables (JIT and AOT), `CORINFO_HELP_ASSIGN_REF` in A's disassembly and not in B's or C's, synthetic workload. A, B and C tie on the synthetic workload, so the call rests on the store barrier and size.
- **Revisit if:** the interpreter-dispatch spike measures C's decode as a real cost in the dispatch loop (then B), or if 5.4 integers come into scope (C's `IsNumber` would need a `Ref` check).

### D-010 Strings: bytes, interned up to ~40 bytes
- **Decided:** Lua strings are byte strings; short ones (≤ ~40 bytes) are interned (reference equality, cached hash), long ones are uninterned with a lazily cached hash.
- **Alternatives:** UTF-16 `string` (inaccurate: `#"é" == 1`); Latin-1 in `string` (accurate and fastest at concat, but uncached hashes 16× slower than interned and allocating); intern everything (one-off long strings would grow the table).
- **Evidence:** `LuaStringTests` accuracy gate; string micro and workload tables (interned: 23 KB allocated and zero gen0 collections against 1.75–3.4 MB for the others).
- **Revisit if:** the table-layout or interop spikes find the intern lookup on concat or on .NET → Lua conversion on a hot path.

## Generated marshalers (`spike-generated-marshalers`)

### D-011 Generators compile against Roslyn 5.0.0
- **Decided:** `Microsoft.CodeAnalysis.CSharp` is pinned to 5.0.0 (the .NET 10 GA compiler) for generator projects, and `Microsoft.CodeAnalysis.Analyzers` to 5.3.0; generators target `netstandard2.0` with an `IsExternalInit` polyfill for records.
- **Alternatives:** 5.13.0 (latest), which would refuse to load in any SDK or IDE older than its compiler.
- **Evidence:** a generator only loads in hosts whose Roslyn is at least the version it references; SDK 10.0.405 ships Roslyn 5.9. Nothing in the spike needs an API newer than 5.0.
- **Revisit if:** a needed API (for example, newer incremental-pipeline helpers) only exists in a later version.

### D-012 Reflection baseline is its own library, shared by tests and benchmarks
- **Decided:** `Looah.Spike.Reflection` holds the reflection implementation, annotated `[RequiresUnreferencedCode]`/`[RequiresDynamicCode]`; tests and benchmarks reference it, AotSmoke doesn't.
- **Alternatives:** inside the benchmarks project only, as task 3.4 put it; then the reflection code couldn't run the shared test cases, and a fast-but-wrong baseline would go unnoticed.
- **Evidence:** `ReflectionShapeTests`, `ReflectionMarshalerTests` and `ReflectionObjectTests` run the same cases as the hand-written and generated classes.
- **Revisit if:** never needed outside the spike (it isn't product code).

### D-013 Shape member semantics on read
- **Decided:** a missing key leaves a settable member at its initializer value; a `required` member, or a positional-constructor parameter that is non-nullable and has no default, must be present (error `missing required key`); an `init`-only optional member that is missing gets `default(T)`, because an object initializer can't skip a member conditionally.
- **Alternatives:** generate one constructor call per presence combination (exponential); reflection-style post-construction assignment of `init` members (`Unsafe`/reflection, not AOT-friendly).
- **Evidence:** `Null_and_missing_optionals_are_nil_and_defaults`, `Required_members_must_be_present`, `Positional_record_uses_its_constructor`.
- **Revisit if:** real hosts rely on `init` members with non-default initializers; then emit a `with`-expression path for records or a diagnostic.

### D-014 Generated code calls marshalers' statics directly
- **Decided:** for `[LuaMarshal(typeof(M))]` and assembly `[LuaMarshaler]`s, the generator knows `M` and emits `M.ToLua(x)` / `M.TryFromLua(...)`; `ILuaMarshaler<T>` (static abstract) is the contract the generator checks, not a call site.
- **Alternatives:** a constrained generic helper `Convert<TM>()` (same code after specialisation for struct marshalers, more indirection to read); instance marshalers in static fields (interface dispatch per call).
- **Evidence:** `MarshalerBenchmarks` TwoMembers_* (static vs instance) in `RESULTS.md`.
- **Revisit if:** marshalers need per-host configuration (instances would then be required).

### D-015 Overloads: arity first, then Lua type tag; ambiguity is a compile error
- **Decided:** method groups dispatch on argument count, then on cheap tag tests (number/string/boolean/table/userdata-of-type) for same-arity overloads; overloads that the tags can't tell apart (`F(int)` vs `F(double)`) are diagnostic LUA003.
- **Alternatives:** try each overload's full conversion in order (what the reflection baseline does: slower, and order-dependent results); pick by "best numeric fit" (surprising for script authors).
- **Evidence:** `View_overloads_dispatch_on_arity_and_argument_type`, `Non_partial_type_is_LUA002_and_ambiguous_overloads_LUA003`.
- **Revisit if:** hosts need numeric-subtype overloads; then it needs Lua 5.3+ integers or an explicit `[LuaName]` split.

### D-016 Generate both copies and views; `__index` uses a string `switch`
- **Decided:** keep `[LuaTable]` (copy) and `[LuaTableView]` (live view) as separate opt-ins; generated `__index` matches keys with a C# string `switch` (the `Frozen` and `Interned` strategies stay in the spike only).
- **Alternatives:** copies only (a one-field read costs 512 ns and 664 B against 15 ns and 0 B); `FrozenDictionary` or identity dispatch (no measurable gain at 4–64 members, plus startup cost or a dependency on interning).
- **Evidence:** `spikes/generated-marshalers/RESULTS.md`, table shapes and `__index` dispatch; generated matches hand-written in every benchmark, AOT publish clean.
- **Revisit if:** the M1 VM shortens the index path (cached `__index`, typed accessors) enough that key matching shows up; then rerun `DispatchBenchmarks` with a full job.

### D-017 Interpreter: register bytecode, packed 32-bit words, one big `switch`
- **Decided:** the M1 interpreter executes a Lua 5.1-style register bytecode packed into 32-bit words (op 6, A 8, C 9, B 9 / Bx 18 bits), dispatched by one `switch` loop that keeps `pc`, `base`, code and constants in locals and reaches registers through `ref Value` plus `Unsafe.Add`.
- **Alternatives:** a stack bytecode (1.5–2.9× slower on every script); a handler table of `delegate* managed` (8–23% slower in the full run); 16-byte struct instructions (a tie on speed, 4× the size).
- **Evidence:** `spikes/mini-vm/RESULTS.md`, `DispatchFull` (default job) and `Dispatch` (ShortRun) tables; JitDisasm shows a jump table at every tier; NativeAOT within ~10% of the JIT.
- **Revisit if:** the debug-hook branch or full metatable checks change the per-instruction cost enough that a handler table's smaller methods start to win, or the IL tier makes interpreter speed matter less than its simplicity.

### D-018 Non-reentrant frames: Lua→Lua calls don't recurse in .NET
- **Decided:** each Lua thread owns a value stack and a `CallInfo` array; Lua→Lua calls push a frame and continue the same loop; only .NET→Lua entries start a loop. Recursion depth is a configurable frame limit (default 200,000), failing with a Lua "stack overflow" error.
- **Alternatives:** reentrant (one .NET call per Lua call): 7.8% faster on `fib`, the same elsewhere, but its depth before the execution-stack guard trips is 369–615 at tier 0 on a 1 MB thread (1.4–2.4 KB `Execute` frame), varies with tier and host thread, and suspending a coroutine would need a .NET thread or an unwind.
- **Evidence:** `RESULTS.md`, frame models; `RecursionTests` (150,000-deep recursion passes, unbounded recursion fails cleanly on both models); disassembly frame sizes.
- **Revisit if:** the interop-calls-and-coroutines spike finds .NET→Lua→.NET nesting so common that re-entry dominates; that changes the cost of host callbacks, not this choice for Lua→Lua calls.

### D-019 Conformance expectations come from an independent Lua, with hand-checked 5.1 exceptions
- **Decided:** spike corpus `.expected` files must equal MoonSharp's output (`OracleTests`); scripts headed `-- oracle: skip` (with the reason) hold behaviour where MoonSharp departs from Lua 5.1 and are checked by hand against the manual.
- **Alternatives:** record mini-vm's own output (would have hidden two compiler bugs the oracle found); require a native `lua5.1` binary (not on the dev machine or CI); NLua as oracle (it is Lua 5.4: integer formatting differs).
- **Evidence:** `lua51.lua` documents five MoonSharp departures (`%.14g` formatting, floored `%`, byte-wise string comparison, hex `tonumber`, assignment evaluation order).
- **Revisit if:** M1 vendors the official Lua 5.1 test suite, which supersedes this corpus.

### D-020 Front end stays netstandard2.0-compatible without System.Memory
- **Decided:** the lexer, parser and compiler build for `netstandard2.0` and `net10.0` from one source, with only an `IsExternalInit` polyfill; they use `string` and `List<T>`, not spans, because they run once per chunk.
- **Alternatives:** polyfill `Span` via System.Memory as the design expected (unneeded); a net10.0-only front end (would block the build-time compiler's source generator).
- **Evidence:** `spikes/mini-vm/src/MiniVm.Frontend` builds for both targets; `RESULTS.md`, front end portability.
- **Revisit if:** front-end speed matters (large mods loaded at startup); then measure before adding spans.

### D-021 Tables: Lua-5.1-style hybrid (array part + chained node array)
- **Decided:** M1 tables use an array part sized at rehash by Lua 5.1's "more than half used" rule, plus a power-of-two node array with chained scatter (Brent's variation, a downward free pointer). Removed keys stay as dead nodes until the next rehash, which keeps `next` valid while a traversal assigns or clears keys.
- **Alternatives:** an array part plus .NET `Dictionary` (ties on time, ~15% slower on `binary_trees`, about twice the memory on hash workloads, and `next` needs a cached enumerator); open addressing with stored hashes (ties on time, twice the memory at load ≤ 3/4).
- **Evidence:** `spikes/mini-vm/RESULTS-tables.md`: `LayoutsFull` (default job), `Layouts` (ShortRun), `TableSemanticsTests` including a 40,000-operation random model test, conformance on every layout, NativeAOT checksum match. B picks the same border as PUC-Rio 5.1.5 in all 20 border cases, and the traversal and metatable fixtures match PUC-Rio's output exactly (`corpus/tables/*.puc`, from `spikes/mini-vm/tools/puc-lua.ps1`).
- **Revisit if:** interned strings with cached hashes (D-010) change the balance on string-key workloads; rerun `LayoutsFull` then.

### D-022 No per-layout interpreter specialisation for tables
- **Decided:** the interpreter calls a single table class directly or through one virtual call. It is not generic over a table-ops type.
- **Alternatives:** an `ITableOps` struct type argument per layout, as the spike built (no measurable gain).
- **Evidence:** the `NodeVirtual` row in `RESULTS-tables.md` `Layouts` matches or beats the specialised `Node` on every workload.
- **Revisit if:** table access becomes cheap enough (interned keys, inline caches) that one indirect call shows up in a profile.

### D-023 Metatables cache `__index`/`__newindex`, cleared on any raw write
- **Decided:** a table used as a metatable caches the values (or absence) of `__index` and `__newindex`, with validity bits. Any raw write to such a table clears the bits. Further metamethods M1 adds join the same cache as extra bits.
- **Alternatives:** no cache (6–20% slower OOP method calls and instance writes); Lua 5.1's absence-only flags, invalidated by `__`-prefixed writes (doesn't help the common case where `__index` is present).
- **Evidence:** `MetaCache` benchmark and `MetatableCacheTests` (late `__index`, host writes, `rawset`, cache on and off give identical output) in `RESULTS-tables.md`.
- **Revisit if:** metatables get written in hot loops (the cache would thrash; measure).

### D-024 Weak tables on `DependentHandle`; the VM must clear dead stack slots
- **Decided:** `__mode` switches a table to a separate store built on `DependentHandle`: an ephemeron for weak keys, a weak handle for weak values. Strings and scalars are never weak. Hot paths never see weak tables. Because .NET collects the whole Lua heap, cycles through .NET objects need no special handling. The M1 VM must clear thread-stack slots above the live frames (on return or at a safepoint before collection), or objects referenced only from those slots stay alive.
- **Alternatives:** `ConditionalWeakTable` (no `next` traversal order, no weak values); `WeakReference` slots (no ephemeron semantics, so a value that refers to its key leaks it).
- **Evidence:** `WeakTableTests` (k, v, kv, ephemeron, a Lua↔.NET cycle collected; stale slots shown to keep a key alive) and the `WeakTables` costs (lookups 1.4–2.2×, inserts about 5× a strong table) in `RESULTS-tables.md`.
- **Revisit if:** `__gc` finalizers arrive (resurrection order), or weak tables turn out to be hot in real mods.

### D-025 One interpreter loop entered from saved frame state (resumable)
- **Decided:** the M1 interpreter loads its state from the thread's `CallInfo` array on every entry and keeps the frame depth there. One mechanism then gives coroutines on separate small stacks (resume re-enters the loop; yield returns from it), `pcall` as a frame flag (an exception caught outside the loop unwinds to the innermost protected frame and re-enters it), and continuations for .NET functions that yield. .NET threads and captured .NET stacks are not used.
- **Alternatives:** the dispatch spike's loop plus a .NET `try` per `pcall` and a .NET thread per coroutine. That rules out yielding inside `pcall`, and a thread per coroutine is not viable at thousands of coroutines.
- **Evidence:** `spikes/mini-vm/RESULTS-calls.md`. `ResumableOverhead` (default job): +11% on call-heavy `fib` and `spectral`, within noise on `loops`, `nbody` and `strings`. Resume/yield costs 100–180 ns with no allocation. The tests are `CoroutineTests` and `ContinuationTests`, and the dispatch conformance corpus also passes on the resumable variant.
- **Required with it:** every .NET-level re-entry (host call or resume) counts against a nesting limit (200, like `LUAI_MAXCCALLS`) and checks `TryEnsureSufficientExecutionStack`, raising `C stack overflow`. A loop boundary rethrows an escaping error only after its `catch` block has finished, because a throw from inside a catch nests exception dispatch and still overflows the stack. Untrusted scripts must not be able to kill the host (`ErrorTests`).
- **Revisit if:** the call overhead shows in real workloads. Shrink `CallInfo`, or publish `depth` only before operations that can throw or yield.

### D-026 .NET functions use `ref LuaCallContext` with explicit continuations; pcall'd .NET functions may yield
- **Decided:** a .NET function exposed to Lua takes `ref LuaCallContext` (arguments, result span, engine, thread). It returns a result count or `ctx.Yield(values, continuation, state)`. On resume, the continuation runs in place of the .NET frame. A function called directly by `pcall` may yield too (LuaJIT/5.2 behaviour, not 5.1's). Yielding through a nested synchronous host→Lua call raises "attempt to yield across a .NET call boundary".
- **Alternatives:** a plain `(args, results)` delegate with no yield (cannot express async); capturing .NET stacks (impossible without threads); Lua 5.1's refusal of `pcall(f)` when `f` is a C function that yields (it breaks `pcall(AsyncApi)`).
- **Evidence:** `Callbacks` (default job): `ContextFunction` 4.59 ms against `NativeFunction` 4.98 ms for 100k calls, so non-yielding callbacks pay nothing. A continuation adds about 5 ns per yield. The tests are in `ContinuationTests`.
- **Revisit if:** the generated interop needs a convention that is cheaper still (for example, function pointers instead of delegates).

### D-027 Call API: rented stack slice, typed `Invoke`, generated contract adapters
- **Decided:** .NET calls Lua by renting slots at the running thread's `Top` (`BeginCall`/`LuaCall`). Typed calls marshal straight into those slots through `LuaMarshal<T>`: primitives are folded per instantiation, and other types use a registered converter. `[LuaContract]` interfaces and delegates get source-generated adapters, and `[LuaExport]` static methods get generated `ContextFunction` glue. Nothing allocates per call.
- **Alternatives:** `params object[]` or `Value[]` call APIs (what the competitors do: 120–864 B per call); runtime-built delegates (`Delegate.CreateDelegate`, expression trees), which break under NativeAOT.
- **Evidence:** `CallStyles`: `Invoke` 53 ns against 168–326 ns for Lua-CSharp, NLua and MoonSharp. The allocation-free claim is asserted in `CallTests` and `ContractTests`. The generator snapshots and diagnostics are in `GeneratorTests`, and the NativeAOT harness checks pass with no warnings.
- **Revisit if:** the interop type-coverage spike needs conversions that `LuaMarshal<T>` cannot fold (then generate per-signature marshalling instead).

### D-028 Async through a host-pumped scheduler; errors stay .NET exceptions
- **Decided:** Lua resumes only inside `LuaScheduler.Tick`/`RunPending` on the host's thread. A task that completes elsewhere only enqueues its coroutine. Exported `async` methods yield and park on their task. Timers sit in a priority queue. .NET awaits a coroutine through `RunAsync`. Lua errors are .NET exceptions carrying a Lua value, with a traceback when they reach the host. A .NET exception thrown by a callback becomes userdata, so `pcall` catches it and the original is kept as `InnerException`.
- **Alternatives:** resuming on whatever thread completes the task (that needs locking the whole VM); status codes inside the interpreter instead of exceptions (that saves at most about 0.6 µs per caught error and costs a check after every operation that can fail).
- **Evidence:** `SchedulerTests`: 40 of 40 callbacks run on the host thread. `SchedulerTick`: 10k parked coroutines cost 8 ns per tick when none is due, 366 ns per resume when a quarter are due, and nothing is allocated. `pcall_error`: 2.6 µs per caught error under the JIT and about 1.4 µs under NativeAOT, against 2.0 µs for NLua (native Lua). `ErrorTests` covers the error model.
- **Revisit if:** mods use `error` for control flow in hot loops, or a host needs Lua driven from a `SynchronizationContext` (post `RunPending` to it).

### D-029 Overloads ranked at generation time; ambiguity is a build error
- **Decided:** generated stubs pick an overload by argument count (an arity range, widened by optional parameters and `params`), then by refined tag tests in a fixed specificity order: `int` < `long` < `float`/`double`; `char` < `string`; table shape < collection < `LuaTable`; fixed arity before `params`. A failed shape or collection conversion falls through to the next candidate. Two overloads that accept the same tags at some argument count are `LUA003`. Generic methods are closed by `[LuaGeneric(typeof(...))]` and selected by a leading type argument (`LUA102` without one). `ref`/`out` come back as extra results, `params ReadOnlySpan<T>` and span parameters use pooled buffers (with copy-back for `Span<T>`), `params T[]` allocates, and `nil` or a missing argument gets the optional default.
- **Alternatives:** runtime scoring of candidates, as reflective binders do (slower, allocates, reports nothing at build time). Also D1's `float`-before-`double` and `string`-before-`char` orders, which would make the second overload of each pair unreachable.
- **Evidence:** `spikes/generated-marshalers/RESULTS-coverage.md`. `OverloadTests`, `ParameterShapeTests`, `SpanTests`, `GenericTests` and `GeneratorTests.Coverage_diagnostics_*`. Dispatch over 12 overloads costs 31 ns against 2 ns for one hand-written stub, with 0 B allocated (asserted).
- **Revisit if:** overload walks show up in profiles (switch on the Lua type first), or users hit the hash-only-table-as-empty-list case (add `[LuaPreferred]`).

### D-030 Collections copy by default; views are opt-in userdata
- **Decided:** `List<T>`, `T[]` and `Dictionary<string, T>` cross as copied tables. `[LuaCollectionView]`, or an interface type (`IList<T>`, `IDictionary<string, T>`), makes a live userdata view: 1-based indexing, `#`, appending only at `#v + 1`, and `v:iter()` for a generic `for`. Views are generic over a generated `ILuaElement<T>`, so they need no reflection, and they are identity-cached. Static members, constructors and `[LuaEnum]` enums live on class tables (`Type.LuaClass`, with `__type`). Events become `add_<name>`/`remove_<name>`, and a per-function delegate cache makes removal work.
- **Alternatives:** views by default (Lua code expects tables, and views let Lua mutate host state invisibly); proxy tables with `__index` (no `#` on tables in 5.1, and they cost the same as userdata).
- **Evidence:** `CollectionTests`, `ClassTableTests` and `EventTests` in `RESULTS-coverage.md`.
- **Revisit if:** element conversion in views and spans needs the primitive fast path (`total` over 16 doubles costs 55 ns pooled against 15 ns for a hand loop).

### D-031 Identity-cached userdata; `__gc` through a host-pumped queue
- **Decided:** each .NET object crosses as one userdata per wrapper, kept in a `ConditionalWeakTable` that is weak on the object. Each wrapper type has its own cache, and in M1 each Lua state does too. A shared cache would give an object crossing under a second wrapper the first wrapper's metatable, exposing members the second one hides. Types opt out with `[LuaObject(Identity = false)]`. A type with a `Gc` metamethod crosses as a userdata whose finalizer only enqueues it, and the host runs `__gc` handlers on its own thread by pumping `LuaFinalizers.Run()` (from the scheduler tick in M1). Cycles between Lua tables and .NET objects need nothing special.
- **Alternatives:** a new userdata per crossing (breaks `rawequal` and loses per-userdata metatables, and allocates every time); running `__gc` on the finalizer thread (races with the VM).
- **Evidence:** `IdentityTests` and `LifetimeTests`. A cache hit costs 11.1 ns and 0 B, against 7.7 ns and 32 B for a fresh userdata. The NativeAOT smoke run has every sample, no warnings, and matching checksums (`24A500CD25988E2A`).
- **Revisit if:** the cache's cost shows in crossing-heavy code (a per-type cache field on objects we own would avoid the table lookup).

### D-032 The IL tier: one `DynamicMethod` per function, on the interpreter's frame contract
- **Decided:** each hot Lua function compiles to a `DynamicMethod` with signature `bool (LuaEngine, LuaThread)`. It runs the `CallInfo` frame its caller pushed and keeps its registers in the shared Lua stack. Each opcode becomes a call of the interpreter's own `AggressiveInlining` handlers (`TierOps`), with constant operands. Calls cross freely in both directions: the interpreter invokes `Proto.Compiled`, and compiled code enters the interpreter through a nested loop that stops when the callee returns. A yield returns up the .NET stack, and the interpreter resumes every suspended frame from its saved `pc`. The helpers compiled code calls out of line are `AggressiveOptimization`.
- **Alternatives:** registers in IL locals with write-back at calls and returns (13–14% faster on call-free loops, 1.5–1.75× slower on `fib` and `spectral`, and a second register model); lowering yielding functions to state machines (not needed, since the frame already holds everything a resume needs); refusing to compile functions that call (gives up most of the gain).
- **Evidence:** `spikes/mini-vm/RESULTS-iltier.md`. Tiered against the resumable interpreter (ShortRun): fib 17.9 against 36.0 ms, loops 18.1 against 45.2, closures 12.6 against 19.2, spectral 29.5 against 45.6, nbody 120 against 150. That is level with NLua on fib and ahead of it on loops, closures and strings. `ConformanceTests` gives identical output in four modes. `TierYieldTests`, `MixedCallTests` (including 100k-deep mutual recursion) and `TierAllocationTests` (0 B in steady state) pass for both register models.
- **Revisit if:** table access stays the bottleneck (nbody and spectral trail NLua 2×; that needs inline caches or shape-specialized access, which the shared-stack model allows), or leaf loops dominate real mod workloads (then add liveness-based register caching).

### D-033 Tier up on call and back-edge counters, compiling in the background
- **Decided:** each prototype counts calls (including host and coroutine entries) and `FORLOOP` back-edges. Reaching 1,000 calls or 10,000 back-edges requests a compile, which runs on the thread pool. The compiled entry is published with a volatile write, and the interpreter runs the function until then. Inline (synchronous) compilation stays an option for tests and benchmarks.
- **Alternatives:** compile everything at the first call (fastest warm-up on small scripts, but it compiles every cold function of a large mod); inline compilation by default (stalls the frame that hits the threshold); on-stack replacement for long loops (the next call picks up the compiled code; OSR isn't worth its complexity at this stage).
- **Evidence:** the warm-up curves in `RESULTS-iltier.md`: background and inline both reach compiled speed by call 2–3 of each script. Emit costs 1–5 µs and about 24 IL bytes per Lua instruction. `TierUpTests` checks the threshold and back-edge triggers and background publishing.
- **Revisit if:** real mods show many short-lived functions just over the threshold (raise it, or weight counts by instruction count).

### D-034 The tier is a separate assembly, installed under a dynamic-code guard and a feature switch
- **Decided:** `IlCompiler` lives in its own `[RequiresDynamicCode]` assembly that the runtime never references. Hosts install it with `if (RuntimeFeature.IsDynamicCodeSupported && TierFeature.IsEnabled)`, where `TierFeature.IsEnabled` is `[FeatureSwitchDefinition("Looah.IlTier")]`, on by default. A NativeAOT publish removes the whole tier.
- **Alternatives:** a single `[FeatureGuard]` property combining both checks (the analyzer rejects that body with IL4000); the tier inside the runtime assembly (it could still be trimmed, but keeping it out makes the boundary obvious and stops the runtime from depending on Reflection.Emit).
- **Evidence:** `bench/MiniVm.AotHarness iltier`. NativeAOT: no warnings, tier not engaged, the `IlCompiler` type absent from the binary, checksum `542DC4C9C8C309DD`. The JIT build with the tier engaged gives the same checksum.
- **Revisit if:** the M1 runtime gets a natural home for a combined guard that the analyzer accepts.

### D-035 Build-time Lua→C#: go, as an opt-in third back end on the shared contract
- **Decided:** M5 builds the build-time compiler. A Roslyn incremental generator lowers each `.lua` AdditionalFile to C#. Each function becomes a static `CompiledFunction` (the IL tier's contract, D-032) that calls the same `TierOps` helpers, with registers in the shared stack. Each chunk embeds its IR, so the interpreter can resume generated frames after a yield, and registers itself through `[ModuleInitializer]`. Compilation is opt-in per script set, ideally in a separate project.
- **Alternatives:** no build-time tier (AOT hosts stay interpreter-only); lowering to idiomatic C# with locals (faster leaf code, but a second frame model that breaks yields and mixed calls); compiling every script by default (generated code is about 20× the Lua source and costs seconds of build and IDE time).
- **Evidence:** `spikes/mini-vm/RESULTS-buildtime.md`. Under NativeAOT, compiled against interpreted: fib 2.28×, loops 2.41×, closures 1.63×, nbody 1.50×, spectral 1.43×, strings 1.18×, with identical results and allocations. Under the JIT it is level with the IL tier. The generator takes 36 ms for 50 files and under 1 ms per incremental edit, with caching asserted. The 122 KB of Lua becomes 2.4 MB of C#, which takes 3.4 s to compile. Each Lua instruction costs about 200 B of native code. `ConformanceTests`, `ResolverTests`, `BuildTimeYieldTests` and `AllocationTests` pass.
- **Revisit if:** generated-code size or IDE cost blocks real script sets (lower straight-line runs to tighter code, or emit IL with a Roslyn-free emitter at build time).

### D-036 Module resolution: overrides, then compiled chunks, then loaders
- **Decided:** the runtime resolves a module name in a fixed order. First come sources the host supplies at run time (mods), then build-time compiled chunks, then the host's loaders. `require` caches results per state, as in Lua 5.1. A mod therefore always replaces a shipped, compiled script.
- **Alternatives:** compiled chunks first (mods could not override shipped scripts); resolving compiled code only through explicit host calls (`require` would then behave differently depending on how a script shipped).
- **Evidence:** `ResolverTests` in `RESULTS-buildtime.md`.
- **Revisit if:** hosts need to pin compiled versions against mods, for anti-cheat or integrity (add a host policy hook, keeping overrides first by default).

### D-037 The front end stays netstandard2.0-compatible and is compiled into the generator from source
- **Decided:** the M1 front end (lexer, parser, compiler, IR) must build for `netstandard2.0` with no dependencies beyond the BCL. The build-time generator compiles those sources in rather than referencing the assembly, because generator hosts (Visual Studio on .NET Framework, `dotnet build`) don't reliably load an analyzer's dependencies. The IR's serialized form should be a compact data blob, not code.
- **Alternatives:** a separate front-end assembly packed beside the generator (fragile loading across hosts); a second, generator-only front end (two parsers to keep in agreement).
- **Evidence:** `FrontEnd`: the `netstandard2.0` build parses at the same speed as `net10.0` (fib 3.5 against 3.8 µs, nbody 53.5 against 50.9 µs), allocating identically. The embedded IR built as code is about a third of the generated source.
- **Revisit if:** the front end needs APIs missing from `netstandard2.0` that polyfills can't cover (share it as a source package instead).
