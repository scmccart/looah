# Proposal

## Why

Scripts can use the objects a host gives them, but not the class: they can't make an object, call a static method, read a constant or name an enum's values. Generic methods, such as `GetComponent<T>()`, are build errors. A host has to write each of these by hand.

## What Changes

- **Class objects:** `engine.Binding<Player.LuaBinding>().ClassObject` is a value the host can give to scripts, such as the global `Player`. Scripts reach the class's marked static members through it, and can't change it.
- **Constructors** marked `[LuaMember]` are `Player.new(...)`, overloaded as methods are.
- **Static methods, properties, fields and constants** marked `[LuaMember]` are members of the class object. For a class the host doesn't own, `[LuaInclude]` takes its static members too, `[LuaInclude("new")]` its constructors, and `[LuaMember(Static = true)]` adds a function of the binding's own.
- **`[LuaEnum]`** on an enum generates a class, `ColorLua`, that makes a table of its names and values.
- **Generic methods** are bound for the types `[LuaGeneric(typeof(...))]` lists. A script says which with a leading argument: a class object or the type's name.

**Milestone:** M3, 4 of 6, second part.

**Out of scope:** events; static classes, which generated libraries will cover; generic classes opened from Lua; enums the host doesn't own.

## Capabilities

### New Capabilities

- `class-objects`: static members, constructors, enums and generic methods for scripts.

### Modified Capabilities

None.

## Impact

- Code: `LuaObjectBinding` and `LuaCallContext` in `Looah.Runtime`; the attributes; the binding reader, resolver, model and writer, and an enum reader and writer, in `Looah.Generators`.
- **Changed for hosts:** `[LuaMember]` on a static member of a `[LuaObject]` used to be an error. `[LuaInclude]` of a name that static members share now takes those too.
- New diagnostic: LUA011, an enum that can't be given to Lua.
- Decisions: D-092. It replaces the class tables of D-030, and builds the generic methods of D-029.
