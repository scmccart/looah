# Design

## Context

host-ports.md already describes the shape: a new engine reaches nothing, each library that reaches outside takes its port as an argument, default adapters live in `src/Looah.StdLib/Host/` and decide nothing, and file ports confine paths by resolving them first (R1–R7). Only `ILuaOutput` and its `StreamOutput` adapter exist so far (add-base-library D4). `BannedSymbols.txt` bans `File`, `Directory`, `FileStream`, `Console`, `Process`, `Environment.GetEnvironmentVariable`, `Environment.Exit`, the clock properties and `Stopwatch` everywhere but `Host/`. Userdata exists (`LuaUserdata` with its own metatable), but nothing runs `__gc` (D-031, M3).

Layers: StdLib for the libraries, ports, policy and pure adapters; `StdLib/Host/` for the three adapters that touch the system; Runtime for two additions (D6, D7). Rules: host-ports R1–R9; engine R4, R8 and R9; testing R7, R11 and R12; types-and-errors on failures. Builds on D-028 (the host drives time), D-061 (host exceptions become Lua errors) and D-066 (opt-in reasoning).

Tiers: none touched. Interop: the ports are ordinary .NET interfaces a host implements by hand; M3's generators don't need them.

## Goals / Non-Goals

**Goals:**
- A host can read off its setup code exactly what a script may touch.
- No path a script can write reaches outside the root, on Windows, Linux or macOS, whatever the file system holds.
- A script's behaviour with files is the same on every platform: same accepted paths, same line endings, same messages.

**Non-Goals:**
- Performance of file IO beyond not allocating per byte. Scripts in games do little IO, and the disk dominates.

## Decisions

### D1. The ports
```csharp
public interface ILuaFileSystem
{
    LuaIoResult Open(string path, LuaFileMode mode, out Stream? stream);
    LuaIoResult Remove(string path);
    LuaIoResult Rename(string from, string to);
    LuaIoResult CreateTemporary(out string path);
}
public interface ILuaEnvironment { string? Get(string name); }
public interface ILuaProcess { int Execute(string? command); void Exit(int code); }
```
The clock is .NET's `TimeProvider`, as host-ports R2 already says, so a fake one (`FakeTimeProvider`) drives tests (testing R7). `LuaIoResult` is a struct: success, or a message and a POSIX error number. Every path a port receives has already passed the policy (D2), as a relative path with `/` separators.
- **Why `Stream`:** it is the .NET primitive for bytes in and out (R4), and every host already has one for archives, memory and disk.
- **Alternative:** one port for all of `io` and `os`. Too coarse: a host that grants the clock would also have to think about files.

### D2. The path policy is a pure function, `LuaPath.TryNormalize`
The policy takes a Lua string and either returns a normalised relative path or refuses with "path not allowed" and `EACCES` (13). It refuses:
- an empty path, invalid UTF-8, or a NUL or control byte (1–31);
- an absolute path: a leading `/` or `\`, which also covers UNC (`\\server\share`), `\\?\` and `\\.\`;
- any `:`, which covers drive letters (`C:x`, `C:\x`) and alternate data streams (`a.txt:secret`);
- a segment that is a Windows device name (`CON`, `PRN`, `AUX`, `NUL`, `COM0`–`COM9`, `LPT0`–`LPT9`, and the superscript-digit forms), with or without an extension, in any case;
- a segment ending in `.` or a space, which Windows silently strips;
- the characters `< > " | ? *`;
- `..` that would leave the root after `.` and empty segments are removed. `a/../b` is allowed and becomes `b`.

The rules are the same on every platform, so a mod that works on Linux works on Windows. Both `/` and `\` separate segments.
- **Links:** the policy is lexical; the disk adapter (D3) also resolves links, and calls `LuaPath.IsWithin(realRoot, realPath)` on the result. Scripts have no way to create links, so a link inside the root was put there by the host or another program.
- **Alternatives:** the platform's own rules (`Path.GetFullPath` and a prefix check). That accepts different paths on each platform and is the classic source of escapes (`C:`, trailing dots, 8.3 names); and it decides policy inside the adapter (R5).

### D3. Adapters
- **`LuaFolder(root)`** in `Host/`: maps a policy-approved path under `root` and resolves it one component at a time from the root's real path, following each link or junction it meets and applying `..` after a link physically (as built, D-073: `ResolveLinkTarget` resolves only an existing last component). It refuses with "path not allowed" and `EACCES` when the result leaves the root, then opens the file. `IOException` and its subclasses become `ENOENT`, `EACCES`, `EEXIST`, `EISDIR`, `ENOTDIR`, `ENOSPC`, `ELOOP`, `ENAMETOOLONG` or `EIO`, with glibc's `strerror` texts ("No such file or directory"); a stream's `IOException` whose `HResult` is a POSIX number keeps it. `CreateTemporary` makes a uniquely named empty file under `root/.tmp/`.
- **`LuaMemoryFileSystem`** (outside `Host/`, since it touches nothing): a dictionary of byte arrays with the same results, for tests and for hosts that serve files from an archive.
- **`LuaFileSystems.ReadOnly(inner)`**: refuses write modes, `Remove`, `Rename` and `CreateTemporary` with `EROFS` (30) "Read-only file system".
- **`SystemEnvironment`** and **`SystemProcess`** in `Host/`: one-line translations to `Environment.GetEnvironmentVariable`, `Process` through the platform shell, and `Environment.Exit`. A host that wants an allow-list wraps them; the adapter decides nothing (R5).

### D4. The `io` library
- **Opening:** `LuaLibraries.Io(ILuaFileSystem files, LuaIoOptions? options)`. Options: `Input` (a `Stream` for `io.stdin`, default none), `ErrorOutput` (an `ILuaOutput` for `io.stderr`, default discard), `MaxOpenFiles` (default 64), `MaxBytesWritten` (per engine, default unlimited).
- **Standard files:** `io.stdout` writes to `LuaEngineOptions.Output`, so `print` and `io.write` interleave as on a console. `io.stdin` without an input reads as an empty file. Closing a standard file returns nil and "cannot close standard file", as in 5.1.
- **Handles** are userdata with one shared metatable per engine (`__index` with the methods, `__tostring` giving `file (0x…)` with the engine's id or `file (closed)`). `io.type` answers `file`, `closed file` or nil.
- **Modes** `r w a r+ w+ a+` with an optional `b`, read as glibc's `fopen` reads them (as built, D-073): 5.1.5 doesn't check the mode, so an unknown one is `nil, "Invalid argument", 22`, `x` is an exclusive create, and `a+` reads from the start. Text and binary are the same: no line-ending translation on any platform. On Windows this differs from PUC-Rio's C library, and it's what makes files written on one platform read the same on another.
- **Reading:** `*l`, `*a`, `*n` and a byte count, with 5.1's results at end of file (`*a` gives `""`, the others nil). `*n` reads the longest prefix that C's `fscanf("%lf")` would and converts it with the front end's number parser (D-049).
- **Writing:** strings and numbers (as `%.14g`). `io.write` and `file:write` return true, as 5.1 does (checked); returning the file is a `LUAJIT_ENABLE_LUA52COMPAT` feature. Each write counts against `MaxBytesWritten`; past it the write fails with `ENOSPC` "No space left on device", so a script can't fill the host's disk.
- **`io.lines(name)`** closes the file at the end; `io.lines()` reads the default input. `file:seek`, `file:setvbuf` (accepted; buffering is the stream's) and `file:flush`.
- **`io.tmpfile`** is `CreateTemporary` plus `Open("w+")`, removed when closed or when the engine is disposed.
- **`io.popen`** is absent.

### D5. The `os` library in pieces
Each piece adds its functions to one `os` table, created by the first piece opened:

| Opened with | Functions | Port |
| --- | --- | --- |
| `LuaLibraries.OsTime(TimeProvider clock)` | `clock`, `date`, `difftime`, `time`, `setlocale` | the clock |
| `LuaLibraries.OsFiles(ILuaFileSystem files)` | `remove`, `rename`, `tmpname` | files |
| `LuaLibraries.OsEnvironment(ILuaEnvironment environment)` | `getenv` | environment |
| `LuaLibraries.OsProcess(ILuaProcess process)` | `execute`, `exit` | process |

- **`os.time()`** is the clock's UTC now in whole seconds since 1970. **`os.time(t)`** normalises fields as C's `mktime` does (month 13 is next January, day 0 the last of the month before) in the clock's `LocalTimeZone`, honouring `isdst` as glibc does at transitions; recorded from PUC-Rio under fixed `TZ` values.
- **`os.date(format, t)`** formats C-locale `strftime` conversions, `*t` and `!` for UTC. Conversions glibc accepts but C89 doesn't (`%Ez`, checked to print itself) print as glibc does.
- **`os.clock()`** is the seconds elapsed on the clock since the piece was opened, from `GetTimestamp`. PUC-Rio gives the process's CPU time; that leaks the host's work and doesn't pause with a game's clock. A divergence, recorded in the conformance scripts' headers.
- **`os.setlocale`** accepts only `"C"`, `"POSIX"`, `""` (meaning `"C"`) and a query, and returns nil for anything else, as a C library with no other locales does.
- **`os.getenv`** returns the port's answer or nil.
- **`os.execute(cmd)`** returns C's wait status for the port's exit code (the code × 256, as on Linux; −1 stays −1, as built); `os.execute()` returns the port's answer for "is there a shell".

### D6. Handles that are never closed
Until M3 brings `__gc` (D-031), the io library keeps each engine's open handles in a list owned by the engine. `LuaEngine` becomes `IDisposable`; `LuaEngine.Own(IDisposable)` lets a library register something the engine disposes, and the io library registers its handle list, which flushes and closes every open file. A script that opens more than `MaxOpenFiles` files gets nil, "Too many open files" and `EMFILE` (24).
- **Alternatives:** a finalizer on each handle (runs on the finalizer thread, against engine R8, at an unknown time); an io-specific `CloseAll(engine)` (every library with resources would grow its own).

### D7. `os.exit`
`os.exit(code)` calls `ILuaProcess.Exit(code)`. The system adapter ends the process, which the host chose by passing it. A host that only wants the script to stop passes a process whose `Exit` returns; the library then throws `LuaExitException(code)`, a new runtime exception that protected calls don't catch, so it unwinds to the host's `Run` or `Call` like an out-of-memory fault (D-061).
- **Alternative:** a Lua error with a special value. `pcall` would catch it, so a script could ignore its own exit.

### D8. Failures
- **`nil, message, code`** (R7) for everything a file system can refuse: missing files, permissions, the path policy, quotas, too many open files. The message starts with the path as the script wrote it (`x.txt: No such file or directory`), as 5.1 does.
- **Lua errors** for misuse: bad arguments, an invalid read format or `seek` option, "attempt to use a closed file". As built (D-073), reading a file opened only for writing, or the reverse, is `nil, "Bad file descriptor", 9`, as 5.1.5 returns it, and so is opening a file after the engine is disposed.
- **Host misuse:** a null port, or options out of range, throw `ArgumentNullException` or `ArgumentOutOfRangeException` when the library is created.
- **Adapter failures that aren't IO** (a bug in a host's port) become Lua errors under D-061, with the exception as the inner error.

### D9. NativeAOT, trimming and allocation
No reflection; `Process` and file APIs are trim-safe. Reading a line allocates its result string and nothing per byte: handles read through a per-handle 4 KB buffer. File IO is not a hot path in the engine R5 sense, so there is no zero-allocation test, but `print`-style `io.write` of a short string is checked to allocate nothing beyond the stream's own work.

## Risks / Trade-offs

- [A link created after the check (a race with another process)] → Only an outside program can create one, since scripts can't; the window is between resolving and opening. Documented in `docs/embedding.md`; open question 2.
- [A case-insensitive file system makes two allowed paths the same file] → Harmless for confinement; it can surprise a mod that relies on case. Documented.
- [`os.date` and `os.time` around time-zone transitions differ from glibc] → Recorded scripts cover a spring-forward and a fall-back hour in two zones; `TimeZoneInfo` rules are checked against them.
- [Hosts misread "the clock functions" as harmless] → `os.clock` and `os.time` let a script measure time, which matters for timing side channels in multiplayer. That is why the piece needs a clock port the host passes, and is not in `Safe`.

## Open Questions

1. **Should `LuaFolder` follow links inside the root at all?** Refusing every link is simpler and closes the race in open question 2, but breaks hosts that link asset folders. Decide with a host's use case; the default proposed here allows links that stay inside. **Answered (D-073):** links that stay inside are followed.
2. **Can the race be closed portably?** .NET has no `openat` with `O_NOFOLLOW`. On Linux and macOS a P/Invoke could open each component without following links; on Windows, `FILE_FLAG_OPEN_REPARSE_POINT`. Spike the cost before deciding whether `LuaFolder` should use them. **Answered (D-073):** not now. Linux's `openat2` with `RESOLVE_BENEATH` would close it in one call; the managed walk costs about 0.85 µs per component, and the race needs another writer in the folder.
3. **What should `io.stdin` be for a game host?** Most have no console. An empty stream is the safe default; a host with a debug console can pass its own.
