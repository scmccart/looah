# Design

## Context

D-031 chose a queue that .NET's finalizers fill and the host's thread empties. D-081 made weak tables use weak handles, freed by the table's own finalizer, and left open how a key could outlive its collection.

## Decisions

### D1. A sentinel has the finalizer, not the userdata

A userdata with a `__gc` refers to a small object, its sentinel, which refers back and to the engine's queue. When both are garbage, the sentinel's finalizer pushes it on the queue, a lock-free list linked through the sentinels, which brings the userdata back. The finalizer does nothing else. Other userdata have no finalizer, whose cost .NET charges at allocation.

The queue has no reference to the engine. An engine that is dropped with such userdata still needs a second collection, as one with weak tables does, and with both it needs a third.

### D2. Which userdata have one

- Those given a metatable that has a `__gc` at that moment, through `CreateUserdata`, `LuaUserdata.Metatable` or `debug.setmetatable`. This is the rule of 5.2 and later; 5.1 looks only when the userdata dies.
- Those that `newproxy` makes with a metatable, whose `__gc` always comes later. `LuaEngine.KeepForFinalizer` does this for a host's own.

The handler is looked up when it is to run. With none, nothing runs.

Bound objects have none, even if a script with the `debug` library puts a `__gc` in their metatable. An object can cross again while its old userdata waits, and would then have two.

### D3. When handlers run

Each userdata's once, the newest first among those collected together:

1. `collectgarbage("collect")` and `("step")`, after .NET has collected and run its finalizers.
2. `LuaEngine.Collect`, the end of `LuaScheduler.Tick` and `RunPending`, and `LuaEngine.RunFinalizers`.
3. After a userdata got a sentinel, or the script's memory was measured, while others waited in the queue. 5.1 runs handlers as a script allocates, so a script that drops many such userdata doesn't grow without bound. This one runs when the .NET function returns, with the interpreter's loop off the stack.

A handler that causes a collection doesn't start others: they wait for the next occasion. A pass takes what is queued when it starts, so handlers that make more such userdata can't keep it going.

Hooks stay on, unlike in 5.1, so an instruction budget covers handlers. A handler can't yield.

### D4. Errors

`collectgarbage` raises the first error in its caller, so `pcall(collectgarbage)` catches it. The rest stay queued. For this `collectgarbage` asks for the collection as it would ask for a call, with `CollectThen`: its frame stays in place, the loop leaves the .NET stack, and then the function continues.

Elsewhere the error belongs to no caller. It goes to `HandlerError`, and the next handler runs. Without that option it is thrown, or raised in the script that runs.

### D5. Weak tables

A userdata with a sentinel is a weak key through a long weak handle, which still gives it while it waits. All other handles stay short, those for weak values too (§2.10.2: values go before the handler runs).

A userdata that is brought back can lead to a weak table that was collected with it. The table's finalizer would free its handles while a handler uses it. So:

- `WeakStore` is a `CriticalFinalizerObject`, whose finalizers .NET runs after the ordinary ones of the same collection.
- It looks at a count of the sentinels finalized. If that has changed since it last looked, it registers its finalizer again instead of freeing.

When the handler runs, the sentinel registers once more. A second finalization marks the userdata as gone for good and counts as well. A userdata without a handler is gone as soon as that is found out. A traversal skips a key that is gone, so no script can get it, and the weak table behind it, from a long handle.

A store waits like this only once. Otherwise a script that drops proxies as fast as .NET collects would keep every weak table it ever dropped, and garbage isn't in the memory limit. The second time, the finalizer hands the store to the engine's thread, which empties it when it next measures memory or begins a sweep. No other thread could: the store may be back, and in use. If a script has used it since, it is left alone.

### D6. Files

A handle's metatable has had a `__gc` that closes it, so D2 covers files. When the open-file limit is reached, a function that opens a file first asks for a collection, if `AllowCollect` is on.

`Dispose` runs no handlers, since that would run untrusted code while the host tears down. Files are closed there by the engine, as before.

### D7. Memory

A sentinel is charged with its userdata. Userdata that wait in the queue don't count against the limit, as other garbage doesn't. If they did, a script could be refused memory because .NET had just found what it dropped. D3 keeps them few: a script that makes more has them run first.

But a script can still reach what waits: in a handler, through weak keys, or through a metatable it has kept. What it stores there would be free. So:

- What handlers drop while they run counts, since nothing takes it before they end.
- What else waits counts for its growth since the first measurement after the last pass, or of the one that runs. After an error the rest keeps that first size.
- If any wait when a script's memory is measured, they are run when a .NET function next returns.

What escapes the limit is therefore what was added before the first measurement, at most the limit once more. The price is that garbage .NET finds between two measurements with no pass between them looks like growth. That takes a loop that makes no .NET call, or a handler's error that left others waiting, and a lot under dead userdata. Such a script can be refused memory.

A weak table whose key waits still holds the entry's value, and that counts. So a script that keeps a lot under such keys can be refused memory which its handlers would free.

## Risks

- **When a handler runs depends on .NET's collector,** so a replay can differ in when, and in whether an error it raises hits a script. 5.1 depends on its collector too, but that is the same in every run. A host that needs replays can leave out `newproxy`.
- **Tables that only a dead userdata leads to leave weak tables before its handler runs.** In 5.1 they stay.
- **A script can have .NET collect by reaching the file limit,** as with `collectgarbage`. `AllowCollect` turns off both.
