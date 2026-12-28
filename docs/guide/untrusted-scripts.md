# Untrusted scripts

A mod can come from anyone. looah is built so that a script can neither crash your program nor reach anything you didn't
give it, but some of the limits are yours to choose.

## Checklist

1. **Open only `LuaLibraries.Safe`,** and add to it what a mod needs, one library at a time. A new engine has no
   libraries at all, and none of the safe ones reaches files, the process or the clock.
2. **Set a [time limit](#a-time-limit) for each call,** one that `pcall` can't catch. Without it, `while true do end` never returns.
3. **Lower [`MaxStringLength` and `MaxPatternSteps`](#limits).** Nothing can interrupt a single call into the library. With the
   defaults, one call can take seconds.
4. **Set `AllowCollect = false`.** Otherwise `collectgarbage()`, which is one of the safe functions, stalls your program with a
   full .NET collection each time a script calls it. The cost is that a script with weak tables, or one that gives your
   objects many values, can be [refused memory](#memory) that a collection would have freed.
5. **Lower [`MaxMemory`](#memory)** to what one mod may use, and set .NET's heap limit if the process needs a hard bound.
6. **Give files through a `LuaFolder` or a `LuaMemoryFileSystem`,** read-only if you can, with `MaxBytesWritten` if not. See
   [files, a clock or the process](standard-library.md#give-scripts-files-a-clock-or-the-process).
7. **Leave out `Debug`, `Environments`, `OsProcess` and `OsEnvironment`.** Read [the note on `Package`](modules.md) if some of
   your own code has an environment that mods must not see.
8. **Give each mod its own engine** if mods must not affect each other. Within one engine they share the globals and the
   string metatable.
9. **Check what your own functions and objects allow.** The sandbox ends where your code begins: a bound method that
   takes a path or a count has to check it. Call `engine.ChargeMemory` before allocating what a script asked for.
10. **Let `LuaExitException` through** where your code catches exceptions around a script's callback or an event:
    `catch (Exception e) when (e is not LuaExitException)`. Otherwise the script goes on after its time is up.
11. **Treat messages and tracebacks as the script's text.** Escape control characters before you log them. See
    [`ChunkName`](scripts.md#handle-errors) for which script a function is from.

One thing about your program does show through the safe libraries: `collectgarbage("count")` gives the size of the whole
process's managed heap. Replace that global if it matters.

## Limits

Runaway recursion, deep .NET↔Lua nesting and huge argument lists raise catchable Lua errors
("stack overflow", "C stack overflow") rather than crashing the process, and the engine stays usable afterwards. The
limits belong to the host:

```csharp
var engine = new LuaEngine(new LuaEngineOptions
{
    MaxCallDepth = 10_000,   // frames per thread (default 200,000)
    MaxNesting = 100,        // .NET-to-Lua re-entries (default 200)
    CheckedMode = true,      // throw if two .NET threads use the engine at once
});
var chunk = (LuaLoadResult.Loaded)engine.Load("local function f() return 1 + f() end f()", "=sample");
LuaCallResult r = engine.TryCall(chunk.Function, [], []);
Console.WriteLine(r.Error.AsString()); // sample:1: stack overflow
```

Three more limits bound what one library call or conversion can do, since a host can't interrupt it:

- **`MaxStringLength`:** the longest string a script can build, 256 MB by default. `string.rep`, `gsub` and `format`
  check their result against it before building it, and raise "string length overflow".
- **`MaxPatternSteps`:** the most matching steps one `find`, `match` or `gsub` call may take, 100 million by default.
  Past it, the call raises "pattern too complex", so a pattern that backtracks exponentially fails instead of running
  for minutes. An honest `gsub` takes one to two steps per byte, so the default covers subjects up to about 50 MB. A
  host that allows longer strings should raise this limit too.
- **`MaxConvertedEntries`:** the most entries one [conversion of a table](tables.md#exchange-tables) reads, 10 million by default. Past
  it, the conversion fails with "table too large to convert".

## A time limit

A count [hook](debugging.md#hooks) is called every so many Lua instructions, and what it throws stops the script. The
host sets it, and the script needs no `debug` library for it. This one looks at a clock:

```csharp
var engine = new LuaEngine(new LuaEngineOptions
{
    AllowCollect = false,
    MaxMemory = 64 << 20,       // what the mod may keep
    MaxStringLength = 1 << 20,  // these two bound a single library call, which no hook can interrupt
    MaxPatternSteps = 100_000,
});
engine.Open(LuaLibraries.Safe);

var clock = TimeProvider.System;
var limit = TimeSpan.FromMilliseconds(50);
long start = 0;
LuaValue watch = engine.CreateFunction("time limit", (ref LuaCallContext c) =>
    clock.GetElapsedTime(start) < limit ? 0 : throw new LuaExitException(1));
engine.MainThread.SetHook(watch, LuaHookMask.Count, count: 1_000); // once, before there are coroutines or jobs

var mod = (LuaLoadResult.Loaded)engine.Load("while true do pcall(function() while true do end end) end", "=mod");
try
{
    start = clock.GetTimestamp(); // each time you enter Lua
    engine.TryCall(mod.Function, [], []);
}
catch (LuaExitException)
{
    Console.WriteLine("stopped"); // the engine can still be used
}
```

- **Set the start time each time you enter Lua,** and be ready to catch `LuaExitException` there. That is not only `Call`, `TryCall`
  and `Invoke`, but also `Resume`; a scheduler's `Start`, `RunAsync`, `Tick` and `RunPending`; `RunFinalizers`; raising an event or
  calling a delegate that a script handles; and any member of a contract. Don't do it in a function that a script called, or
  the script can renew its own limit.
- **Set the hook before you create threads or start jobs.** They inherit it when they are made, and have none otherwise.
- **`LuaExitException` passes every `pcall`,** and `TryCall` and `HandlerError` too. It is also what `os.exit` throws, if you open
  `OsProcess` with a port that returns.
- **The limit is passed a little,** by what 1,000 instructions and the library calls among them take. The worst script we tried took
  half a second with these options. Lower the count or the options to come closer.

## An instruction budget

A budget counts instructions instead of time, so it stops a script at the same place in every run and on every machine:

```csharp
var engine = new LuaEngine(new LuaEngineOptions { AllowCollect = false });
engine.Open(LuaLibraries.Safe);
LuaValue spent = engine.CreateFunction("budget", static (ref LuaCallContext c) => throw new LuaExitException(1));
var stubborn = (LuaLoadResult.Loaded)engine.Load("while true do pcall(function() while true do end end) end", "=mod");
try
{
    engine.MainThread.SetHook(spent, LuaHookMask.Count, count: 1_000_000); // before each call: the count starts again
    engine.TryCall(stubborn.Function, [], []);
}
catch (LuaExitException)
{
    Console.WriteLine("stopped"); // the engine can still be used
}
```

- **Set the hook again before each call.** The count goes on from one call to the next, so otherwise a harmless script that is
  called every frame reaches it too, sooner or later. Use the same function and count each time: only then does it renew
  the budget of coroutines and jobs, too.
- **It doesn't bound time.** A library call is one instruction, however long it takes, so within a million instructions a
  hostile script can run for a minute, even with low [limits](#limits). Use a time limit for scripts that you don't trust.
- **A Lua error is the gentler way:** `c.ThrowError("…")` in the hook. A script can catch that one and go on for
  another million instructions, for ever if it likes. Use it for scripts that you trust to stop.

Coroutines that the script starts share the countdown. The [runtime compiler](performance.md#compile-hot-functions) works under a count hook.

## Memory

`MaxMemory` bounds what an engine's scripts can keep, 256 MB by default: tables, strings, functions, coroutines, loaded
code and the libraries' buffers. An allocation that would pass it raises "not enough memory", which a script can catch.
Only what scripts can still reach counts, so a script may allocate and drop any amount. The refusal comes at the same
allocation in every run, whatever .NET's collector does, unless the script uses weak tables or [finalizers](finalizers.md),
or gives values to the host.

```csharp
var engine = new LuaEngine(new LuaEngineOptions { MaxMemory = 8 << 20 }); // 8 MB
var greedy = (LuaLoadResult.Loaded)engine.Load("kept = {} for i = 1, 1e9 do kept[i] = { i } end", "=mod");
LuaCallResult r = engine.TryCall(greedy.Function, [], []);
Console.WriteLine(r.Error.AsString()); // not enough memory
engine.Globals[engine.CreateString("kept")] = LuaValue.Nil; // let go of what the script kept
var next = (LuaLoadResult.Loaded)engine.Load("local t = {} for i = 1, 1000 do t[i] = i end return #t", "=mod");
Console.WriteLine(engine.Call(next.Function).AsNumber()); // 1000
```

What to know when choosing a value:

- **It is measured now and then, not at every allocation.** An engine can hold up to an eighth more than `MaxMemory`
  before it notices. Each measurement visits everything the scripts hold. `engine.MeasureMemory()` makes one when it
  suits the host, such as on a loading screen, and returns the size in bytes.
- **It doesn't bound the process.** What scripts drop stays in the process until .NET collects it, on top of
  `MaxMemory` and of what other engines hold. A script that retries at the limit can make the process several times
  larger than its budget for a while. A host that needs a hard bound sets the collector's heap limit as well
  (`System.GC.HeapHardLimit` in `runtimeconfig.json`, or `DOTNET_GCHeapHardLimit`), well above the budgets' sum:
  passing that one is an `OutOfMemoryException`, which no script can catch.
- **Weak tables depend on the collector.** An entry with a weak key keeps its value until .NET has collected the key, and
  counts until then. Before refusing for such values, the engine runs a blocking collection, first of young objects and
  then, if that didn't make room, of everything. The second comes at most once per sixteenth of `MaxMemory` allocated, or
  per 16 refusals. `AllowCollect = false` turns both off, as it does for `collectgarbage`; a script that fills a
  weak-keyed table with large values may then be refused memory that a collection would have freed.
- **What scripts give to your objects counts too,** until your code lets go of it and .NET has collected it: Lua values,
  bound objects, and strings and copied collections of 256 bytes or more that a binding, `c.Argument<T>`,
  `value.Convert<T>`, `Invoke` or a table view converted. `player.Inventory = null` frees a table as clearing a global
  does; after letting go of much, call `engine.MeasureMemory()`, so that the engine may collect it when it needs room.
  A bound object counts as 64 bytes, whatever it holds. Here too the engine has .NET collect before it refuses, unless
  `AllowCollect` is false: then a small limit can refuse a script that passes a new table at each call.
- **Only a running script is refused.** What the host allocates between calls counts, but never fails. `engine.Load`
  is the exception: it rejects source that doesn't fit, with "not enough memory" as the message.
- **After a refusal the engine stays usable.** If scripts still hold the memory, drop it as above, or drop the engine.
- **A count hook sees the measuring.** The work is taken from the hook's countdown, so an instruction budget also
  stops a script that keeps the engine measuring. A script's own count hook then runs earlier than its count says.

Host functions take part too. Call `engine.ChargeMemory(bytes)` before allocating something whose size a script chooses.
If the memory outlives the call, let its owner implement `ILuaMemoryHolder`. The engine finds a holder that a userdata
wraps or that is the target of a host function's delegate; register any other with `engine.AddMemoryHolder`. A holder
must report Lua values it got in any way but a conversion, such as `c[0]` or `c.CheckTable(0)`, or they aren't counted.
The same goes for a host's own list of many short strings or small arrays.
