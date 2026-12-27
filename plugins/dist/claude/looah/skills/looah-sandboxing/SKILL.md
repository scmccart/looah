---
name: looah-sandboxing
description: 'Invoke when a .NET host runs Lua it doesn''t trust with looah: mods, plugins, user or player scripts, downloaded or generated code. Covers which libraries to open, instruction budgets that pcall can''t catch, MaxMemory and the other limits, file access through LuaFolder or a memory file system, one engine per mod, and what bound .NET objects give away. Also when reviewing such a host for sandbox escapes or denial of service, or when a script hangs, stalls the garbage collector or eats memory. Skip for embedding looah with scripts you wrote yourself (looah-embedding) and for writing Lua (looah-scripting).'
---

# Running untrusted Lua with looah

looah is built so that a script can neither crash the process nor reach anything the host didn't give it. Memory, call depth, string length
and pattern matching are limited by default. **Running time is not**, and what the host's own objects allow is up to the host.

## The setup

Start from this, and add only what the mods need:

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

Every part of it matters:

- **`LuaLibraries.Safe` and nothing else.** A new engine has no libraries. The safe ones reach no files, process or clock.
- **`SetHook` before each call.** The count goes on from one call to the next. Set once, it stops harmless scripts too, sooner or later.
- **`LuaExitException`, not a Lua error.** A script can catch a Lua error with `pcall` and go on for ever. This one passes every `pcall` and
  also `TryCall`, so it needs the `catch`.
- **`AllowCollect = false`.** `collectgarbage()` is a safe function that otherwise makes .NET do a full, blocking collection each time.

## Checklist for a host or a review

| Check | Why |
| --- | --- |
| A budget hook that throws `LuaExitException`, set again before **every** entry into Lua: `Call`, `TryCall`, `Invoke`, `Resume`, `Tick` | `while true do end` never returns otherwise |
| `MaxStringLength` and `MaxPatternSteps` well below their defaults (256 MB, 100 million) | One library call is one instruction, however long it takes. No hook can interrupt it |
| `MaxMemory` set to what one mod may use (default 256 MB) | It bounds what scripts keep, per engine |
| .NET's heap limit (`System.GC.HeapHardLimit`), if the process needs a hard bound | Dropped objects stay in the process until .NET collects them, on top of `MaxMemory` |
| One `LuaEngine` per mod | Mods in one engine share the globals and the string metatable, and can change each other's |
| No `Debug`, `Environments`, `OsProcess` or `OsEnvironment` | They reach other code's locals and environments, the process, and its environment variables |
| `Package` only if all code in the engine shares its globals | `module` sets the environment of the function that calls it |
| Files only through `LuaFolder` or `LuaMemoryFileSystem`, wrapped in `LuaFileSystems.ReadOnly` if mods only read | They refuse absolute paths, `..`, drives, device names and links that lead out |
| `LuaIoOptions.MaxBytesWritten`, and a quota on the volume, if mods may write | It limits bytes, not the number of files |
| `HandlerError` set, if objects with events are bound | Otherwise a script's error is thrown into the code that raises the event |
| Messages and tracebacks treated as the script's text | It can put anything in them, and `# 1 "other.lua"` makes them name another file. `LuaFunction.ChunkName` can't be faked |
| Engine disposed when the mod is unloaded | That closes its files and takes its handlers off your events |

`collectgarbage("count")` shows the size of the whole process's managed heap. Replace that global if this matters.

## The host's own objects

The sandbox ends where the host's code begins. For each `[LuaMember]`, and each function made with `CreateFunction`:

- **Does it take a path, URL, command or type name?** Validate it there. looah doesn't.
- **Does it take a size or a count?** Limit it, and call `engine.ChargeMemory(bytes)` before allocating that much.
- **Does it return an object with more members than the script should have?** Only marked members are reachable, but they are on every
  object of the type, whoever hands it out. To hide some, use a second `[LuaBinding]` that extends nothing.
- **Is it called from two mods?** Don't keep a `LuaTable` or another Lua value in an object that several engines share, or in a static:
  one mod would get into the other's engine.
- **Is a script's number a dictionary key?** Give such a dictionary `LuaMarshal.KeyComparer<TKey>()`. .NET hashes numbers to themselves, so a
  script can choose keys that collide.

## Give files safely

```csharp
var files = new LuaMemoryFileSystem(); // or new LuaFolder(modRoot) for a folder on disk
files.AddFile("config.txt", "speed=3\n"u8);
using var engine = new LuaEngine();
engine.Open(LuaLibraries.Safe);
engine.Open(LuaLibraries.Io(files, new LuaIoOptions { MaxBytesWritten = 1 << 20 }));
var chunk = (LuaLoadResult.Loaded)engine.Load("""
    local f = assert(io.open("config.txt"))
    local speed = f:read("*l")
    f:close()
    local log = assert(io.open("log.txt", "w"))
    log:write("loaded ", speed, "\n")
    log:close()
    return select(2, io.open("../secret.txt"))
    """, "=sample");
Console.WriteLine(engine.Call(chunk.Function));            // ../secret.txt: path not allowed
Console.Write(Encoding.UTF8.GetString(files.GetFile("log.txt")!)); // loaded speed=3
```

For a folder on disk, use `new LuaFolder(modRoot)` in place of the memory file system. Don't point it at a directory that another untrusted
program can write to.

## After a script was stopped

The engine stays usable after a budget stop, "stack overflow" and "not enough memory". But the script may have stopped between two changes to its
own state, so the usual answer is to drop the engine and tell the user which mod it was. If the engine is kept, the memory is only free once
nothing in it leads to the data: set the globals that hold it to `LuaValue.Nil`.

## More depth

- Limits, budgets and memory: https://github.com/scmccart/looah/blob/main/docs/guide/untrusted-scripts.md
- The standard library's parts and the path rules: https://github.com/scmccart/looah/blob/main/docs/guide/standard-library.md
