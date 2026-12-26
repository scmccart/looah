# Design

## Context

The spike's compiled code ran an interpreter loop nested in it for a callee that wasn't compiled, caught `pcall`'s errors itself, and left a frame to the interpreter for good after a yield (D-032). Since then the product's loop has gained frames for metamethods and continuations, errors raised without exceptions (D-084), exits for collections and finalizers (D-065, D-097) and a hooked form (D-075). All of them work by one rule: the frame is saved, the loop is left, and `Run` enters it again at `ci.Pc`.

## Decisions

### D1. Compiled code returns to the loop instead of nesting one

```csharp
internal delegate CompiledResult CompiledFunction(LuaThread thread);
internal enum CompiledResult { Returned, TailCall, Switched, Stopped }
```

A compiled function runs the frame on top, from its `ci.Pc`.

- `Returned`: the frame is popped and its results are in place. Only a frame of kind `Call` returns this.
- `TailCall`: another function has replaced it in its frame.
- `Switched`: the state is saved, and the loop continues with whatever frame is on top.
- `Stopped`: as `Switched`, but the loop must be left too, since its boundary frame returned, the thread yielded or raised, or `engine.Interrupted` is set.

Compiled code calls a compiled callee directly. For everything else it pushes the frame, as the interpreter does, and returns `Switched`. Each compiled caller passes that on, so the loop runs the callee with no compiled code below it on the .NET stack. When the callee returns, the loop enters the caller's compiled code again.

So there is one loop per entry into the engine, as today. Yields, raised errors, collections, metamethod frames, `pcall` and continuations need nothing of their own in compiled code, which has no `try`.

`Stopped` stands for the spike's `Yielded` too: `Run` looks at why, as it does after a host call.

*Alternative:* the spike's nested loop. It needs its own handling of every reason to leave, and each nested loop counts toward `MaxNesting`, so a script could fail compiled and not interpreted.

### D2. Points of entry

The compiled function starts with a `switch` over the pcs where it can be entered: 0, each target of a backward jump, and what follows every instruction that can leave (calls, and all that can run a metamethod). A basic block starts there in any case, so an entry costs a place in the `switch`. At any other pc the interpreter runs on to the next entry.

This also moves a running loop into compiled code, which D-033 had ruled out as too complex. With entry points it costs nothing more.

### D3. A third form of the loop

`Execute` is generic over a mode. `HooksOff` and `HooksOn` stay. `Tiered`, chosen when the thread has no hook and the engine has a compiler, adds:

- at `Enter`: if the function has compiled code with an entry at the frame's pc, run it. Otherwise count the call if the pc is 0.
- at a backward `JMP`, `FORLOOP` and `TFORLOOP`: count, and at zero look for compiled code or ask for it.

The tests are constants in the other two forms, so an engine without a compiler runs today's code.

A thread with a hook runs `HooksOn`. `SetHook` already makes the loop leave at the next return of a host call, and compiled code makes the same test in the same places.

### D4. One counter per function

`LuaProto.Heat` counts down from the threshold for iterations. An iteration takes 1, and so does returning into the function. A call takes the ratio of the two thresholds of D-033 (1,000 calls or 10,000 iterations, so 10). At zero the compiler is asked. While it works, or after it refused, the counter starts again, so the common path tests one field.

A long function needs more calls, in proportion to its length. Otherwise a script could make the compiler work for milliseconds with a function that returns at once.

### D5. What is compiled, and its limits

- **Length:** the .NET JIT stops optimizing a method past fixed counts of IL bytes, IL instructions, basic blocks and uses of locals. Its code is then slow, with a stack frame of 8 bytes and more for each Lua instruction (3 to 13 KB, against 2 KB at most). `CountingIL` counts the same things as it emits, and such a function stays interpreted. Depending on what a function does, that is from about 400 instructions on. None over 2,000 is tried, since compiling takes milliseconds.
- **JIT time:** `CreateDelegate` doesn't run the JIT, which would then hold up the first call on the engine's thread. `RuntimeHelpers.PrepareDelegate` runs it on the compiling thread.
- **Memory:** compiled code isn't charged to the script's `MaxMemory`. If it were, a script could run out of memory in one tier and not in the other. The compiler has its own limit per engine, on an estimate of the native code's size. An object with a finalizer, kept by the function, gives the room back.
- **Queue:** in the background, one function at a time per engine and a short queue. A request that doesn't fit is dropped, and the function asks again later.

### D6. Depth of compiled calls

Each direct call uses .NET stack. The engine remembers the stack's address at its outermost loop. Compiled code starts, from a call or from the loop, only within 64 KB of it, over all of the engine's nested loops. Further on, a call returns `Switched`: the .NET stack unwinds, and the loop goes on from the frame on top with the whole allowance again. In a loop nested deeper than that, functions are interpreted.

.NET makes sure of 128 KB before each nested loop, so compiled code and what it calls always fit. `MaxCallDepth` and `MaxNesting` give their errors where the interpreter gives them.

*Alternatives:*
- A limit on the number of compiled frames, 128. A test with the largest functions overflowed 256 KB with 18 of them, since the JIT decides how large a frame is, and calls through .NET functions weren't counted.
- The spike's probe of the stack every eighth call. It costs more, depends on the host's stack, and lets compiled frames use up what nested calls need.

### D7. Instructions

`CompiledOps`, in the runtime, has a helper per instruction, with constant operands.

- The fast path is `AggressiveInlining`: number arithmetic, comparisons, raw table reads and writes, moves and loops.
- Anything else goes to a slow helper that isn't inlined, takes the instruction word and its pc, saves the pc and calls `LuaOps`, as the loop does. It returns whether to go on or leave.
- Where the loop has the same slow path, both call the same code (engine R2).

A register is reached through a `ref` to the frame's base, taken again after anything that can move the stack.

### D8. Host API

```csharp
if (RuntimeFeature.IsDynamicCodeSupported && LuaIlCompiler.IsEnabled)
{
    options = options with { Compiler = new LuaIlCompiler() };
}
```

`LuaRuntimeCompiler` is an abstract class that only looah's assemblies can derive from. The runtime sees its internals to `Looah.IlTier`, as an exact list that the layer test checks. A compiler object holds options and counts only, so engines can share one.

`LuaIlCompilerOptions` has the two thresholds, `Background`, and the limit on compiled code.

## Risks

- **The background thread reads a function while the engine runs it.** It reads only what never changes: code, constants and counts. The result is published with a volatile write (engine R8).
- **A script that alternates between compiled and interpreted code** pays for leaving and entering. The other side becomes hot soon, unless it is too long to compile. Benchmarks include that case.
- **Values kept alive by the JIT's temporaries** could delay a collection a script asks for (D-065). Compiled code has left the .NET stack by then, as the loop has. `CollectionTests` runs on both tiers.
