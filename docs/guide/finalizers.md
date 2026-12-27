# Finalizers

A userdata whose metatable has a `__gc` gets that function called once .NET has found it to be garbage. Scripts make such
userdata with `newproxy(true)`, and a host with `engine.CreateUserdata(value, metatable)`. The functions wait until the
engine may run them, on the thread that uses it. So call `RunFinalizers` now and then, such as once a frame:

```csharp
var engine = new LuaEngine(new LuaEngineOptions { HandlerError = e => Console.WriteLine("script: " + e.Message) });
engine.Open(LuaLibraries.Safe);
var chunk = (LuaLoadResult.Loaded)engine.Load(
    """
    local guard = newproxy(true)
    getmetatable(guard).__gc = function() closed = true end
    """,
    "=sample");
engine.Call(chunk.Function);
engine.RunFinalizers();   // once a frame: runs those of what .NET has collected by itself, and costs nothing if there is none
engine.Collect();         // has .NET collect now, and runs them too: for a loading screen
Console.WriteLine(engine.Globals[engine.CreateString("closed")].AsBoolean()); // True
```

- **A scheduler's `Tick` and `RunPending` do it too,** after the jobs. So do `collectgarbage()` and
  `collectgarbage("step")` in a script. A script that makes more such userdata, or much of anything, while some wait has
  them run as it goes.
- **An error goes to `HandlerError`,** and the next one runs. With none set, the call that ran it throws, or the script
  that was running gets the error, and the rest wait. An error during `collectgarbage` is always raised in the script that
  called it.
- **When .NET collects isn't fixed,** so neither is when a `__gc` runs, or whether it ever does. A host that replays its
  scripts, and needs the same run each time, should set the global `newproxy` to nil.
- **An [instruction budget](untrusted-scripts.md#an-instruction-budget) covers them,** unlike in Lua 5.1, where no hook runs in a `__gc`. They
  can't yield.
- **`Dispose` runs none.** Release what the host must have back in .NET, with `engine.Own(resource)`.
- **The `__gc` must be in the metatable when the userdata gets it,** as from Lua 5.2 on, but for `newproxy`. If yours comes
  later, call `engine.KeepForFinalizer(userdata)`. The objects of a [binding](objects.md) have none.
- **If your object has a .NET finalizer,** or holds a `SafeHandle`, that has run by the time its `__gc` gets it, as both die
  in the same collection. Keep such an object in a collection of your own, and take it out in the `__gc`.
- **Userdata that wait don't count against `MaxMemory`,** as other garbage doesn't. What is added to them while they wait
  does. A script could also pass data from one dead userdata to the next, so an engine that runs finalizers has .NET make a
  full, blocking collection now and then, `AllowCollect` or not: at most once for each that .NET has made by itself, and
  for each half of `MaxMemory` allocated. A second follows if dead userdata held much. If they turn out to pass on more
  than the limit, they are dropped, and "not enough memory" is raised like an error in a `__gc`.
