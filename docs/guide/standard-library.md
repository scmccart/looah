# The standard library

## Open the standard library

All of Lua 5.1's standard library is here, but for what needs native code or precompiled chunks, and `debug.debug`. It
comes in parts, so a host opens only what its scripts should have.

`LuaLibraries.Safe` is every library that reaches nothing outside the engine:

- **`LuaLibraries.Base`:** the basic functions of §5.1, such as `print`, `pcall`, `pairs` and `tostring`, without
  `loadfile` and `dofile`.
- **`LuaLibraries.Coroutine`:** the `coroutine` table.
- **`LuaLibraries.String`:** the `string` table, and the string metatable that makes `s:upper()` work.
- **`LuaLibraries.Table`:** the `table` table, with 5.1's `foreach`, `foreachi`, `getn` and `setn`.
- **`LuaLibraries.Math`:** the `math` table, whose `random` draws from the engine's own [generator](#random-numbers).
- **`LuaLibraries.Bit`:** LuaJIT's `bit` table, operations on signed 32-bit integers.

The rest are opened one by one:

| Library | What scripts get | See |
| --- | --- | --- |
| `Environments` | `getfenv`, `setfenv` | [Environments](#environments) |
| `Io` | `io` and file handles | [io](#io) |
| `OsTime`, `OsFiles`, `OsEnvironment`, `OsProcess` | `os`, in four parts | [os](#os) |
| `Package` | `require`, `module`, `package` | [Modules](modules.md) |
| `FileLoading` | `loadfile`, `dofile` | [Modules](modules.md) |
| `Debug` | `debug` | [Debugging and hooks](debugging.md) |

Open `Package` last, because `package.loaded` lists the libraries already open.

`print` writes to the host's `ILuaOutput`, and without one its text is discarded.

```csharp
var log = new MemoryStream(); // or Console.OpenStandardOutput()
var engine = new LuaEngine(new LuaEngineOptions { Output = new LuaStreamOutput(log) });
engine.Open(LuaLibraries.Safe);
var chunk = (LuaLoadResult.Loaded)engine.Load("print('hello', 6 * 7, nil)", "=sample");
engine.Call(chunk.Function);
Console.Write(Encoding.UTF8.GetString(log.ToArray())); // hello	42	nil
```

A game usually implements `ILuaOutput` itself, to send each line to its log: `Write` gets one line of bytes, newline
included. A host's own library derives from `LuaLibrary` and is opened the same way.

### Environments

`getfenv` and `setfenv` are a separate library, `LuaLibraries.Environments`, outside the safe set. They reach the
environment of any Lua function a script can get hold of, and of the functions that called it. Open them when
everything shares the globals, not when the host loads code with an environment of its own that scripts must not see.

`setfenv(0, t)` sets the environment of the running thread, as in Lua 5.1: the default for what scripts load on it
later (`load`, `loadstring`, `loadfile`, `dofile`, `require`), which coroutines it then creates start with. It doesn't
touch the host: `engine.Globals` stays the same table, and `engine.Load` uses it unless given another, also from a
function called on that thread. The main thread keeps its environment between calls, so one script's `setfenv(0, t)`
applies to what the next script loads. A host reads or sets it with `LuaThread.Environment`, and a host function that
loads code for a script can pass `c.ThreadEnvironment` to `Load`.

### Garbage collection

`collectgarbage()` runs a full, blocking .NET collection, which a script can ask for in a loop.
`LuaEngineOptions.AllowCollect = false` makes it do nothing. `collectgarbage("count")` gives the size of the whole process's
managed heap, not the engine's: for that, a host calls `engine.MeasureMemory()`.

## Give scripts files, a clock or the process

`io` and `os` reach outside the engine, so they are not in `LuaLibraries.Safe`. Each is opened over a port: an
interface the host implements or picks a ready-made adapter for. The script reaches what the port allows and nothing
else.

| Library | Port | Ready-made |
| --- | --- | --- |
| `LuaLibraries.Io(files, options)`: `io` and file handles | `ILuaFileSystem` | `LuaFolder`, `LuaMemoryFileSystem`, `LuaFileSystems.ReadOnly` |
| `LuaLibraries.OsTime(clock)`: `os.time`, `date`, `clock`, `difftime`, `setlocale` | `TimeProvider` | `TimeProvider.System`, or the game's clock |
| `LuaLibraries.OsFiles(files)`: `os.remove`, `rename`, `tmpname` | `ILuaFileSystem` | as for `io` |
| `LuaLibraries.OsEnvironment(environment)`: `os.getenv` | `ILuaEnvironment` | `LuaSystemEnvironment` |
| `LuaLibraries.OsProcess(process)`: `os.execute`, `os.exit` | `ILuaProcess` | `LuaSystemProcess` |

The `os` pieces open separately, so a host can give scripts the date without the process. `os.clock` and `os.time` let
a script measure time, which matters for timing side channels in multiplayer: that is why even the clock is a choice.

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

### Paths

Every path a script passes is checked by `LuaPath.TryNormalize` before a port sees it, the same on every platform. The
port gets a relative path with `/` separators and no `.`, `..` or empty segments. Refused, with `nil`,
`"<path>: path not allowed"` and 13:

- absolute paths, and anything starting with `/` or `\`: UNC, `\\?\` and `\\.\` paths;
- any `:`, which covers drives and alternate data streams;
- `..` that would leave the root (`a/../b` is fine);
- a Windows device name as a segment (`CON`, `nul.txt`, `COM1`, `CONIN$` and the rest, in any case);
- a segment ending in a dot or a space, `< > " | ? *`, control bytes and invalid UTF-8;
- a path longer than `LuaPath.MaxLength` (32,767 bytes).

`LuaFolder(root)` maps the path under `root`. It then resolves it as the operating system will, one component at a
time, following symbolic links and junctions. If the result leaves the root, the call is refused the same way. Links
that stay inside work, so a host can link an asset folder into a mod's root. `os.remove` and `os.rename` act on a link
itself, but its target must be inside too. Hard links, bind mounts and mount points are not links, and are the host's
to keep out of the root. On a case-insensitive file system, two different names can be the same file. That is harmless
for confinement, but it can surprise a mod.

The check and the open are separate calls. A program other than the script could swap a component for a link
between them. Scripts can't create links, so this matters only if something else writes into the folder. Don't
point a `LuaFolder` at a directory another untrusted program can write to.

`MaxBytesWritten` bounds the bytes a script writes, but not how many files it creates. With write access to a
`LuaFolder`, a script can create files with `io.open(name, "w")` and `os.tmpname()` until the disk runs out of entries,
and they outlive the engine. Give a mod a folder on a volume with a quota, clear it between sessions, or pass
`LuaFileSystems.ReadOnly(...)` when the mod only needs to read. `LuaMemoryFileSystem` charges every file and directory
against its capacity, so it has no such gap.

`LuaMemoryFileSystem` holds files as byte arrays, up to its capacity (64 MiB by default), past which writes fail with
"No space left on device". Each file and directory also takes `LuaMemoryFileSystem.EntrySize(path)` from it (256 bytes
plus two per character of its path), so a script can't fill the host's memory with empty files or long names either. It suits tests and hosts that serve files from an archive. `LuaFileSystems.ReadOnly(inner)`
refuses every write, removal and rename with "Read-only file system".

### io

`LuaIoOptions` sets the rest:

- **`Input`:** the stream behind `io.stdin`. By default there is none, and reading it gives end of file.
- **`ErrorOutput`:** an `ILuaOutput` for `io.stderr`. By default its text is discarded.
- **`MaxOpenFiles`:** 64 by default. Past it, `io.open` gives "Too many open files".
- **`MaxBytesWritten`:** how far an engine's writes may reach, in total, holes left by `seek` included. Unlimited by
  default. Past it, `write` gives "No space left on device".

`io.stdout` and `io.write` go to the engine's `Output`, as `print` does. Files are bytes, with no line-ending translation
on any platform. Failures are `nil, message, code`, with glibc's texts and error numbers on every platform.

A file a script drops without closing it, such as one an unfinished `io.lines` loop held, is closed by its
[finalizer](finalizers.md), or when the engine is disposed. At the open-file limit, a function that opens a file first has
.NET collect, unless `AllowCollect` is false. Dispose the engine when the script is done. That flushes and closes all of them
and drops any stream failure (a full disk, a file too large), as 5.1 drops `fclose`'s result when it collects a file, so a
script can't make the host's `Dispose` throw. After `Dispose`, `io.open` gives "Bad file descriptor".

### os

- **`os.time` and `os.date`** read the `TimeProvider`'s UTC time and its `LocalTimeZone`, so a host decides both the
  clock and the zone. `os.date` follows C's `strftime` in the C locale. `%Z` comes from the zone's .NET names, which
  can differ from the C library's abbreviation (Lord Howe Island's, for one) and depend on the UI culture. A host that
  needs exact abbreviations gives its `TimeProvider` a custom `TimeZoneInfo` whose standard and daylight names are them.
- **`os.clock`** is the time since the library was opened, by the same clock.
- **`os.setlocale`** accepts only `"C"`, `"POSIX"` and `""`, and reports the C locale. looah has no other.
- **`os.tmpname`** creates an empty file through the file port and returns its relative path.
- **`os.getenv`** asks the `ILuaEnvironment`. A host that wants to show some variables but not others wraps
  `LuaSystemEnvironment` and returns `null` for the rest.
- **`os.execute`** runs a command through `ILuaProcess.Execute` and returns C's wait status, the exit code times 256,
  as PUC-Rio does on Linux.
- **`os.exit`** calls `ILuaProcess.Exit`. `LuaSystemProcess` ends the process. A host's own implementation can return
  instead: the script then unwinds with a `LuaExitException`, which no `pcall` or coroutine catches. The host catches it
  and reads `Code`.

```csharp
using var engine = new LuaEngine();
engine.Open(LuaLibraries.OsTime(TimeProvider.System)); // or a clock that pauses with the game
var chunk = (LuaLoadResult.Loaded)engine.Load("return os.date('!%Y-%m-%d %H:%M', 86400 + 90)", "=sample");
Console.WriteLine(engine.Call(chunk.Function)); // 1970-01-02 00:01
```

`LuaEngine.Own(resource)` ties a resource's lifetime to the engine's: `Dispose` disposes what the engine owns, in
reverse order. The io library uses it for its files, and a host's own library can do the same.

## Random numbers

Each engine has its own generator, `engine.Random`, which `math.random` and `math.randomseed` use. Nothing is shared
between engines, so one engine's draws never move another's. The sequence is LuaJIT 2.1's: the same seed gives the
same `math.random()` values as `math.randomseed(seed)` there, and the same `math.random(m, n)` values for integer
bounds within 32 bits (other bounds are truncated to integers, as Lua 5.1 does), and an engine starts as if seeded with `LuaEngineOptions.RandomSeed`
(0 by default, which is also LuaJIT's unseeded state). It is not PUC-Rio's, which uses the C library's `rand()`.

A game that replays or runs in lockstep seeds the engine and saves the generator with its own state:

```csharp
var engine = new LuaEngine(new LuaEngineOptions { RandomSeed = 42 });
engine.Open(LuaLibraries.Safe);
var roll = (LuaLoadResult.Loaded)engine.Load("return math.random(6)", "=roll");
Span<byte> saved = stackalloc byte[LuaRandom.StateSize];
engine.Random.SaveState(saved);         // 32 bytes, the same layout on every platform
double first = engine.Call(roll.Function).AsNumber();
engine.Random.RestoreState(saved);      // the next draws repeat
double again = engine.Call(roll.Function).AsNumber();
Console.WriteLine(first == again);      // True
double r = engine.Random.NextDouble();  // the host can draw from the same stream
```

`RestoreState` throws `ArgumentException` for a state of the wrong length or one no generator can be in.
`math.random` and the arithmetic functions other than `sin`, `cos`, `tan`, their inverses, the hyperbolic functions,
`exp`, `log`, `log10`, `pow` and the `^` operator give the same bits on every platform; those come from the platform's
C library and can differ in the last bit between Windows, Linux and macOS (D-072).
