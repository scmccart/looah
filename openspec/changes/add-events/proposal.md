# Proposal

## Why

A game tells its mods what happens through events, and a binding refuses them today. A host has to keep a list of Lua functions by hand for each event, call them, survive their errors, bound what scripts add and drop them on a reload. Methods that take a callback have the same problem.

## What Changes

- **Events** marked `[LuaMember]` or taken by `[LuaInclude]` become two methods: `player:add_damaged(f)` and `player:remove_damaged(f)`. Static events have them on the class object.
- **Delegates as parameters:** a method that takes a delegate, such as `After(double seconds, Action callback)`, takes a Lua function.
- **One function is one handler:** the delegate made from a function equals any other made from it for the same type in the same binding, so `remove_damaged(f)` finds what `add_damaged(f)` added, and so does a host's own `Off(callback)`.
- **Errors in handlers** go to `LuaEngineOptions.HandlerError` if the host sets it. Then one mod's error neither stops the other handlers nor reaches the code that raised the event.
- **Memory:** each subscription counts against `MaxMemory` for as long as .NET has it.
- **`Dispose`** takes the engine's handlers off the events they are on, and those that a host keeps elsewhere do nothing.

**Milestone:** M3, 4 of 6, third part.

**Out of scope:** delegates given to scripts (results and properties); delegates with `ref` or `out` parameters; handlers that yield; events raised on another thread, which the engine doesn't support for any call.

## Capabilities

### New Capabilities

- `events`: Lua functions as handlers of .NET events and as delegate arguments.

### Modified Capabilities

None.

## Impact

- Code: a handler type and a per-engine map of handlers in `Looah.Runtime`, `LuaEngine.Dispose`, a new option; the binding reader, resolver, model and writer, and the conversions, in `Looah.Generators`.
- **Changed for hosts:** a marked event or delegate parameter used to be a build error.
- Decisions: D-093. It builds the rest of D-030.
