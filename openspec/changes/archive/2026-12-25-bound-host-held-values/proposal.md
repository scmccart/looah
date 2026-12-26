# Proposal

## Why

`MaxMemory` bounds what an engine's scripts hold, but the engine only sees what Lua itself reaches. What a script gives to a .NET object is held by the host. By chaining tables through a `LuaTable` property, `h.leader = { prev = h.leader, pad = pad }`, a script held 114 MB under a limit of 8 MB. Strings, copied lists and other bound objects have the same gap. An untrusted script must not get past its limit through an ordinary generated binding.

## What Changes

- **What a conversion gives to the host counts** against the memory limit for as long as .NET has it: tables, functions and other Lua values, bound objects, and strings and copied collections from 256 bytes on. This covers properties, method arguments and table views, in generated bindings and in hand-written ones that use `Argument<T>` and `Convert<T>`, and the results of `Invoke`.
- **Values of weak keys** in a table that only the host holds count, also in a host's list.
- **What the host drops stops counting.** Before a refusal that garbage could cause, the engine has .NET collect, first only what is young.
- **`Load` near the limit** has .NET collect too, before it refuses source for lack of memory.

**Out of scope:** what a host function stores after reading an argument with `Check…` or by index, and what a host's own marshaler makes. `ILuaMemoryHolder` is still the way to report those.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `script-containment`: values given to the host count against the memory budget.

## Impact

- Code: `HostKept` in `Looah.Runtime`, called by `LuaReading`, `LuaCallContext.Argument`, `LuaAssignment.Convert` and `LuaObjectBinding`; `MemoryBudget` collects in two steps. No public API changes.
- Decisions: D-090, which closes the open cost in D-089.
