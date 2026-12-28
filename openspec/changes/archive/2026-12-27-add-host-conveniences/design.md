# Design

## D1. The time limit is a count hook that the engine sets

The interpreter and the compiled tiers have a count hook already, every thread inherits it, and it costs nothing when it isn't used. The engine sets one on the main thread as it is made, which looks at the clock every 1,000 instructions. A second mechanism beside it would need a second test in the loop.

A thread has one hook, so with a limit nobody else can set one: `LuaThread.SetHook` throws and `debug.sethook` raises an error. Otherwise a script with the `debug` library could take the limit off.

## D2. The time starts when the host enters

Every entry into the engine passes one guard, which counts entries in checked mode. With a limit it counts them too, and the first one, when no other is in progress, reads the clock. A call that a script's function makes back into the engine is inside that entry, so a script can't renew its own time. Running finalizers now passes the guard as well.

## D3. The limit's exception is a `LuaExitException`

That type already passes every `pcall`, `TryCall` and coroutine, and hosts are told to let it through where they catch exceptions. `LuaTimeLimitException` derives from it, so that rule stays one rule.

## D4. An unregistered marked class converts by its objects

Each object of a marked class can give its own binding (`ILuaObject`), for objects that are declared as a base class. When a class that isn't registered is asked for, the engine makes a converter that uses this. From Lua, it takes a userdata only if the object's own binding made it, or one that extends that: another binding may hide members, and a round trip through the host must not uncover them.

## D5. A disposed engine is one more reason to stop at the guard

The same flag that says "count entries" says "disposed", so the fast path still tests one field. Stopping a job goes through although the engine is disposed, since disposing a scheduler does that.
