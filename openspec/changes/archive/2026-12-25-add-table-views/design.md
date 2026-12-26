# Design

## Context

D-016 decided on copies and views as separate opt-ins, on the spike's stand-ins. The product's conversions need the engine, which a `LuaTable` doesn't know, and compose as marshalers (D-087). Governing rules: engine R4, R5, R14; pure-core R5–R8; types-and-errors R4, R5; testing R5, R6, R9.

## Goals / Non-Goals

**Goals:** reading or writing one entry costs what raw access and a conversion written by hand do, with no allocation of its own; errors that name the entry; views wherever conversions go.

**Non-Goals:** running metamethods; a view of a table's array part.

## Decisions

### D1. Partial properties over a table
The host declares `[LuaTableView] partial struct` or `partial class` with partial properties. The generator writes their bodies, a constructor `(LuaEngine engine, LuaTable table)`, and one private field, a `LuaTableAccess` that holds both. Properties that aren't partial, methods and a class's own fields are left alone.
- **Structs** cost no allocation, also when nested. But C# refuses `player.Stats.Agility = 10` on a struct that a property returns (CS1612), so a local is needed. **Classes** allow it and allocate a small object at each read of a nested one. So both are allowed, and the host chooses.
- **Alternative:** an interface that the generator implements. Each use through it would box or dispatch, and there would be no type to name for construction.

### D2. Access is raw and immediate
A getter looks up the key and converts; a setter converts and stores. Nothing is cached, so a view sees every change by a script. Metamethods are ignored, as in copies: a property that ran Lua code could yield, fail or change the table in the middle of host code.
- Keys come from `LuaEngine.TableKeys`, as for shapes, so a lookup compares references.
- Names follow the assembly's policy; `[LuaMember("name")]` gives another.

### D3. nil
nil is null for a type that can be null, and an error for one that can't. Setting null removes the entry. There are no defaults: `player.Level ?? 1` says it at the use.

### D4. A failed read is a `LuaException`
The table's contents are the script's doing, so it is a Lua error, as a wrong result of a call is. In a method a script called it goes on to that script. The message starts with the view: `'PlayerView.level' is a string: a number was expected`. A view without a table, `default(PlayerView)`, is the host's mistake: `InvalidOperationException`. So that a script can't cause that, a `[LuaTable]` shape requires its struct views unless they can be null.

### D5. The nested `LuaView` is a marshaler
To Lua it gives the table itself, not a copy; from Lua it wraps any table, without looking at the entries. A `[LuaTableView]` type is therefore converted wherever a `[LuaTable]` one is: in bindings, shapes, collections and other views, and in typed calls after `RegisterMarshaler`. The table counts as a Lua value that .NET holds, so the budget for collections (D-088) treats a struct view as a struct with a Lua value in it.

### D6. Collections and shapes in a view are what they are elsewhere
A `List<T>` or `[LuaTable]` property copies at each read and stores a new table at each write. No warning: unlike a script, the host's author sees the type, and one copy into a local is a fair way to use it. The guide says so.

## Failure cases

| Case | Result |
| --- | --- |
| Type that isn't partial, is a record (its `ToString` would follow a script's cycle), generic, static, abstract, a ref struct, has a base class, a primary constructor, a `required` member or a second mark, or a struct with fields of its own, which would have no order (CS0282) | LUA010 at the type |
| Partial property that is static, an indexer, by reference, or has an `init` accessor | LUA004 at the property |
| Type without a conversion | LUA001 at the property |
| Two properties with one key | LUA003 |

A refused property still gets a body, so that it has one error and not the compiler's too. An indexer and a property by reference don't, nor does one whose type doesn't exist.

## Risks

- **A read that sets up a `LuaReading`** for a single number may cost more than the lookup. → Benchmarked against raw access by hand.
