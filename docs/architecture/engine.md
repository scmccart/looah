# Engine

How Lua code executes. Governs `Looah.Runtime` and `Looah.IlTier`, the code `Looah.Generators` emits, and any library function in `Looah.StdLib` that calls back into Lua. Code review enforces the **Rules** section; reviewers cite rules by number (`engine R3`).

## Why

Three back ends must give identical results, call each other freely, and suspend each other's coroutines. That holds only while they share one frame model and one implementation of each operation. The engine also runs untrusted mods inside a game's frame loop, so a script must not be able to crash the process, and steady-state execution must not create garbage.

This code is deliberately imperative and mutable. [pure-core](pure-core.md) does not apply here.

## The idea

- A Lua thread owns a value stack and an array of `CallInfo` frames. Everything needed to continue a function is in its frame.
- Every tier runs the frame its caller pushed and leaves the same state behind, so execution can move between tiers at any call, return or yield.
- What an opcode *means* is written once, in shared helpers. Tiers differ in how they reach those helpers, not in what they do.

```csharp
// The contract a compiled function implements, whether emitted as IL or generated as C#.
internal delegate CompiledResult CompiledFunction(LuaThread thread);
internal enum CompiledResult { Returned, TailCall, Switched, Stopped }
```

Compiled code runs the frame on top of the thread, from its saved pc. It calls other compiled code directly. For anything else that needs a frame or the loop (an interpreted callee, a metamethod in Lua, a yield, a raised error, a collection), it saves its frame and returns `Switched`, or `Stopped` if the loop must be left as well. Each compiled caller passes that on, so one loop per entry into the engine goes on from the frame on top, and enters the compiled code again at the saved pc.

## How it applies here

| Area | Decided shape | Why |
| --- | --- | --- |
| Values | 16 bytes: an object reference plus NaN-boxed scalar bits; `default` is nil. Public as `LuaValue`, which these docs call `Value` | D-009 |
| Strings | byte strings with a fixed-seed hash; up to 40 bytes shared through the engine's bounded string cache. A script can make any number collide, so a table with more than 32 keys in one chain keeps insertion order and finds its keys by a hash keyed with a per-process secret, which must never decide an order | D-010, D-082 |
| Interpreter | register bytecode in 32-bit words, one `switch` loop, resumable from saved frames | D-017, D-025 |
| Tables | array part plus chained node array; string-keyed records use bounded shapes | D-021, D-038 |
| Metatables | cached metamethod lookups, cleared on any raw write | D-023 |
| Weak tables | a separate store on weak handles; a weak key's value is held until the key dies, as in Lua 5.1, then dropped by a sweep that does bounded work per write. Never `DependentHandle` | D-024, D-081 |
| Finalizers | a small object beside a userdata with a `__gc` has the .NET finalizer, which only queues it; the handler runs on the engine's thread, when the host or `collectgarbage` asks, or a script makes more | D-031, D-097 |
| .NET functions | `ref LuaCallContext`, with explicit continuations to yield | D-026 |
| .NET objects | a binding per type and engine, called by the shared index helpers with no frame; one userdata per object, through a map of weak handles; generated from attributes | D-085, D-086 |
| .NET classes | a class object per binding: a userdata, whose members are a second binding, for static members and constructors. Scripts can't change or forge one | D-092 |
| Events and delegates | one generated handler object per function, whose method the delegates call; each subscription is budgeted while .NET has it, and comes off when the engine is disposed. An error's object never enters another engine | D-093 |
| Host libraries | a class the host constructs and opens, whose generated part fills a plain table with functions and constants | D-094 |
| .NET data | copied to and from tables by marshaler structs that compose as type arguments; one conversion's depth, entries and memory are bounded | D-087 |
| .NET collections, live | bindings over `IList<T>` and `IDictionary<K, V>` whose elements cross by those marshalers; what scripts add is budgeted while it is there | D-088 |
| Values given to the host | what a conversion hands over is remembered by weak handles, and budgeted for as long as .NET has it | D-090 |
| Lua tables, typed in .NET | generated partial properties over raw access to one entry each, through the same marshalers | D-089 |
| Lua objects as .NET interfaces | a generated class per interface, which finds each member through the table's metatable at each use; members with a body are optional | D-095 |
| Jobs that wait | pooled coroutines that only a scheduler resumes, and only when the host pumps it. Time is what the host passes, and each pump looks at the tasks that jobs wait for | D-028, D-096 |
| Calling Lua | rented stack slots, typed `Invoke` | D-027 |
| IL tier | one `DynamicMethod` per function, compiled in the background when a counter of calls and iterations runs out, and entered in the middle of a running loop. Each access by a constant name remembers where the name was, by a layout's number or a node's index, never by a reference. Under a count hook a function runs in a second compiled form that counts its instructions and returns to the loop before an event is due; under any other hook it is interpreted | D-032, D-033, D-099, D-100, D-101 |
| Build-time tier | one C# method per function, generated from a project's scripts over the same helpers, public in `Looah.CompilerServices`. A script's assembly has its source, which the engine compiles as any other, and the methods are used if they were made from the same instructions. Under a hook the function is interpreted, or uses the IL tier's counting form | D-035, D-102 |
| Tail calls | the frame is replaced; compiled code returns `TailCall` to a trampoline | D-042 |

## Rules

- **R1. Every tier MUST run on the shared frame contract.** A function runs the `CallInfo` frame its caller pushed, keeps its registers in the thread's value stack, and reports a `CompiledResult`. Compiled code starts no interpreter loop and catches nothing. A private frame or register model breaks mixed calls and yields (D-032, D-035, D-042, D-099).
- **R2. An operation's semantics MUST be written once**, in a runtime helper every tier uses. A tier may specialise operands or skip a check it has proved unnecessary; it must not reimplement arithmetic, comparison, indexing, calling or error behaviour. A helper whose meaning or signature changes needs a new `ProtoFingerprint.Contract`, since assemblies built earlier call it (D-102).
- **R3. A Lua-to-Lua call MUST NOT recurse in .NET without a bound.** It pushes a frame and continues. Only compiled code calls compiled code directly, while the engine has used less than 64 KB of .NET stack since it was entered (`CompiledOps.HasStack`); past that it returns to the loop, so depth has the same limit in every tier. Every .NET-level re-entry (host call, resume, metamethod called from .NET) counts against the nesting limit and checks `TryEnsureSufficientExecutionStack` (D-018, D-025).
- **R4. A script MUST NOT be able to end the process.** Runaway recursion becomes a Lua error, and anything else a script can grow without limit has a cap or is owned by its engine, where the host can drop it. An uncatchable .NET failure (stack overflow, access violation) reachable from Lua is a security bug.
  - **Every allocation whose size or number a script chooses MUST be charged to the engine's `MemoryBudget` before it is made**, and before any state changes, so that a refusal leaves everything as it was. A library charges through `LuaEngine.ChargeMemory`.
  - **.NET state that holds Lua values or script-made buffers MUST report them** through `ILuaMemoryHolder` (libraries) or the engine's trace (`MemoryTrace`, runtime types). What isn't reported is forgotten at the next measurement.
  - Something left uncharged needs a bound of its own, stated beside it.
- **R5. The hot path MUST NOT allocate in steady state**, beyond the objects Lua itself creates (tables, closures, strings, coroutines). No boxing, LINQ, captured lambdas, iterators, `params` arrays or string formatting there. The budgets are in D-041.
- **R6. Only `Looah.IlTier` may generate code at run time**, and hosts install it behind `RuntimeFeature.IsDynamicCodeSupported` and its feature switch. No other assembly uses `Reflection.Emit`, compiled expression trees or `MakeGenericType` on unknown types. The runtime never references the tier (D-034).
- **R7. Interop MUST NOT use reflection** to find or call members. Generated code does it. A reflective convenience API needs a design, trimming annotations and no trim or AOT warnings.
- **R8. An engine is single-threaded, and Lua MUST resume only on the thread its host drives it from.** Work finishing elsewhere only enqueues. Background tier compilation reads the immutable `Proto` alone and publishes its result with a volatile write (D-028, D-033).
- **R9. Mutable state MUST belong to an engine, not to a static.** Static data is immutable or computed once. A static cache that scripts can fill leaks between engines and never shrinks (D-038).
- **R10. Slots above the live frames MUST be cleared** before they can keep garbage alive or show a reused thread's old values (D-024, D-040). A new frame still clears all of its registers, since the slots above its caller's can hold old temporaries of a larger frame further down (D-100).
- **R11. The layout of `Value` MUST stay inside `Value` and its helpers.** Other code asks for a type or a payload; it doesn't decode bits. This keeps a later 5.4 mode possible (D-009).
- **R12. Unchecked access (`Unsafe`, `ref` arithmetic, `MemoryMarshal`) MUST rest on an invariant stated beside it**, such as "the compiler bounds `A` by `Proto.MaxStack` and the frame reserved that many slots". Bytecode that did not come from our compiler doesn't have that guarantee, so loading it stays opt-in for the host.
- **R13. Line numbers, tracebacks and error messages MUST be the same in every tier.**
- **R14. A change to the hot path MUST come with before-and-after BenchmarkDotNet results**, time and allocations. If it touches a decision in the log, it updates that entry.

## Anti-patterns

- **A fast path in one tier that handles a metamethod slightly differently.** Instead: put the fast path in the shared helper, or prove the slow case can't occur.
- **A `try`/`catch` or .NET call per Lua `pcall`.** Instead: a frame flag, with unwinding at the loop boundary (D-025).
- **A static dictionary used as a cache.** Instead: a field on the engine, with a cap.
- **`Microsoft.Extensions.ObjectPool` or locks in the runtime.** Instead: the engine's own free list; it is single-threaded (D-040).
- **Pooling something Lua may still hold,** such as a thread from `coroutine.create`.
- **A hot method that takes a span and also has a `stackalloc`, or that returns a struct of more than 16 bytes.** Each call can write a value in pieces and at once read it back whole, which stalls the processor for ten cycles or more. Instead: put the `stackalloc` in a separate method on the rare path, or let the caller own the buffer; write a big struct in place, or return its parts (D-083).

## PR checklist

- [ ] New or changed operations live in a shared helper, and every tier uses it (R1, R2).
- [ ] No new .NET recursion without the nesting and stack checks (R3).
- [ ] Anything a script can grow is capped or owned by its engine (R4, R9).
- [ ] New script-driven allocations are charged before they happen, and new state holding Lua values is traced or reported, with a case in `MemoryBudgetTests` or `MemoryAttackTests` (R4).
- [ ] No new steady-state allocation, with an allocation test for a new path (R5).
- [ ] No dynamic code outside the IL tier, no reflective interop, no AOT warnings (R6, R7).
- [ ] New unchecked access states its invariant (R12).
- [ ] Benchmarks attached for hot-path changes (R14).

## References

[Spike decision log](../spikes/decision-log.md), [enforcement](enforcement.md).
