---
name: looah-sandboxing
description: 'Invoke when a .NET host runs Lua it doesn''t trust with looah: mods, plugins, user or player scripts, downloaded or generated code. Covers which libraries to open, a time limit that pcall can''t catch, instruction budgets, MaxMemory and the other limits, file access through LuaFolder or a memory file system, one engine per mod, and what bound .NET objects give away. Also when reviewing such a host for sandbox escapes or denial of service, or when a script hangs, stalls the garbage collector or eats memory. Use it together with looah-embedding, which has the API. Skip when every script is the project''s own, and for writing Lua (looah-scripting).'
---

# Running untrusted Lua with looah

looah is built so that a script can neither crash the process nor reach anything the host didn't give it. Memory, call depth, string length
and pattern matching are limited by default. **Running time is not**, and what the host's own objects allow is up to the host.

## The setup

Start from this, and add only what the mods need:

```csharp
var engine = new LuaEngine(new LuaEngineOptions
{
    TimeLimit = TimeSpan.FromMilliseconds(50), // for each call from your code
    MaxStringLength = 1 << 20,                 // these two bound a single library call, which can't be interrupted
    MaxPatternSteps = 100_000,
    MaxMemory = 64 << 20,                      // what the mod may keep
    AllowCollect = false,
});
engine.Open(LuaLibraries.Safe);
LuaFunction mod = engine.LoadOrThrow("while true do pcall(function() while true do end end) end", "@mod.lua");
try
{
    LuaCallResult result = engine.TryCall(mod, [], []);
    Console.WriteLine(result.Succeeded ? "fine" : result.Error);
}
catch (LuaTimeLimitException)
{
    Console.WriteLine("stopped"); // the engine can still be used
}
```

Every part of it matters:

- **`LuaLibraries.Safe` and nothing else.** A new engine has no libraries. The safe ones reach no files, process or clock.
- **`TimeLimit`** is off by default. Each call from the host has all of the time again, coroutines and jobs included. The clock is looked at every
  1,000 Lua instructions, so the limit is passed a little.
- **`LuaTimeLimitException`** isn't a Lua error, so no `pcall` and no `TryCall` catches it. Catch it where the host calls Lua. See the next section.
- **`MaxStringLength` and `MaxPatternSteps`.** Nothing can interrupt a single library call, not even the time limit. With their defaults (256 MB,
  100 million steps) one call can pass the 50 ms by many seconds. With these values, the worst script tried passed it by less than half a second.
- **`LoadOrThrow`** throws a `LuaException` for a syntax error. In a real host, catch that too, or use `Load`: see `looah-embedding`.
- **`AllowCollect = false`.** `collectgarbage()` is a safe function that otherwise makes .NET do a full, blocking collection each time.

An instruction budget, which counts instead of looking at a clock, stops a script at the same place in every run. It doesn't bound time: a script
can spend a minute in the library within a million instructions. Use it only where runs must be reproducible. It is a count hook, and so is the
time limit, so an engine can't have both: with `TimeLimit` set, `SetHook` throws and `debug.sethook` is an error.

## Where the host enters Lua

Each of these has the whole time limit. At each, catch `LuaTimeLimitException`, which `TryCall` and `HandlerError` don't take:

- `Run`, `Call`, `TryCall`, `Invoke`, and `Resume` of a thread
- `Start`, `RunAsync`, `Tick` and `RunPending` of a `LuaScheduler`. The jobs that one `Tick` runs share one limit, and whichever is running when it
  is up is stopped, though others used the time. The jobs that weren't reached stay due
- raising an event that scripts can handle, and calling a delegate that a script passed. Each handler has a whole limit of its own, so ten
  handlers can take ten limits
- any method or property of a `[LuaContract]` interface that a script implements
- `RunFinalizers`, if the engine has finalizers

Wrap this in one helper of the host. A call that a host function makes while a script waits for it is part of that script's time, so a script can't
renew its own limit.

**If a function of one engine calls into another,** catch the exception in that function. It passes the `pcall` of the calling engine's scripts too, so
otherwise one mod's endless loop also stops the mod that called it.

## Checklist for a host or a review

| Check | Why |
| --- | --- |
| `TimeLimit` set, and `LuaTimeLimitException` caught at **every** entry into Lua | `while true do end` never returns otherwise |
| `MaxStringLength`, `MaxPatternSteps` and, if scripts pass tables to .NET, `MaxConvertedEntries` lowered | They bound what one call can take |
| `MaxMemory` set to what one mod may use (default 256 MB) | It bounds what scripts keep, per engine |
| .NET's heap limit (`System.GC.HeapHardLimit`), if the process needs a hard bound | Dropped objects stay in the process until .NET collects them, on top of `MaxMemory` |
| One `LuaEngine` per mod | Mods in one engine share the globals and the string metatable, and can change each other's |
| No `Debug`, `Environments`, `OsProcess` or `OsEnvironment` | They reach other code's locals and environments, the process, and its environment variables |
| `Package` only if all code in the engine shares its globals | `module` sets the environment of the function that calls it |
| Files only through `LuaFolder` or `LuaMemoryFileSystem`, wrapped in `LuaFileSystems.ReadOnly` if mods only read | They refuse absolute paths, `..` out of the root, drives, device names and links that lead out |
| `LuaIoOptions.MaxBytesWritten`, and a quota on the volume, if mods may write | It limits bytes, not the number of files |
| `HandlerError` set, if objects with events are bound | Otherwise a script's error is thrown into the code that raises the event |
| Messages and tracebacks treated as the script's text, and control characters escaped before logging | It can put anything in them, and `# 1 "other.lua"` makes them name another file. A script also chooses the `ChunkName` of what it loads with `load` |
| Engine disposed when the mod is unloaded, and the functions kept from it dropped | That closes its files and takes its handlers off your events. Calling one of its functions then throws an `ObjectDisposedException`. A script that is running at that moment goes on to its end |

`collectgarbage("count")` shows the size of the whole process's managed heap. Replace that global if this matters.

## The host's own objects

The sandbox ends where the host's code begins. For each `[LuaMember]`, and each function made with `CreateFunction`:

- **Does it take a path, URL, command or type name?** Validate it there. looah doesn't.
- **Does it take a size or a count?** Limit it, and call `engine.ChargeMemory(bytes)` before allocating that much.
- **Does it return an object with more members than the script should have?** Only marked members are reachable, but they are on every
  object of the type, whoever hands it out. To hide some, use a second `[LuaBinding]` that extends nothing, and give scripts
  `engine.Binding<ThatBinding>().ToLua(value)`. `SetGlobal` with the object itself uses the class's own binding, and shows everything.
- **Does it call a script's callback, or raise an event, inside a `catch`?** Let the time limit through:
  `catch (Exception e) when (e is not LuaExitException)`, of which `LuaTimeLimitException` is one. Otherwise the script goes on.
- **Is it called from two mods?** Don't keep a `LuaTable` or another Lua value in an object that several engines share, or in a static:
  one mod would get into the other's engine.
- **Is a script's number a dictionary key?** Give such a dictionary `LuaMarshal.KeyComparer<TKey>()`, from `Looah.Interop`. .NET hashes numbers to themselves, so a
  script can choose keys that collide.

## Give files safely

```csharp
var files = new LuaMemoryFileSystem(); // or new LuaFolder(modRoot) for a folder on disk
files.AddFile("config.txt", "speed=3\n"u8);
using var engine = new LuaEngine();
engine.Open(LuaLibraries.Safe);
engine.Open(LuaLibraries.Io(files, new LuaIoOptions { MaxBytesWritten = 1 << 20 }));
LuaValue refusal = engine.Run("""
    local f = assert(io.open("config.txt"))
    local speed = f:read("*l")
    f:close()
    local log = assert(io.open("log.txt", "w"))
    log:write("loaded ", speed, "\n")
    log:close()
    return select(2, io.open("../secret.txt"))
    """);
Console.WriteLine(refusal); // ../secret.txt: path not allowed
Console.Write(Encoding.UTF8.GetString(files.GetFile("log.txt")!)); // loaded speed=3
```

For a folder on disk, use `new LuaFolder(modRoot)` in place of the memory file system. Don't point it at a directory that another untrusted
program can write to.

## After a script was stopped

The engine stays usable after a time limit or budget stop, "stack overflow" and "not enough memory". But the script may have stopped between two changes to its
own state, so the usual answer is to drop the engine and tell the user which mod it was. If the engine is kept, the memory is only free once
nothing in it leads to the data: set the globals that hold it to nil, with `engine.SetGlobal("name", LuaValue.Nil)`.

## More depth

- Limits, budgets and memory: https://github.com/scmccart/looah/blob/main/docs/guide/untrusted-scripts.md
- The standard library's parts and the path rules: https://github.com/scmccart/looah/blob/main/docs/guide/standard-library.md
