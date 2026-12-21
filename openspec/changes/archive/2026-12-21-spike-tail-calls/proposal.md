# Proposal

**Milestone:** M0 (spike). Specs are skipped (`skip_specs: true`); the output is measurements and a recommendation for M1.

## Why

Lua 5.1 requires proper tail calls. The reference manual (§2.5.8) makes `return f(args)` a tail call and says a program may make an unlimited number of nested tail calls. Scripts depend on this for state machines, loops written as recursion, and continuation-passing code. PUC-Rio runs a tail-recursive function ten million calls deep without trouble.

None of the spikes covered it. The mini-vm IR has no tail-call instruction, so `return f(x)` compiles to a call followed by a return. Every tail call pushes a frame, and a deep tail-recursive loop fails with "stack overflow" at the 200,000-frame limit (D-018). The question matters for the architecture because of the compiled tiers: the IL tier (D-032) and the build-time compiler (D-035) call compiled functions as .NET calls, which grow the .NET stack. A tail call there has to hand control back to a loop instead, and that changes the `CompiledFunction` contract shared by every tier.

**The question:** how should each back end implement proper tail calls, what does that cost on ordinary call-heavy code, and what does the shared contract between tiers need to carry?

## What Changes

This is a throwaway spike in `spikes/mini-vm/`.

- **Front end:** the compiler emits `TAILCALL` for `return f(args)` (a single call in return position, not wrapped in parentheses), as PUC-Rio does.
- **Interpreters:** every variant runs `TAILCALL` by reusing the current frame. It closes the frame's upvalues, moves the callee and its arguments down to the frame's base, and continues. A tail call to a .NET function is an ordinary call followed by a return.
  - The non-reentrant variants (`SwitchPacked`, `SwitchStruct`, `HandlerTable`, `Stack`, `Resumable`) replace the frame in place.
  - The reentrant variants (one .NET call per Lua call) loop inside the same .NET frame instead of recursing.
- **Compiled tiers:** `CompiledFunction` gains a third outcome, "tail call pending". The compiled caller sets up the frame and returns that outcome, and a trampoline in the tier's call helper (and in the interpreter where it calls compiled code) runs the callee. This applies to the IL tier and to the build-time compiler, which share the contract.
  - Compared against two cheaper options: leaving functions that make tail calls to the interpreter, and a direct .NET call when the stack has room (which is what the tier does now).
- **Debug info:** tracebacks show a `(tail call)` entry where a frame was replaced, as PUC-Rio does, and `debug.traceback`-style output matches across tiers.
- **Tests:** ten-million-deep tail recursion, mutual tail recursion, a tail call to a .NET function, a tail call inside a coroutine that yields, a tail call under `pcall`, a tail-called method (`return obj:m()`), and varargs (`return f(...)`). Each runs on every interpreter variant and both compiled tiers, and is checked against PUC-Rio fixtures.
- **Measurement:** BenchmarkDotNet on `fib`, `closures` and a tail-call-heavy script, before and after, on the interpreter and the IL tier. The trampoline's cost is the main number.
- **`RESULTS-tailcalls.md`:** the numbers and the recommendation.

**Out of scope:**
- Full `debug` library semantics beyond tracebacks (`debug.getinfo` on a tail-called frame is checked only for what tracebacks need).
- LuaJIT's trace-level tail-call handling; looah's tiers aren't tracing.

**Ordering:** builds on the interpreter (D-017/D-018), calls (D-026–D-028), IL tier (D-032) and build-time compiler (D-035) spikes.
