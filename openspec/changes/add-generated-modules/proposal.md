# Proposal

## Why

Most of what a host gives scripts is functions: `game.spawn("orc", 3)`, `audio.play(sound)`. Generated bindings cover objects and classes, but not these. A host has to write a `LuaLibrary` by hand, and convert each argument and result itself.

## What Changes

- **`[LuaModule("game")]`** on a partial class makes it a `LuaLibrary`. `engine.Open(new GameApi(world))` puts a table `game` in the globals, with a function for each marked method. Methods can be of the instance, so they reach the host's state without statics.
- **Methods** marked `[LuaMember]` convert as those of objects do: overloads, optional and `ref` parameters, spans, generic methods, callbacks.
- **Constants and readonly fields** marked `[LuaMember]` are values in the table.
- **Events** marked `[LuaMember]` are the functions `add_x` and `remove_x`.
- **`Global = true`** puts the functions in the globals themselves.
- **Static classes the host doesn't own:** `[LuaModule("mathf", Type = typeof(MathF))]` with `[LuaInclude("Round")]` takes their static methods and constants.
- **`partial void OnInstall(LuaEngine engine, LuaTable table)`** lets the host add what the generator doesn't, such as class objects and enum tables.

**Milestone:** M3, 5 of 6, first part.

**Out of scope:** interfaces implemented by Lua tables, and `async` methods with the scheduler (next); live properties of a module, for which a host can give scripts a `[LuaObject]`.

## Capabilities

### New Capabilities

- `generated-modules`: libraries of functions generated from a class.

### Modified Capabilities

None.

## Impact

- Code: one attribute in `Looah.Runtime`; the binding reader, model and writer in `Looah.Generators`.
- New diagnostic: LUA012, a class that can't be a module.
- Decisions: D-094. It builds the `[LuaExport]` of D-027, as a library and not as a method that fills a table.
