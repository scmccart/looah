# Design

## Context

D-030 planned `add_<name>` and `remove_<name>`, and a cache of delegates so that removing works. The spike kept that cache in a `ConditionalWeakTable`, which `src/` bans (D-081), and looked at neither memory, errors nor `Dispose`. Since D-090 the engine keeps weak handles on what scripts gave to the host, and counts it.

## Decisions

### D1. A handler object per function, and no cache of delegates

.NET compares delegates by target and method. So the generator writes a class for each delegate type, with a method of its signature, and the engine keeps one object of it per function:

```csharp
private sealed class LuaHandler0 : LuaHandler<Action<int>>
{
    public override Action<int> CreateDelegate() => Invoke;

    private void Invoke(int amount) => base.Run([/* amount, to Lua */]);   // in the try of D4
}

self.Damaged += c.Subscribe<Action<int>, LuaHandler0>(1, self, static (source, handler) => /* source.Damaged -= handler */);
self.Damaged -= c.Unsubscribe<Action<int>, LuaHandler0>(1);
```

A delegate made again from the same handler equals the first, which `-=` relies on. The map goes from the function to a weak handle on the handler, as `IdentityMap` does for userdata. The handler holds the function and the engine, so both live as long as a subscription does.

The classes are each binding's own, as a handler gives objects the way its binding does (D6), and a binding may hide members. So delegates of one function are equal within a binding, and not across two.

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

The generated method has the `try`, around converting the arguments too: an engine at its memory limit can't wrap an object, and the raiser mustn't see that either.

If two engines share an object, a script of one can raise an event that a script of the other handles, and catch its error. The error's object would then lead into the other engine, perhaps to functions that only its scripts were given. So where an error that left another engine leaves a host function of this one, it becomes its text, and the original is the inner exception. Strings, numbers, booleans and nil stay as they are. This holds for host functions that call another engine too.

Only an engine's outermost handler reports its error there. One that ran because another handler raised an event passes it on, and the outer handler fails with it, unless its script catches it. A handler can be a host function that raises its own event. Two of them make two calls at each level, so if each level's error stopped there, 2^200 calls would run, without one instruction for a count hook to see.

Only a `LuaException` goes there, which is also what an exception of a host function in the handler becomes. Anything else, such as a bug in looah, always escapes (types-and-errors R6).

### D5. Dispose

A mod is reloaded by disposing its engine, while the player it subscribed to lives on. An entry of the engine's list (D3) also has a static function that takes the delegate off its event. `Dispose` takes the function and the engine from every handler, then calls each, so no script runs meanwhile, and a delegate that the host keeps elsewhere does nothing and keeps no engine alive.

The list drops an entry once .NET has collected its delegate, and for no other reason. Not when a script removes the function: a method of the host's may have added an equal delegate, or the accessor may remove the first of several, or none. Nor when the object dies: it may be a view made for the call, which passed the delegate on to the real one. That entry counts, but `Dispose` can't take it off, so the delegate stays and does nothing.

A removal counts as an instruction for each entry: .NET copies the event's list, and a script that removes and adds again on a long one could otherwise do hours of work that an instruction budget doesn't see. Those removed since the last collection count too, though most are garbage: only the event knows whether a removal took one off, and one that doesn't still searches the list.

.NET copies an event's list to take a delegate off, so removing n of them costs n²/2, and a script may have millions. `Dispose` would then take hours, and no hook could interrupt it. So an object with more than 16,384 subscriptions keeps them, and they do nothing. The bound is on the total work, so many objects near that number share it. If many objects pass their handlers on to one event, the counts don't show it, so `Dispose` also stops once .NET has allocated 2 GB of copies.

- **Alternative:** a cap on subscriptions. One that the host clears counts until .NET collects it, so scripts would reach the cap at random.

### D6. The sender

Most .NET events are `EventHandler<T>`, whose `object sender` has no conversion. For a delegate with the shape `(object sender, T e)`, the sender is given as this binding gives its objects, or as nil if it is another object. A plain `System.EventArgs` says nothing, and is left out.

### D7. What a delegate's signature may have

Parameters convert to Lua as results do, and a result converts from Lua as an argument does. An event whose delegate returns a value is taken too: .NET gives the raiser the last one. `ref`, `out`, span and pointer parameters are refused, at the event or the method. A nullable delegate parameter takes nil.

## Risks

- **Raising allocates if the host's arguments do,** such as strings. Numbers and objects with a userdata allocate nothing, which a test asserts.
- **`Dispose` runs the host's `remove` accessors.** An exception there doesn't stop the others, and is thrown at the end, as for owned resources.
- **Engines that share an object share its events' lists.** A script pays for its own engine's handlers when it removes one, and not for the thousands that another engine may have on the event.
- **A handler that subscribes while its event is raised** isn't called until the next time, by .NET's rules.
