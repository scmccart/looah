# Proposal

## Why

Mods are often objects that the host calls: a plugin with `on_load` and `on_tick`, an AI with `choose_target`. The host has an interface for that already, which its own C# plugins implement. For a Lua table it must look up each function by name, pass the table as `self`, and convert arguments and results, at every call.

## What Changes

- **`[LuaContract]`** on an interface generates a class that implements it over a Lua table. `interface IPlugin` gets `IPluginLua`.
  - A method calls the table's function of that name, with the table as `self`. `PassSelf = false` leaves `self` out.
  - A property reads and writes the table's entry.
  - Both see what the script sees: a function found through the metatable's `__index`, as in a Lua class, counts.
- **It is a conversion.** `engine.Invoke<IPlugin>(chunk)`, a parameter `Register(IPlugin plugin)` of a bound object, a property and a list element all take a table. Given back to Lua, it is the same table.
- **Optional members** are those with a body in the interface. If the table has none, C#'s default implementation runs.
- **Errors** of the script, a missing function and a wrong result are `LuaException`s for the caller, as with `Invoke`.

**Milestone:** M3, 5 of 6, second part.

**Out of scope:**
- delegates marked `[LuaContract]`, which D-027 planned. Parameters and events take delegates (D-093), and `Invoke` calls a function with types.
- interfaces the host can't mark, such as those of another assembly
- `Task` results, which come with the scheduler

## Capabilities

### New Capabilities

- `generated-contracts`: .NET interfaces implemented by Lua tables.

### Modified Capabilities

None.

## Impact

- Code: an attribute and a base class in `Looah.Runtime`; a reader, a model and a writer in `Looah.Generators`; conversions of marked interfaces.
- New diagnostic: LUA013, an interface that can't be a contract.
- Decisions: D-095. It builds the `[LuaContract]` of D-027.
