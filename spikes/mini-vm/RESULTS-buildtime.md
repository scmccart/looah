# Build-time Lua→C# compiler: results

Spike `spike-build-time-compiler` (`openspec/changes/archive/2026-12-21-spike-build-time-compiler`). A Roslyn incremental generator
compiles `.lua` AdditionalFiles to C#. It uses the mini VM's front end and IR, the IL tier's runtime helpers
(`TierOps`), and its frame contract, so generated functions are a third back end next to the interpreter and the IL
tier.

- `src/BuildTime.Generator`: the generator (`netstandard2.0`). It compiles the front end in from source, so it loads
  nothing but Roslyn.
- `src/MiniVm.Runtime/BuildTime.cs`: the chunk registry (`CompiledChunks`), the module resolver
  (`LoadModule`, `ModuleOverrides`, `ModuleLoader`) and `require`.
- `tests/BuildTime.Tests`: 35 tests. It compiles the whole corpus at build time, plus four scripts of its own.
- `bench/BuildTime.Sample`: the NativeAOT host. `bench/BuildTime.Benchmarks` has `Tiers` and `FrontEnd`
  (BenchmarkDotNet) and `gencost` (generator cost through the driver).

Machine: i7-10875H, Windows 11, .NET 10.0.16. BenchmarkDotNet numbers are ShortRun (D-003), with error bars around
±10–20%.

## Design as built

- **Pipeline (D1):** `AdditionalTextsProvider` keeps the `*.lua` files and combines each with its analyzer options:
  - `LuaModule` sets the module name; the default is the file name;
  - `LuaFacade` names the class for a typed facade (D4).

  One `Select` compiles the file with the front end and lowers it to C#. Its result (`ChunkModel`) holds only strings,
  so it is equatable and an unchanged file is never re-lowered. A syntax error becomes `LUA201` at the `.lua` file and
  line.
- **Lowering (D2):** each Lua function becomes a `private static bool F<n>(LuaEngine e, LuaThread th)`, the
  `CompiledFunction` contract of the IL tier (D-032).
  - Registers are accessed as `Unsafe.Add(ref r, n)` into the shared Lua stack.
  - Every jump target gets a label, and jumps become `goto`.
  - Each opcode becomes the same `TierOps` call the IL emitter makes, so the number fast paths are the interpreter's own
    handlers, inlined. The two lowerings are about 60 lines each over one helper set.
- **Registration (D3):** a generated `[ModuleInitializer]` registers the chunk with:
  - its compiled functions in preorder;
  - a builder for the embedded IR (`Proto`), which the runtime packs on first use.

  The interpreter resumes a generated frame from that IR after a yield.
- **Resolution (D3):** `LoadModule` tries, in order:
  1. `ModuleOverrides`, the sources a mod supplies at run time;
  2. compiled chunks;
  3. `ModuleLoader`, which loads source to interpret.

  `require` caches the result, as Lua 5.1 does.

## Speedup

**NativeAOT**, the case this tier exists for. `BuildTime.Sample` published with `PublishAot`; median of 9 calls of
`bench()`:

| Script | Interpreted (ms) | Compiled at build time (ms) | Speedup |
| --- | ---: | ---: | ---: |
| fib | 45.1 | 19.8 | 2.28× |
| loops | 41.9 | 17.4 | 2.41× |
| closures | 17.8 | 10.9 | 1.63× |
| strings | 5.2 | 4.4 | 1.18× |
| nbody | 197.9 | 131.6 | 1.50× |
| spectral | 41.9 | 29.3 | 1.43× |

The checksum is `542DC4CB06286D63` under both the JIT and NativeAOT, and each compiled result equals the interpreted
one (the sample throws otherwise). On iOS and consoles this is the only compiled tier available. It brings an AOT
host to the IL tier's speed under the JIT.

**JIT** (`Tiers`, ShortRun, mean ms):

| Script | Interpreter | IL tier (always compiled) | Build-time C# |
| --- | ---: | ---: | ---: |
| fib | 35.7 | 21.0 | 17.9 |
| loops | 43.8 | 17.0 | 17.5 |
| closures | 19.3 | 12.9 | 12.5 |
| strings | 4.4 | 4.1 | 3.8 |
| nbody | 154.9 | 120.9 | 143.7 |
| spectral | 48.1 | 27.3 | 27.6 |

- Under the JIT, build-time C# and the IL tier are level within ShortRun error, as expected: the same helper calls in
  the same order. The C# compiler adds nothing measurable over hand-emitted IL here.
- `nbody` is the exception: generated C# runs at 144 ms against the IL tier's 121. Generated methods go through tiered
  compilation (Tier-0, then OSR for the long loop), while a `DynamicMethod` is fully optimized at once. Under NativeAOT
  there is no tiering, and `nbody` gains 1.5×.
- Allocation per op is identical to the interpreter in every mode: 0 B on fib and loops, asserted in
  `AllocationTests.Generated_steady_state_allocates_nothing`.

## Build and IDE cost

**The generator** (`gencost`): 50 files, 122 KB of Lua (the bench scripts padded with extra functions), driven
through `CSharpGeneratorDriver`:

| Run | ms |
| --- | ---: |
| clean, first run (includes JIT of the generator) | 339 |
| clean, warm | 36 |
| unrelated C# edit | 0.2 |
| one `.lua` file edited | 0.9 |

`GeneratorTests.Unrelated_csharp_edits_leave_every_lua_step_cached` and
`Editing_one_lua_file_reruns_only_that_file` assert the caching.

**The generated code is the real cost.** The 122 KB of Lua becomes 2.4 MB of C#, about 20× the source. Roslyn takes
3.4 s to compile that to IL, and an IDE pays the same to bind it. On the sample (six bench scripts, 4.8 KB of Lua),
an incremental `dotnet build` after a C# edit takes 2.9–3.1 s, against 2.8 s without the scripts.

**Front end on `netstandard2.0`** (`FrontEnd`): parse and compile take fib 3.5 µs against 3.8 µs, and nbody 53.5 µs
against 50.9 µs, the same within noise, allocating identically. Lowering to C# costs about 4.5× the parse. This
measures the `netstandard2.0` build running on CoreCLR. Visual Studio runs generators on .NET Framework, which wasn't
measured.

## Integration

- **Differential testing:** every conformance script runs compiled at build time and interpreted, and both outputs
  equal the `.expected` file. The six bench scripts give identical results. (`ConformanceTests`, task 4.1.)
- **Resolver precedence:** `ResolverTests.A_runtime_override_replaces_the_compiled_module`. A mod's `quests` replaces
  the shipped, compiled one through `require`. Modules that are neither overridden nor compiled fall through to the
  loader, and a missing module is an error.
- **Mixed calls:** `Generated_and_interpreted_functions_call_each_other`, including 100,000-deep mutual recursion
  between generated and interpreted functions.
- **Yields:** `BuildTimeYieldTests`. A callee yield suspends a generated caller; a generated loop yields and finishes
  in the interpreter (and the next call is generated again); a yield inside `pcall` from generated code works. The
  generic `for` works in generated code too.

## Binary size

NativeAOT `BuildTime.Sample.exe` (win-x64):

| Build | Size | Change |
| --- | ---: | ---: |
| no Lua compiled in | 1,812,992 B | |
| fib only (182 B of Lua, 24 instructions) | 1,827,328 B | +14.0 KB |
| all six bench scripts (4.8 KB of Lua, 525 instructions) | 1,932,288 B | +116.5 KB |

- **Per script:** past the first script, which also pulls in the `TierOps` helpers, each Lua instruction costs about
  200 bytes of native code, or about 23 KB per KB of Lua source.
- **Embedded IR:** about a third of the generated C# is the IR, built as code (`new Instr(...)` per instruction).
- **Fix in M5:** emit the IR as a `ReadOnlySpan<byte>` data blob instead. At 4–16 bytes per instruction it would be
  noise next to the compiled code.

## Typed facade

`FacadeTests`: `shop.lua` with LuaLS annotations generates `ShopApi`.
- **Typed methods:** for example `double price(LuaEngine, string item, double count)` and
  `string greet(LuaEngine, string)`.
- **No allocations:** calls pass arguments in stack spans, and 100 calls allocate 0 B (asserted).
- **Unannotated functions:** `internal_helper` is left out with `LUA210` (info).

**Worth keeping, with two changes.** It gives a mod's or game's Lua module a typed, allocation-free .NET API, with
names and types checked at build time. That is the "Lua module as a .NET API" use case from the proposal. In M5 it
should:
- emit calls through the calls spike's `LuaMarshal<T>`/contract adapters (D-027) instead of its own small type table;
- read annotations from the parser's comments instead of a line regex.

## Recommendation

**Go for M5, as an opt-in back end for scripts shipped with the game.**

- **The gain is where the IL tier can't reach:** 1.2–2.4× under NativeAOT, with identical results and allocations.
- **It shares nearly everything:** the front end, the IR, the `TierOps` helpers and the frame contract. The lowering
  is a thin text emitter, and mixed calls, yields, errors and coroutines needed no new runtime machinery.
- **Mods are unaffected:** run-time sources always win over compiled ones.
- **Make it opt-in per script set.** Generated code is about 20× the Lua source, so compiling a large script corpus
  costs seconds of build and IDE time.
- **Generate the code in a separate project,** so hosts can keep it out of their main project.

### Requirements on M1

1. **The front end builds for `netstandard2.0`** and depends on nothing but the BCL: the generator compiles it in from
   source. Parse speed on that target matches `net10.0`, so the constraint costs nothing.
2. **The IR stays executable whenever a compiled version exists:** a generated frame resumes in the interpreter from
   it. Its serialized form should be compact data, not code.
3. **One set of runtime helpers serves the IL tier and generated code:** `TierOps` must stay public, stable and
   inlinable, and keep the interpreter's semantics exactly.
4. **Module resolution is a runtime service** with a fixed precedence: host overrides, then compiled chunks, then
   loaders. Compiled chunks register by name through `[ModuleInitializer]`, which roots them for NativeAOT and
   trimming.
5. **Debug info:** generated code must map back to Lua lines for tracebacks and hooks, like every tier. Out of scope
   here; M5 needs `#line` directives or a pc-to-line table on the embedded IR.
