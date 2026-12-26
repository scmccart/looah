# Design

## Context

D-027 planned `[LuaExport]` on static methods, with a generated `RegisterLua(LuaTable)`. Since then a host installs functions with `engine.Open(LuaLibrary)`, so that a sandbox can be read from its setup code, and ports are constructor arguments (host-ports R1).

## Decisions

### D1. The marked class becomes the library

The generated part derives from `LuaLibrary`, as a `[LuaBinding]` class becomes a binding. The host makes the object, with a constructor of its own, so what a module can reach is visible where it is opened. A static class can't be a base, so it is refused with a hint: make it an ordinary class, whose members can stay static.

One object can be opened in several engines. The generated functions take the engine from the call and keep nothing.

### D2. A table of functions and values

The table is a plain one, new at each `Install`, as those of the standard libraries are. Scripts can add to it or replace a function, for the whole engine; a host that runs mods apart gives each an environment.

- A constant or readonly field is converted once, at `Install`.
- A property is refused. Its value would be a copy of what it was at that time, which looks live and isn't. The message names the two ways out: a method, or a `[LuaObject]`.
- A field that can change is refused for the same reason.

### D3. Methods are those of a class object

They take what a script passes from argument 0, whether they are static or not, and are read, resolved and printed as the static methods of a binding are (D-091, D-092). The only differences are the object, which is `this`, and the engine, which is the call's. So the module is another form of the binding model, and the part of the writer that prints methods is shared.

An event's functions add to and remove from the module's own event. The sender of an `EventHandler` is nil, as a module isn't an object scripts can hold.

### D4. Classes the host doesn't own

`Type` names a class whose static members `[LuaInclude]` takes. Unlike in `[LuaBinding]`, it can be static. Members of an instance and constructors are refused: there is no object, and a class object is the place for `new`.

### D5. Names

The module's name is the attribute's, or the class's by the assembly's naming policy. `Name` and `Install` are taken by `LuaLibrary`, so a class that declares them is refused.

`OnInstall` is a partial method, which C# leaves out if the host doesn't write it.

## Risks

- **A module replaces a global of its name,** `string` too. That is what `Open` does for every library.
