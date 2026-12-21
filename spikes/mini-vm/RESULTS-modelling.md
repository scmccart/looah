# Spike results: C# modelling choices

Change: `openspec/changes/archive/2026-12-21-spike-csharp-modelling`. Builds on `spikes/mini-vm`. Machine: i7-10875H, 32 GB, Windows 11, .NET SDK 10.0.405 / runtime 10.0.16, x64.

**Recommendation:**
- **Front end input:** M1's lexer reads a `ReadOnlyMemory<char>`, keeps tokens as offsets, and interns names through a per-lexer table seeded with the keywords. On real scripts it allocates 13–23% less than the `string` lexer and parses about 15–20% faster (8–24% across runs on the largest input), which clears the design's 10% bar. It makes no measurable difference to the generator's total time, because lowering costs about six times as much as parsing. The `netstandard2.0` build gets the same gain through System.Memory 4.6.0.
- **System.Memory pin:** the generator references System.Memory 4.6.0, the version Microsoft.CodeAnalysis 5.0.0 depends on, with `PrivateAssets="all"`. Every host that runs the generator has therefore already loaded it, and the generator ships no copy.
- **`[InlineArray]`:** use it where a fixed buffer would otherwise be a separate array owned by a long-lived object (a thread's native-result and transfer buffers), and use C# 13 `params ReadOnlySpan<T>` for host calls with a few arguments. Both remove allocations but don't change time measurably. The thread buffers save 64 B per coroutine (two array headers and references, since the 512 B of values move into the thread object). The span `params` removes the 56 B argument array from every `Call(fn, a, b)`.

## What was built

```
spikes/mini-vm/
  src/MiniVm.Frontend/
    Lexer.cs          span lexer (default): ReadOnlyMemory<char> input, token offsets, lazy Text,
                      NameTable (open addressing, FNV hash, cloned from a keyword-seeded table),
                      IndexOf/IndexOfAny for comments and plain strings
    StringLexer.cs    the previous lexer, selected with -p:StringLexer=true (defines STRING_LEXER)
    Tokens.cs         Tok and LuaSyntaxException, shared by both
  src/BuildTime.Generator/  same STRING_LEXER switch; System.Memory (PrivateAssets=all)
  src/MiniVm.Runtime/
    Objects.cs        LuaThread.NativeResults and Transfer as ValueBuffer16 ([InlineArray(16)])
                      under -p:InlineArrays=true (defines INLINE_ARRAYS)
    Ops.cs            LuaEngine.Call(fn, params ReadOnlySpan<Value>) under the same flag
  tests/MiniVm.Tests/ParserTests.cs   positions after comments and strings, error messages,
                      keyword prefixes, escapes and number forms, 300 distinct names
  bench/BuildTime.Benchmarks   FrontEnd gains an "all" script; prints which lexer each target loaded
  bench/Interop.Calls.Benchmarks   CallStyles.MiniParams
```

**Deviations from the design:**
- **Varargs buffer:** mini-vm's language subset has no varargs, so D2's `VarargBuffer` has no caller. The fixed argument buffer went where mini-vm builds one: the host-side `LuaEngine.Call`, whose `params Value[]` became `params ReadOnlySpan<Value>`. C# 13 puts those arguments in an inline array on the caller's stack.
- **`Transfer` too:** the thread's 16-value transfer buffer (yield and resume values) has the same shape as `NativeResults`, so it was made inline as well.
- **`SearchValues` not used:** the scans need at most three characters (`IndexOfAny(quote, '\\', '\n')`), which `IndexOfAny` handles directly on both targets.
- **Hex literals:** the span lexer accumulates hex digits itself, so a hex literal past 64 bits wraps. The `string` lexer's `long.Parse` threw. Neither matches PUC-Rio, which converts to a double. M1 should follow PUC-Rio.

## Correctness

- **Both lexers pass the same tests.** The full suite (664 tests) passes with the span lexer. With `-p:StringLexer=true`, `MiniVm.Tests` (326 tests, including the new `ParserTests`) passes as well. The tests cover compiler snapshots, the conformance corpus on every tier and the PUC-Rio oracle.
- **New lexer tests** (`ParserTests`):
  - line and column after a multi-line long comment, line comments, and a string with an escape;
  - PUC-Rio's messages: `x = 1 2` gives "unexpected symbol near '2'" (checked against PUC-Rio 5.1.5), and the end of input is quoted as `'<eof>'`;
  - names that start with a keyword (`ends`, `nil_`, `whiles`) are names;
  - escapes (`\t`, `\65`, `\\`), both quote styles, hex, exponent and leading-dot numbers, and 300 distinct globals, which grow the name table.
- **Inline arrays:** both configurations build with no warnings. With `-p:InlineArrays=true`, every test project passes: `MiniVm.Tests` 326, `Tables` 143, `IlTier` 110, `BuildTime` 39 and `Interop.Calls` 46. That includes the conformance corpus on every tier and the steady-state zero-allocation tests.
- **Generator hosts:**
  - A real `dotnet build` of `BuildTime.Sample` runs the generator; the sample prints "compiled modules: 7".
  - A design-time build (`DesignTimeBuild=true`, `BuildingInsideVisualStudio=true`) passes the generator to csc as an analyzer with no System.Memory beside it, so the host supplies System.Memory.
  - Not checked: Visual Studio's own Roslyn process on .NET Framework. The pin to Roslyn's own System.Memory version is the mitigation.

## Performance

### Front end

`FrontEnd` (BuildTime.Benchmarks), ShortRun job (3 iterations), so the error columns are wide: the table gives the mean of each run. Span is three runs, string two; the first `all` string run (1,349 µs) was an outlier and is left out. "all" is the six benchmark scripts joined and repeated four times, about 20 KB.

**Parse time** (`net10.0`, µs):

| Script | string | span | Change |
| --- | ---: | ---: | ---: |
| all | 563 | 517 / 432 / 428 | −8 to −24% |
| nbody | 54.1 / 56.7 | 43.7 / 46.0 / 45.4 | −18% |
| fib | 4.98 / 3.66 | 3.12 / 2.92 / 3.17 | −15% or more |
| strings | 6.6 / 7.16 | 5.7 / 11.6 / 5.76 | −15% (one noisy run) |

**Bytes per parse** (KB):

| Script | string, both targets | span, `net10.0` | span, `netstandard2.0` | Change |
| --- | ---: | ---: | ---: | ---: |
| all | 603.65 | 463.9 | 477.8 | −23% |
| nbody | 78.9 | 62.1 | 64.7 | −21% |
| strings | 12.84 | 11.19 | 11.43 | −13% |
| fib | 7.92 | 7.69 | 7.79 | −3% |

- **`netstandard2.0` matches `net10.0`** for both lexers, within noise in time (span `all` 446 against 428 µs, `nbody` 44.1 against 45.4) and within 4% in bytes. The `netstandard2.0` span build allocates slightly more because it turns number digits into a string before parsing them.
- **Lowering dominates the generator.** `LowerToCSharp` on `all` takes 1,914 / 1,721 / 1,763 µs with the span lexer and 3,906 (outlier) / 2,106 µs with the string one, and allocates 3,057 against 3,181 KB. Parsing is about a sixth of it.

**`gencost`** (50 files, 122 KB of Lua; runs alternated span, string, span, string; ms):

| Case | span | string |
| --- | ---: | ---: |
| clean build, warm | 29.2 / 30.6 | 29.0 / 29.5 |
| first run | 235 / 239 | 256 / 241 |
| unrelated C# edit | 0.2 | 0.2 |
| one `.lua` edited | 0.9 / 0.8 | 0.7 / 0.8 |

There is no difference in the generator's end-to-end cost. The span lexer's value is in the runtime's `load` path, where parse allocations are visible to a game, and in leaving the generator room as lowering gets cheaper.

### `[InlineArray]`

BenchmarkDotNet default job, `MemoryDiagnoser`, alternating off, on, off, on. The flag reaches BenchmarkDotNet's child build as the environment variable `InlineArrays`; the "on" runs are confirmed by `MiniParams` allocating nothing.

**Bytes:**

| Benchmark | off | on |
| --- | ---: | ---: |
| `CallStyles.MiniParams` (1,000 calls of `Call(add, i, 1.0)`) | 56 B per call | 0 |
| `coroutine_create` (10,000 coroutines) | 18,000,000 B (1,800 per coroutine) | 17,360,000 B (1,736) |
| `coroutine_pingpong` | 1,928 B | 1,864 B |
| `Callbacks`, other `CallStyles`, `callback`, `pcall_*`, `fib`, `closures` | unchanged | unchanged |

**Time** (mean of each run, off1 / on1 / off2 / on2):

| Benchmark | off | on |
| --- | ---: | ---: |
| `MiniParams` (ns) | 75.2 / 75.1 | 71.6 / 70.3 |
| `MiniUntyped` (ns) | 66.8 / 67.5 | 71.2 / 73.0 |
| `coroutine_create` (ms) | 6.30 / 6.32 | 6.09 / 6.40 |
| `coroutine_pingpong` (ms) | 18.9 / 18.7 | 18.5 / 18.3 |
| `Callbacks`, NativeOnResumable (ms) | 5.41 / 5.11 | 5.19 / 5.69 |
| `fib`, SwitchPacked (ms) | 35.3 / 41.9 | 32.0 / 34.1 |
| `fib`, IL tier (ms) | 20.3 / 36.3 | 21.1 / 21.8 |
| `closures`, IL tier (ms) | 13.1 / 13.4 | 13.4 / 14.2 |

- **No change in time** beyond noise. The second "off" run of the tail-call benchmarks was disturbed (every engine 30–80% slower), and one "on" run of `Callbacks` NativeOnSwitchPacked was too (9.3 ms, StdDev 3.6). Neither repeats in the other runs.
- **`MiniUntyped` reads 6–8% slower with the flag on** in both runs. It doesn't use the changed `Call` overload, and its result buffer is the same `NativeResults` the other styles read, which show no such change, so this is likely layout noise. M1 should confirm it with the final `LuaThread` layout.
- **Why coroutines save only 64 B:** the 512 B of values move into the thread object, so what disappears is two array headers (24 B each) and two references (8 B each). A larger saving needs fewer per-thread buffers, not inline ones: the flyweights spike's thread pool (D-040) already removes the whole thread allocation on reuse.
