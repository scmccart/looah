# Proposal

## Why

A host that keeps state or configuration in a Lua table has two ways to use it from C#. `[LuaTable]` copies all of it, which cost 512 ns and 664 B to read one field in the spike (D-016), and doesn't write back. Raw access by string keys is live, but untyped, and each key and conversion is written by hand.

## What Changes

- **`[LuaTableView]`** on a partial struct or class: the generator implements its partial properties, each of which reads or writes one entry of a Lua table, converted.
- **A view is made** with `new PlayerView(engine, table)`, or by a conversion: the generated `LuaView` is a marshaler, so views are parameters, results, elements of collections and properties of other views.
- **A wrong or missing entry** throws a `LuaException` that names the view and the entry when the property is read. A property whose type can be null gives null for a missing one.

**Milestone:** M3, 3 of 6, third part.

**Out of scope:** a live .NET list over a Lua table, change notifications, metamethods, and default values other than null.

## Capabilities

### New Capabilities

- `table-views`: typed live access from .NET to the entries of a Lua table.

### Modified Capabilities

None.

## Impact

- Code: `[LuaTableView]` and `LuaTableAccess` in `Looah.Runtime`; a reader, model and writer in `Looah.Generators`; diagnostic LUA010.
- Decisions: D-089. D-016's views are built.
