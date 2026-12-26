# Design

## Context

The spike's compiled code ran an interpreter loop nested in it for a callee that wasn't compiled, caught `pcall`'s errors itself, and left a frame to the interpreter for good after a yield (D-032). Since then the product's loop has gained frames for metamethods and continuations, errors raised without exceptions (D-084), exits for collections and finalizers (D-065, D-097) and a hooked form (D-075). All of them work by one rule: the frame is saved, the loop is left, and `Run` enters it again at `ci.Pc`.

## Decisions

### D1. Compiled code returns to the loop instead of nesting one

```csharp
internal delegate CompiledResult CompiledFunction(LuaEngine engine, LuaThread thread);
internal enum CompiledResult { Returned, TailCall, Left }
```

A compiled function runs the frame on top, from its `ci.Pc`.

- `Returned`: the frame is popped and its results are in place. Only a frame of kind `Call` returns this.
- `TailCall`: another function has replaced it in its frame.
- `Left`: the state is saved, and the loop continues with whatever frame is on top.

Compiled code calls a compiled callee directly. For everything else it pushes the frame, as the interpreter does, and returns `Left`. Each compiled caller passes `Left` on, so the loop runs the callee with no compiled code below it on the .NET stack. When the callee returns, the loop enters the caller's compiled code again.

So there is one loop per entry into the engine, as today. Yields, raised errors, collections, metamethod frames, `pcall` and continuations need nothing of their own in compiled code, which has no `try`.

`Left` stands for the spike's `Yielded` too: the loop looks at `engine.Interrupted`, as it does after a host call.

*Alternative:* the spike's nested loop. It needs its own handling of every reason to leave, and each nested loop counts toward `MaxNesting`, so a script could fail compiled and not interpreted.

### D2. Points of entry

The compiled function starts with a `switch` over the pcs where it can be entered: 0, the instruction after each call, and each target of a backward jump. At any other pc, such as after a metamethod's frame returned, the interpreter runs on and enters the compiled code at the next loop iteration or call.

This also moves a running loop into compiled code, which D-033 had ruled out as too complex. With entry points it costs nothing more.

### D3. A third form of the loop

`Execute` is generic over a mode. `HooksOff` and `HooksOn` stay. `Tiered`, chosen when the thread has no hook and the engine has a compiler, adds:

- at `Enter`: if the function has compiled code with an entry at the frame's pc, run it. Otherwise count the call if the pc is 0.
- at a backward `JMP`, `FORLOOP` and `TFORLOOP`: count, and at zero look for compiled code or ask for it.

The tests are constants in the other two forms, so an engine without a compiler runs today's code.

A thread with a hook runs `HooksOn`. `SetHook` already makes the loop leave at the next return of a host call, and compiled code makes the same test in the same places.

### D4. One counter per function

`LuaProto.Heat` counts down. A call takes 1 and an iteration takes 1 from a budget scaled so that the thresholds of D-033 hold (1,000 calls or 10,000 iterations). At zero the compiler is asked. While it works, or after it refused, the counter starts again, so the common path tests one field.

A long function needs more calls, in proportion to its length. Otherwise a script could make the compiler work for milliseconds with a function that returns at once.

### D5. What is compiled, and its limits

- **Length:** functions over a fixed number of instructions stay interpreted. The .NET JIT stops optimizing very large methods, and gives them very large stack frames. The limit is measured in this change.
- **Memory:** compiled code isn't charged to the script's `MaxMemory`. If it were, a script could run out of memory in one tier and not in the other. The compiler has its own limit per engine, on an estimate of the native code's size. An object with a finalizer, kept by the function, gives the room back.
- **Queue:** in the background, one function at a time per engine and a short queue. A request that doesn't fit is dropped, and the function asks again later.

### D6. Depth of compiled calls

Each direct call uses .NET stack. The engine counts compiled frames that are active, over all of its nested loops, and at a fixed number a call returns `Left` instead. The .NET stack then unwinds and the loop goes on from the frame on top, with the whole allowance again if nothing is nested.

So compiled code uses a bounded amount of .NET stack for the whole engine, whatever the recursion. `MaxCallDepth` and `MaxNesting` give their errors where the interpreter gives them.

*Alternative:* the spike's probe of the stack every eighth call. It costs more, depends on the host's stack, and lets compiled frames use up what nested calls need.

### D7. Instructions

`CompiledOps`, in the runtime, has a helper per instruction, with constant operands.

- The fast path is `AggressiveInlining`: number arithmetic, comparisons, raw table reads and writes, moves and loops.
- Anything else goes to a slow helper that isn't inlined, takes the instruction word and its pc, saves the pc and calls `LuaOps`, as the loop does. It returns whether to go on or leave.
- Where the loop has the same slow path, both call the same code (engine R2).

A register is reached through a `ref` to the frame's base, taken again after anything that can move the stack.

### D8. Host API

```csharp
if (RuntimeFeature.IsDynamicCodeSupported && LuaIlCompiler.IsSupported)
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
