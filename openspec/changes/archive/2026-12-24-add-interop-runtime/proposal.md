# Proposal

## Why

M3 generates bindings between .NET types and Lua. Generated code needs something in the runtime to call, and the spike's version can't be ported: it used static metatables (engine R9), a `ConditionalWeakTable` (banned, D-081) and .NET string keys, which would allocate on every member access.

## What Changes

- `LuaObjectBinding<T>` says which members of a .NET class scripts reach. A derived class, written by hand here and generated in the next change, defines them. `LuaEngine.Binding<TBinding>()` makes one per engine.
- Reading and writing a property runs the binding directly from the index operation, with no function call.
- An object is one userdata for as long as a script keeps it, so it works as a table key. A binding can opt out.
- Scripts can't reach a binding's metatable.
- `LuaCallContext.Argument<T>` reads an argument with the strict conversions of typed calls (D-068).
- **BREAKING:** `LuaUserdata`'s constructor is internal. `LuaEngine.CreateUserdata` replaces it and charges the memory budget.

**Milestone:** M3, 1 of 6.

**Out of scope:** the generator and its attributes (`add-generated-objects`), collections and table shapes, overloads and events, the scheduler, and `__gc`.

## Capabilities

### New Capabilities

- `object-bindings`: how .NET objects look to scripts.

### Modified Capabilities

- `host-engine-api`: making userdata, and strict arguments.
- `script-containment`: bound objects count against the memory budget.

## Impact

- Code: new `src/Looah.Runtime/Interop/`, `LuaOps.Index` and `NewIndex`, `LuaCallContext`, the standard library's uses of `LuaUserdata`.
- Decisions: D-085, which revises D-016 (key matching) and D-031 (identity).
