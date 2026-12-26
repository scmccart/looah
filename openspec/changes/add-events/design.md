# Design

## Context

D-030 planned `add_<name>` and `remove_<name>`, and a cache of delegates so that removing works. The spike kept that cache in a `ConditionalWeakTable`, which `src/` bans (D-081), and looked at neither memory, errors nor `Dispose`. Since D-090 the engine keeps weak handles on what scripts gave to the host, and counts it.

## Decisions

### D1. A handler object per function, and no cache of delegates

.NET compares delegates by target and method. So the generator writes a class for each delegate type, with a method of its signature, and the engine keeps one object of it per function:

```csharp
private sealed class LuaHandler0 : LuaHandler
{
    public void Invoke(int amount) => base.Run([/* amount, to Lua */]);
}

self.Damaged += new DamagedHandler(engine.Handler<LuaHandler0>(function).Invoke);
```

A delegate made again from the same handler equals the first, which `-=` relies on. The map goes from the function to a weak handle on the handler, as `IdentityMap` does for userdata. The handler holds the function and the engine, so both live as long as a subscription does.

- **Alternative:** one cached delegate per function and type. It needs the same map, and couldn't count each subscription (D3).
- **Alternative:** an extension method on the function as the delegate's target. It needs no map, but a function doesn't know its engine.

### D2. Two methods, with .NET's rules

`add_damaged(f)` twice calls `f` twice, and removing takes one away. Removing what isn't there does nothing. The names follow the naming policy: `add_damaged`, `addDamaged`, or `AddDamaged` as declared. A name given in the attribute replaces `damaged`.

A table with `__call` isn't taken: only a function has the identity that removing needs.

### D3. Each subscription counts

`for i = 1, 1e9 do p:add_damaged(f) end` grows the event's list with one known function. So each `add` makes a new delegate, and the engine has one list of all its subscriptions, with a weak handle on the delegate and one on the object. Each counts, with its place in the event's list. If the host clears the event, .NET collects the delegates and they stop counting. No cap of its own: like all else, subscriptions are bounded by `MaxMemory`.

### D4. Errors

A handler runs in the middle of host code that raised an event and expects no Lua error. If one escapes, the handlers after it aren't called. So `HandlerError`, an `Action<LuaException>`, gets it, and the handler returns the default of its type.

Without the option the exception escapes, as from any other call into Lua. Swallowing it silently would hide the errors of a host that never heard of the option.

Only a `LuaException` goes there, which is also what an exception of a host function in the handler becomes. Anything else, such as a bug in looah, always escapes (types-and-errors R6).

### D5. Dispose

A mod is reloaded by disposing its engine, while the player it subscribed to lives on. An entry of the engine's list (D3) also has a static function that takes the delegate off its event. `Dispose` calls each, then takes the function and the engine from every handler, so a delegate that the host keeps elsewhere does nothing and keeps no engine alive.

The list drops the entries of dead delegates and objects when it is full or measured. Removing leaves the entry to that, as finding it would take a search.

.NET copies an event's list to take a delegate off, so removing n of them costs n²/2, and a script may have millions. `Dispose` would then take hours, and no hook could interrupt it. So an object with more than 16,384 subscriptions keeps them, and they do nothing. The bound is on the total work, so many objects near that number share it.

- **Alternative:** a cap on subscriptions. A removed one counts until .NET collects it, so a loop that adds and removes would reach the cap.

### D6. The sender

Most .NET events are `EventHandler<T>`, whose `object sender` has no conversion. For a delegate with the shape `(object sender, T e)`, the sender is given as this binding gives its objects, or as nil if it is another object. A plain `System.EventArgs` says nothing, and is left out.

### D7. What a delegate's signature may have

Parameters convert to Lua as results do, and a result converts from Lua as an argument does. An event whose delegate returns a value is taken too: .NET gives the raiser the last one. `ref`, `out`, span and pointer parameters are refused, at the event or the method. A nullable delegate parameter takes nil.

## Risks

- **Raising allocates if the host's arguments do,** such as strings. Numbers and objects with a userdata allocate nothing, which a test asserts.
- **`Dispose` runs the host's `remove` accessors.** An exception there doesn't stop the others, and is thrown at the end, as for owned resources.
- **A handler that subscribes while its event is raised** isn't called until the next time, by .NET's rules.
