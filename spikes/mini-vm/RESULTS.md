# Spike results: interpreter dispatch (mini-vm)

Change: `openspec/changes/archive/2026-12-21-spike-interpreter-dispatch`. The code that this and the other results files here describe was removed when M4 replaced the last of it, and is in history at bbe3113. Machine: i7-10875H, 32 GB, Windows 11, .NET SDK 10.0.405 / runtime 10.0.16, x64.

**Recommendation:** a register-based bytecode in packed 32-bit words, run by one big `switch` loop with **non-reentrant** frames: Lua→Lua calls push a `CallInfo` and loop rather than recursing in .NET. The handler table and the stack machine lose clearly. Packed and struct instructions tie on speed, and packed is 4× smaller. The reentrant model is at most about 7% faster on `fib`, which doesn't pay for a recursion limit of about 600 at tier 0 on a 1 MB thread, or for coroutines that would need a thread each.

## What was built

```
spikes/mini-vm/
  src/MiniVm.Frontend   netstandard2.0 + net10.0: Lexer, Parser (AST), Compiler -> register IR,
                        Packed (Lua 5.1 word layout), StackLowering (register IR -> stack ops)
  src/MiniVm.Runtime    Value (layout C, D-009), LuaTable (array + hash, __index tables),
                        closures/upvalues, LuaThread, Ops (shared slow paths), Stdlib, and the
                        interpreters: SwitchInterpreter<TWord,TCode,TMode>, HandlerInterpreter,
                        StackInterpreter
  tests/MiniVm.Tests    145 tests: parser, IR snapshots, conformance on every variant, MoonSharp
                        oracle, bench-corpus agreement, recursion, zero allocation
  bench/MiniVm.Benchmarks   Dispatch (ShortRun, all 6 variants), DispatchFull (default job),
                            Competitors (MoonSharp, NLua, Lua-CSharp); `check` mode
  bench/MiniVm.AotHarness   Stopwatch timings for JIT and NativeAOT, recursion depth, checksum
  corpus/conformance    10 scripts with .expected output
  corpus/bench          fib, loops, closures, strings, nbody, spectral (each defines bench())
```

The six variants all share the front end, `Value`, `LuaTable`, the closures and `Ops`, so they differ only in encoding, dispatch and frames:

| Variant | Encoding | Dispatch | Frames |
| --- | --- | --- | --- |
| `SwitchPacked` | packed `uint` | `switch` | non-reentrant |
| `SwitchStruct` | 16-byte `Instr` struct | `switch` | non-reentrant |
| `SwitchPackedReentrant` | packed `uint` | `switch` | reentrant |
| `SwitchStructReentrant` | `Instr` struct | `switch` | reentrant |
| `HandlerTable` | packed `uint` | `delegate* managed<ref Exec, uint, void>[64]` | non-reentrant |
| `Stack` | `StackInstr` (stack lowering) | `switch` | non-reentrant |

The four `switch` variants are a single generic method, `SwitchInterpreter<TWord, TCode, TMode>`. Encoding and frame model are static abstract interface members on struct type arguments, so the JIT and NativeAOT compile one specialised copy per combination, with no runtime checks. Registers are reached through a `ref Value` to the frame base and `Unsafe.Add`. That skips bounds checks without hiding object references from the GC. The stack is sized for the callee's `FrameSize` on entry.

**The subset.** It has `local` and `local function`, `function a.b.c`, `if`/`elseif`/`else`, `while`, numeric `for`, `do`, `break`, `return`, multiple assignment, calls, table constructors, closures and upvalues, and every arithmetic, comparison, logical, `..` and `#` operator, plus `__index` tables. It has no varargs, method calls (`a:b()`), generic `for` or metamethods other than `__index` tables. A call last in a list fills a fixed number of results; there is no multret into argument lists. Parentheses don't truncate results. Strings are .NET strings, not the byte strings of D-010.

## Front end portability

The front end builds for `netstandard2.0` and `net10.0` from the same source. The only polyfill it needs is `IsExternalInit`, because the AST uses records (`Polyfills.cs`). The design expected to polyfill `Span` through `System.Memory`. That wasn't needed: the lexer, parser and compiler work on `string` and `List<T>`, and they run once per chunk, so they aren't hot. The interpreters live in the `net10.0`-only runtime, so the build-time compiler spike can host this front end in a source generator as it is.

## Correctness evidence

The tests are `dotnet test --solution Spike.slnx -c Release`: **145 pass**.

- **Conformance** (`ConformanceTests`): the 10 corpus scripts give their `.expected` output on all 6 variants, which is 60 cases. Runtime errors surface as `LuaException`, and the engine stays usable after one.
- **Oracle** (`OracleTests`): the `.expected` files must equal PUC-Rio Lua 5.1.5's output (`corpus/*/*.puc`, written by `spikes/mini-vm/tools/puc-lua.ps1` and committed, so CI needs no Lua binary). The first version of this spike used MoonSharp as the oracle, because no reference binary was available; switching to PUC-Rio found one bug, below.
  - `errors.lua` is exempt: an uncaught error is reported by the host, and PUC-Rio's message names the variable (`attempt to index local 't' (a nil value)`). mini-vm doesn't name variables yet; M1 must, since the official test suite checks such messages.
  - PUC-Rio's output exposed a number-formatting bug that MoonSharp shared: `%.14g` writes 1e14 as `1e+14`, but mini-vm printed integers in full up to 1e15. Fixed in `Value.FormatNumber`.
  - `lua51.lua` holds the places where MoonSharp departs from Lua 5.1, which were hand-checked against the manual before PUC-Rio was available. PUC-Rio agrees with every one:
    - numbers formatted with `%.14g` (MoonSharp prints 17 digits and `Infinity`);
    - floored `%` (`7 % -3 == -2`);
    - byte-wise string comparison;
    - hexadecimal `tonumber`;
    - the evaluation order of `i, t[i] = i+1, 20`.
  - Writing the corpus caught two mini-vm bugs: that evaluation order, and the multiple results of a trailing call.
- **Benchmark corpus** (`BenchCorpusTests`): every variant's `bench()` result equals PUC-Rio's (within 1e-9 relative). `MiniVm.Benchmarks check` shows mini-vm, MoonSharp, NLua and Lua-CSharp agreeing bit for bit on all six scripts.
- **IR** (`CompilerTests`): snapshots of the register IR and its stack lowering for six representative programs (`tests/MiniVm.Tests/Snapshots/`). Packed encoding round-trips every instruction and rejects out-of-range operands.
- **Parser** (`ParserTests`): every corpus script parses. Malformed scripts report `line:column` (four cases). Method calls are rejected as outside the subset. Precedence and right associativity of `..` and `^` match Lua 5.1.
- **Recursion** (`RecursionTests`, task 3.3):
  - Unbounded recursion ends in `LuaException("stack overflow")` on both frame models: the frame limit for non-reentrant, the execution-stack guard for reentrant on a 1 MB thread. It never crashes the process.
  - Recursion 150,000 deep succeeds on the non-reentrant variants.
- **Allocation** (`AllocationTests`, task 4.1): after warm-up, `fib` and `loops` allocate **0 bytes** per call on all 6 variants (`GC.GetAllocatedBytesForCurrentThread`). BenchmarkDotNet agrees: `Allocated` is `-` (stray 2–4 B rounding on a few rows).

## Instruction formats and dispatch

The deciding run is `DispatchFull` (BenchmarkDotNet default job, not ShortRun, per D-003). Each op is one call of `bench()`; the table shows means with their 99.9% error, and median.

| Script | SwitchPacked | SwitchStruct | SwitchPackedReentrant | HandlerTable |
| --- | ---: | ---: | ---: | ---: |
| fib (calls) | 31.45 ± 0.99 ms (med 30.27) | 32.26 ± 0.85 (31.52) | **29.00** ± 0.85 (28.09) | 36.81 ± 1.25 (35.28) |
| loops (arith, for) | 44.53 ± 1.36 (42.48) | 45.87 ± 1.62 (43.82) | **44.27** ± 1.46 (42.05) | 49.87 ± 1.55 (47.96) |
| nbody (fields, float) | 170.2 ± 5.5 (163.9) | **164.2** ± 4.7 (159.9) | 166.6 ± 5.1 (161.1) | 188.4 ± 5.8 (181.1) |
| spectral (arrays, calls) | 41.25 ± 1.20 (40.00) | 41.31 ± 1.27 (39.56) | **40.51** ± 1.30 (38.77) | 50.61 ± 1.55 (48.41) |

The exploratory `Dispatch` run (ShortRun, all six variants, all six scripts) has wide error bars at three iterations. Here are its means in ms:

| Script | SwitchPacked | SwitchStruct | PackedReentrant | StructReentrant | HandlerTable | Stack |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| fib | 33.8 | 30.9 | 27.3 | 29.8 | 34.0 | **60.5** |
| loops | 41.6 | 42.0 | 42.1 | 40.6 | 46.9 | **99.9** |
| closures | 17.2 | 23.0 | 16.7 | 18.3 | 19.3 | **43.4** |
| strings | 4.26 | 3.91 | 4.03 | 3.98 | 4.39 | **6.20** |
| nbody | 160.1 | 187.2 | 160.2 | 170.5 | 172.5 | **349.0** |
| spectral | 37.8 | 37.9 | 38.4 | 38.8 | 46.9 | **111.2** |

- **Register beats stack by 1.5–2.9×** on every script, under both the JIT and AOT (see the harness table below).
  - The stack lowering is mechanical: every operand is pushed and every result popped back into its register. That roughly triples the instruction count (compare the snapshots).
  - A stack VM with its own optimiser would narrow the gap. It would still dispatch more instructions than the register form, which already names its operands.
  - `strings` is the exception at 1.45×, because concatenation and allocation dominate there.
- **`switch` beats the handler table by 8–23%** in every full-run row. The handler table pays an indirect call per instruction, and it keeps `pc`, `base` and the code array in a `ref struct` in memory rather than in registers. Both are AOT-safe.
- **Packed and struct instructions tie.** Every full-run difference is inside the error bars: struct leads on `nbody`, packed on `fib` and `loops`. Decoding a packed word costs a shift and a mask, and the struct costs 16 bytes per instruction instead of 4. At this program size both fit in cache, so the tie favours packed: it's 4× smaller (cache and memory on big mods), and it's the format a bytecode dump or loader would use anyway.
- **What the JIT does with the `switch`:** `DOTNET_JitDisasm=Execute` shows a jump table (`lea rcx,[reloc @RWDxx]; jmp rcx`) for the opcode `switch` at tier 0, tier-1 OSR and tier 1, and a second one for the arithmetic `op` sub-switch. Nothing degrades into a comparison chain. NativeAOT compiles the same IL with the same RyuJIT backend, and its timings track the JIT's (below).

## Frame models

- **Call speed:** the reentrant `switch` is 7.8% faster on `fib` (29.0 ms against 31.45 ms; the error bars don't overlap). Elsewhere it's within noise.
  - A call there is a .NET call with arguments already in place.
  - The non-reentrant model writes a `CallInfo` and reloads `cl`, `p`, `code`, `k` and `base` on return.
  - Both numbers include the depth guard. The reentrant guard (`RuntimeHelpers.TryEnsureSufficientExecutionStack` plus a counter) is part of its faster time, so the guard costs less than the noise.
- **Maximum recursion depth before failure:**

  | Frame model | Limit | Measured (1 MB thread) |
  | --- | --- | --- |
  | Non-reentrant | configurable frame count (`maxDepth`, default 200,000) and a 16 M-slot stack cap | 150,000-deep recursion succeeds; unbounded fails cleanly at the frame limit |
  | Reentrant, tier 0 (cold) | .NET stack | **615** (packed), **369** (struct) |
  | Reentrant, tier 1 (warm JIT) | .NET stack | 1,590 (packed), 1,789 (struct) |
  | Reentrant, NativeAOT | .NET stack | 1,974 (packed), 1,910 (struct) |

  The `Execute` frame explains these limits. Disassembly shows `sub rsp` of 0x5B0 (1,456 B) for packed and 0x990 (2,448 B) for struct at tier 0, and 456–520 B at tier 1, plus saved registers.
  - The limit depends on the tier, so the same script can overflow cold and pass warm.
  - It also depends on the host thread's stack size: Unity's and many engines' worker threads are smaller than 1 MB.
  - The reentrant limit still clears Lua 5.1's own C-call limit (`LUAI_MAXCCALLS`, 200). But PUC Lua doesn't recurse in C for Lua→Lua calls, so scripts written for it expect thousands of levels.
- **Coroutines:**
  - Non-reentrant: a coroutine is its own `LuaThread`, a value stack plus a `CallInfo` array, and yield/resume switch stacks without touching the .NET stack.
  - Reentrant: a suspended coroutine's frames live on the .NET stack, so each coroutine needs a .NET thread, or a full unwind and replay.
  - Yielding across a .NET callback needs a continuation in either model. That's left to the interop-calls-and-coroutines spike.

## Competitors

`Competitors` is ShortRun, which is enough here because the gaps are large. The ratio is against mini-vm `SwitchPacked`; under 1 means faster than mini-vm.

| Script | mini-vm | MoonSharp | NLua (native PUC 5.4) | Lua-CSharp |
| --- | ---: | ---: | ---: | ---: |
| fib | 31.9 ms, 0 B | 7.13×, 412 MB | 0.47×, 144 B | 2.01×, 126 B |
| loops | 40.2 ms, 4 B | 11.72×, 701 MB | 0.72×, 144 B | 1.28×, 120 B |
| closures | 19.5 ms, 3.7 MB | 4.65×, 192 MB | 0.63×, 144 B | 1.38×, 5.1 MB |
| strings | 4.88 ms, 4.8 MB | 3.07×, 20 MB | 1.52×, 144 B | 1.81×, 4.8 MB |
| nbody | 191.5 ms, 3 KB | 3.85×, 1.26 GB | 0.29×, 149 B | 1.01×, 4.4 KB |
| spectral | 38.5 ms, 13 KB | 9.16×, 594 MB | 0.49×, 144 B | 1.53×, 19 KB |

- **MoonSharp** 2.0.0, `Script(CoreModules.Preset_SoftSandbox)`: `DoString` once, then `Call` the cached `bench` `DynValue`. It's 3–12× slower and allocates on every number: 412 MB per `fib(27)`.
- **Lua-CSharp** 0.5.8, `LuaState.Create()` plus `OpenStandardLibraries()`: `DoStringAsync` once, then `CallAsync(cachedFunction, [])`. mini-vm matches it on `nbody` and is 1.3–2× faster elsewhere, at the same allocation level.
- **NLua** 1.7.9 (KeraLua, native PUC-Rio Lua 5.4 via P/Invoke): `DoString` once, then `GetFunction("bench").Call()`. It's the native reference point, not a like-for-like .NET comparison (D5).
  - Native Lua is 1.4–3.4× faster than mini-vm. The largest gap is `nbody` (3.4×), where every field access goes through mini-vm's placeholder `Dictionary<Value, Value>` hash part. That's the table-layout spike's subject.
  - mini-vm beats native Lua on `strings` (0.66×), because .NET string concatenation is cheap.
- Costs this subset doesn't measure: a metatable check on every index, varargs, error positions and tracebacks, hooks, string interning, and full `tostring`/`tonumber`. Each of those adds cost on the full-language path.

## AOT

`MiniVm.AotHarness` publishes with NativeAOT **with no warnings** (the front end is `IsAotCompatible`; there is no reflection or dynamic code). Its checksum **`2071CB3ABBD61DD1` matches** between `dotnet run` and the native binary. Medians in ms after 3 warm-up calls, 9 timed:

| Script | Runtime | SwitchPacked | SwitchStruct | PackedReentrant | StructReentrant | HandlerTable | Stack |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| fib | JIT | 30.01 | 27.17 | 28.17 | 29.22 | 32.10 | 60.68 |
| fib | AOT | 30.34 | 30.75 | 29.07 | 29.20 | 37.71 | 80.56 |
| loops | JIT | 48.15 | 47.27 | 42.26 | 40.50 | 44.87 | 106.91 |
| loops | AOT | 47.65 | 44.30 | 39.64 | 40.67 | 52.74 | 134.14 |
| closures | JIT | 27.30 | 21.51 | 18.59 | 17.52 | 19.47 | 36.18 |
| closures | AOT | 16.60 | 16.43 | 15.53 | 15.72 | 19.23 | 39.94 |
| strings | JIT | 6.18 | 5.29 | 6.03 | 4.37 | 5.14 | 5.64 |
| strings | AOT | 4.27 | 4.94 | 4.37 | 4.82 | 4.83 | 6.00 |
| nbody | JIT | 201.58 | 185.68 | 211.75 | 185.33 | 198.46 | 369.09 |
| nbody | AOT | 233.42 | 254.35 | 222.02 | 221.47 | 289.40 | 397.88 |
| spectral | JIT | 35.23 | 43.29 | 57.55 | 43.22 | 43.00 | 118.04 |
| spectral | AOT | 37.69 | 37.24 | 44.25 | 46.98 | 48.04 | 128.55 |

- AOT is within about 10% of the JIT for the `switch` interpreters on calls, loops and arrays.
- AOT is 10–30% slower on `nbody`, where the `Dictionary` hash lookups dominate; the JIT gets PGO devirtualisation of `Equals`/`GetHashCode` there.
- The handler table loses more under AOT: its indirect calls get no guarded devirtualisation.
- The Stopwatch harness is noisier than BenchmarkDotNet (single process, 9 samples), so read it for the JIT/AOT comparison, not for ranking variants.

## Contract draft for the tiers

This is what the interpreter, the dynamic IL tier and generated C# would share, so that compiled and interpreted functions call each other freely.

- **Values:** `Value` is the 16-byte layout C (D-009). A function's registers are a window of the thread's `Value[]` stack, `stack[base .. base + MaxStack)`. Compiled code reads and writes the same slots through `ref Value` plus `Unsafe.Add`, as the interpreter does.
- **Calling a Lua function:**
  - The caller puts the function at `stack[func]` and the arguments at `stack[func+1 ..]`.
  - The callee's `base` is `func + 1`, so arguments arrive as its first registers and missing parameters are set to nil.
  - The callee writes its results to `stack[func ..]`, and the caller states how many it wants.
  - The callee grows the stack (`EnsureStack(base + FrameSize)`) before touching its frame. Stack growth swaps the array, so compiled code must re-read the stack reference after any call.
- **Frames:**
  - Interpreted frames are `CallInfo { Closure, Base, Pc, ReturnTo, Results }` in the thread's array.
  - A compiled function called from the interpreter runs as a .NET call. It has no `CallInfo` of its own unless it needs to be visible to tracebacks or hooks, in which case it pushes one with `Pc = -1` plus a line table.
  - A compiled function calling an interpreted one enters a nested interpreter loop at that frame.
  - Coroutines that yield inside compiled code are the calls-and-coroutines spike's question.
- **Upvalues:** open upvalues refer to `(thread, stack index)` and close by copying out on scope exit (`CLOSE`, `RETURN`). Compiled code uses the same `Upvalue` objects, so closures can be shared between tiers.
- **Native functions:** `int Callback(ReadOnlySpan<Value> args, Span<Value> results)`, which is the span convention D-014 to D-016 assume for generated bindings. Arguments are a slice of the caller's stack, so passing them copies nothing.
- **Instructions:** the IR the tiers lower from is the register IR (`Instr`). The interpreter executes its packed form, and the IL and C# tiers read the same `Proto` (constants, nested protos, upvalue descriptors).

## Not measured

- **Metatable-heavy code:** only `__index` tables are covered (table-layout spike).
- **Varargs and multret through calls.**
- **Coroutines:** yield and resume aren't measured (interop-calls-and-coroutines spike).
- **Debug hooks:** hooks, line events and error positions aren't measured. A per-instruction hook check would add a branch to every dispatch.
- **Larger programs:** these programs fit in L1/L2, so the packed format's density isn't stressed.
