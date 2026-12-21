# Spike results: proper tail calls

Change: `openspec/changes/archive/2026-12-21-spike-tail-calls`. Builds on `spikes/mini-vm`. Machine: i7-10875H, 32 GB, Windows 11, .NET SDK 10.0.405 / runtime 10.0.16, x64.

**Recommendation:**
- **Interpreter:** `return f(args)` compiles to `TAILCALL`, and a Lua callee reuses the frame: close its upvalues, move the callee and arguments down, keep the caller's return slot, result count and `pcall` protection. Any other callee is an ordinary call for the frame's results. It costs nothing measurable on code without tail calls and makes tail-call-heavy code 1.7–1.9× faster.
- **Compiled tiers:** `CompiledFunction` returns `Returned`, `Yielded` or `TailCall`. A tail call replaces the frame and returns `TailCall`, and a trampoline in the caller runs the frame's new function, compiled or interpreted. It is the only strategy measured that is both unbounded and fast: 2.6× faster than `main` on `tailcalls`, and 1.5× faster than either alternative. It costs 5–7% on call-heavy code without tail calls (`fib`, `closures`), from checking the outcome after every compiled call. M1 should try to recover that (below).
- **Tracebacks** print one `(tail call)` line per tail call, as PUC-Rio does. Each frame counts the tail calls that replaced it.
- **The contract change** (a third outcome) is the decision that matters for M1, because every tier and the build-time compiler implement it (D-042).

## What was built

```
spikes/mini-vm/
  src/MiniVm.Frontend/   ParenExpr; TAILCALL A B 0 + RETURN A 0 for `return f(args)`; stack lowering of both
  src/MiniVm.Runtime/
    Ops.cs               ReplaceFrame (close upvalues, move callee + args to the frame's slot), TailNative, Deliver
    SwitchInterpreter.cs TAILCALL in the four switch variants (reentrant ones loop in the same .NET frame)
    HandlerInterpreter.cs, StackInterpreter.cs   TAILCALL handler / stack op
    Resumable.cs         TAILCALL: frame replacement, compiled callees, everything else re-encoded as CALL;
                         compiled entry loop follows TailCall; tracebacks print (tail call) lines
    Tier.cs              TierOps.RunCompiled (the trampoline), TierOps.TailCall, TailCallDirect (option b)
    Objects.cs           CompiledResult; CallInfo.TailCalls; LuaThread.TailResults
  src/IlTier/            TAILCALL emission; TierOptions.TailCalls (Trampoline, Interpret = option a, DirectCall = option b)
  src/BuildTime.Generator/  TAILCALL lowering; generated functions return CompiledResult
  corpus/tailcalls/      deep, method, coroutines, protected, traceback (+ .puc; .luajit except traceback)
  corpus/bench/tailcalls.lua  three-state machine handing over by tail calls (+ .puc, .luajit)
  bench/TailCalls.Benchmarks  before/after and strategy comparison (builds against main with BEFORE)
  bench/MiniVm.AotHarness     `tailcalls` mode
```

## Correctness

- **The scripts** (`corpus/tailcalls`, checked against PUC-Rio 5.1.5; LuaJIT 2.1 gives the same output):
  - million-deep self and mutual tail recursion, a tail-called method, and a chain ending in a .NET function;
  - a tail call passing on all of its callee's results;
  - a captured upvalue closed before its frame is replaced;
  - tail calls inside a coroutine that yields mid-chain, and in a coroutine body;
  - an error at the bottom of a million-deep chain caught by `pcall` above it, and `return pcall(f)`;
  - the non-tail forms (`return (f(x))`, `return f(x), 1`, `return 0 + f(x)`), which still overflow the stack as in PUC-Rio.
- **Where they run:**
  - every interpreter variant: the four switch variants, the handler table, the stack interpreter and the resumable interpreter (`TailCallTests`);
  - the IL tier in every mode: compiled at the first call, in the background, and with registers in locals;
  - build-time generated code, where a generated frame yields mid-chain and the interpreter resumes it;
  - NativeAOT.
- **Language subset:** method calls are skipped on the handler and stack variants, and coroutines and `pcall` run only on the resumable one. Those variants never had these features.
- **Compiled-only chain:** a function compiled with no tier installed tail-calls itself a million times. The trampoline reruns the compiled code in one frame.
- **Compiler:** only a lone, unparenthesized call in return position becomes `TAILCALL` (9 cases).
- **Tracebacks:** the traceback through `a → b → c` has PUC-Rio's shape (Lua frames and two `(tail call)` lines, in order) in the interpreter and every IL tier mode. The test compares shape because mini-vm's tracebacks have no line numbers.
- **The rest of the suite:** 649 tests pass across the five test projects, three times in a row. One earlier full run had one failure that didn't repeat in three later runs or in the project alone. Its name wasn't captured.

**LuaJIT differs on tracebacks:** LuaJIT 2.1 prints no `(tail call)` lines and names the frame after the function that was replaced. It also prints addresses, so it has no traceback fixture. PUC-Rio is the reference for tracebacks (D-019).

## Performance

BenchmarkDotNet default job (D-003), `MemoryDiagnoser`. "Before" is `main` (`91ab58e`) with the same benchmark project, where every tail call pushes a frame. The `tailcalls` chains are 100,000 calls deep so that `main` can run them.

**Tail-call-heavy code** (`tailcalls`, ms):

| Engine | main | this change |
| --- | ---: | ---: |
| SwitchPacked | 250.0 | 148.3 |
| Resumable | 271.3 | 145.1 |
| IL tier, trampoline | 256.7 | 97.8 |
| IL tier, (a) leave tail-calling functions to the interpreter | | 147.4 |
| IL tier, (b) direct .NET call while the stack has room | | 151.9 |

- Replacing the frame beats pushing one by 1.7–1.9× in the interpreters. The frame and value stacks stay small, instead of growing to 100,000 frames on every chain.
- The trampoline is 1.5× faster than (a) and (b). Option (b) is no faster than interpreting. The likely reason, not traced, is that its nested .NET calls run out of stack and fall back to the interpreter. It is also bounded by the frame limit, so it is not an option for M1.
- In a second full run on a busier machine, every number rose by 15–100%, but the order was the same: trampoline 113.9, interpreters 166.9 and 167.5, (a) 163.7, (b) 181.6.

**Code without tail calls**, alternating `main` and this change twice (ms, mean of each run):

| Benchmark | main, 1st | change, 1st | main, 2nd | change, 2nd | Change |
| --- | ---: | ---: | ---: | ---: | ---: |
| `fib`, SwitchPacked | 34.1 | 36.8 | 35.2 | 33.4 | none (within noise) |
| `closures`, SwitchPacked | 20.2 | 21.4 | 20.7 | 20.4 | none (within noise) |
| `fib`, IL tier | 21.7 | 23.6 | 21.3 | 22.6 | +7% |
| `closures`, IL tier | 14.5 | 15.2 | 14.7 | 15.5 | +5% |

- **The IL cost:** compiled functions now return through `RunCompiled`, which checks for a tail call after every compiled call, including calls from functions that never make one.
- **Recovering it in M1:** the compiled caller could check the outcome inline, and the trampoline loop could run only when the result is `TailCall`. Also, a callee whose prototype contains no `TAILCALL` can never return `TailCall`, so it can be called directly.
- **Allocations:** none changed. `fib` allocates 0 B before and after; `closures` allocates the same 3,680,032 B (its closures); `tailcalls` allocates 0 B. Steady-state calls still allocate nothing (D-027).

## NativeAOT

`MiniVm.AotHarness tailcalls` published with no trim or AOT warnings. All 14 script-and-variant cases match PUC-Rio, as they do under the JIT. The IL tier is trimmed away under NativeAOT (D-034), so this checks the interpreters, which is where AOT hosts run.

## Limits of the spike

- mini-vm has no varargs or `__call`, so `return f(...)` and a `__call` callee are untested.
- `return pcall(f)` in a frame that wants all results (a host or coroutine entry frame) passes on only the status. M1's variable-result calls remove this case.
- Tracebacks are compared by shape, not by text.
