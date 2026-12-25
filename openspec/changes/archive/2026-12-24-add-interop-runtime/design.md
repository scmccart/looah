# Design

## Context

D-016 chose a string `switch` for member names and D-031 a cached userdata per object, both measured on stand-ins. Product strings are bytes, and D-081 banned the cache's type and proposed a map of weak handles, unbuilt. Governing rules: engine R2, R4, R5, R7, R9, R12 and R14, types-and-errors R5 and R6. Everything is in `Looah.Runtime`.

## Goals / Non-Goals

**Goals:** the contract generated code targets, proved with hand-written bindings; no allocation for reading, writing or calling a member, or for passing an object Lua already holds.

**Non-Goals:** binding structs, choosing a binding by run-time type, inline caching of members.

## Decisions

### D1. The index operation calls the binding directly
A binding's `__index` and `__newindex` are a `MemberAccessor`, a kind of host function that `LuaOps.Index` and `NewIndex` recognise. They call the binding with no frame and no nested loop. Every tier calls those helpers, so it holds for all of them (engine R2).
- An accessor has no `LuaCallContext`, so it can't yield. It may call Lua through the engine, as any .NET code can.
- An error in an accessor has the position of the running line. An exception becomes a Lua error as a host function's does (types-and-errors R6).
- **Alternatives:** an ordinary `__index` function, with the name found by a table or by comparing bytes. Both are measured in `MemberDispatchBenchmarks`.

### D2. Names are looked up in a table per binding
A `LuaTable` maps a name to a method's function or a property's number, and the binding switches on the number. The lookup uses the hash the string already has. Reading an unknown name gives nil, as a table does. Assigning to one is an error, since the value would be lost. `GetItem` and `SetItem` get such keys, so that a collection's view can use a binding too.

A setter gets a `LuaAssignment`, whose `Convert<T>` raises the error with the member's name. One line per property is then all the generator writes.

### D3. Identity: a map from the object to a weak handle on its userdata
One map per binding, chained by the object's identity hash. The userdata holds the object, never the reverse, so nothing chains through the collector (D-081). When Lua drops the userdata and .NET collects it, the object gets a new one next time.
- One map per binding and not per engine: a shared one would give an object crossing under a second binding the first one's members (D-031).
- The finalizer that frees the handles belongs to the map, which holds nothing that leads to the engine, so a dropped engine still goes in one collection.
- Costs more than a plain userdata for objects passed once. `identity: false` turns it off, and then `__eq` compares the objects.

### D4. Bindings are found by a slot per type
As converters are (D-068): a static index per binding type into an array on the engine. No reflection, and `static abstract Create` makes the binding, so NativeAOT needs nothing kept.

`RegisterBinding<T, TBinding>()` makes `T` convert through the binding wherever `LuaConvert<T>` is used, so generated code treats a bound type as any other. The binding is made on first use: types that refer to each other would otherwise make one another without end.

### D5. Script arguments convert strictly
`Argument<T>` accepts what `LuaConvert<T>` does: `"10"` isn't a number. Overloads will be chosen by Lua type, which coercion would make ambiguous. The `Check…` methods keep `luaL_check*`'s rules.

### D6. Metatables are protected
`__metatable` is the type's name, so `getmetatable(player)` gives `"Player"` and `setmetatable` refuses. The debug library, which a host opts in to, still sees the real one, so the accessors check the object they are given.

### D7. A binding's members work only on its own userdata
Methods, accessors, arguments and conversions check the userdata's metatable, then the object's type. With only the type checked, a script could take `heal` from an object with a full view and call it on one whose binding hides it, or assign such an object to a property and read it back with the full view.
- **Cost:** an object crossing under a derived class's binding isn't accepted where the base class is expected. The generator knows both, so `add-generated-objects` decides how a binding names the ones it accepts.
- `is T` is a call in code .NET shares between types, so a binding keeps the last type that passed and compares that first.

## Failure cases

| Case | Result |
| --- | --- |
| Unknown or read-only member assigned, wrong type assigned, wrong `self` | Lua error naming the member and type |
| Accessor throws | Lua error with the exception as its value |
| Accessor or `Create` missing or wrong, a name defined twice | `InvalidOperationException` or `ArgumentException`: host misuse |
| Budget reached while wrapping an object | "not enough memory" |

## Risks

- **Many short-lived objects fill the map between collections.** → Dead entries go when the map is full or measured, entries are charged, and an attack test covers a host function that makes objects for a script.
- **How many entries of the map are dead is the collector's doing,** so a replay can be refused memory, or stopped by a count hook, at another instruction. → As for weak tables (D-081); documented.
