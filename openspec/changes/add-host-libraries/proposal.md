# Proposal

## Why

Mods save settings, read data files and ask the time; tools built on looah run scripts that write reports. Lua's `io` and `os` libraries are how scripts do that, and they are also the widest sandbox escape a Lua state has. This change brings both, but only as the host grants them, one port at a time, with file access confined to a root the host chose and no way for a script to end the process unless the host says so.

This is the third of the six M2 changes.

## What Changes

- Ports for what only the host can provide (host-ports R3, R4): a file system (`ILuaFileSystem`), the clock (.NET's `TimeProvider`), environment variables (`ILuaEnvironment`) and the process (`ILuaProcess`), plus the input and error streams of `io.stdin` and `io.stderr`.
- A path policy, a pure function every file adapter calls, that confines paths to the port's root and refuses `..` escapes, absolute and drive paths, UNC and device paths, reserved device names, alternate data streams and links that lead outside (host-ports R6).
- Default adapters in `src/Looah.StdLib/Host/`: a folder on disk, the system environment and the system process. Outside `Host/`, adapters that touch nothing: an in-memory file system and a read-only wrapper.
- The `io` library of §5.7 on the file port: `close`, `flush`, `input`, `lines`, `open`, `output`, `read`, `tmpfile`, `type`, `write`, the file methods, and `stdin`, `stdout` and `stderr`. `io.stdout` writes to the engine's output, the same port as `print`.
- The `os` library of §5.8, in pieces a host opens separately: the clock functions (`clock`, `date`, `difftime`, `time`) and `setlocale`; the file functions (`remove`, `rename`, `tmpname`); `getenv`; and `execute` and `exit`.
- Expected failures as Lua's `nil, message, code` (host-ports R7), with POSIX error numbers and C library texts.
- Path-escape and resource tests (the enforcement.md row for host-ports R6).

**Out of scope:**
- `io.popen`: absent in every configuration. Running a shell command with a pipe is `os.execute`'s risk and more; a host that needs it writes its own function.
- `loadfile` and `dofile`, which use the file port: `add-debug-and-package-libraries`.
- LuaJIT's `io.read("*L")`, formats without `*`, and `os.exit(true|false [, close])`: `add-luajit-extensions`.
- Closing a file when the script drops it unclosed. That needs `__gc` on userdata, which waits for D-031's host-pumped queue in M3; until then handles are closed by the script, by the host, or when the engine is disposed (design D6).
- Locales other than `C`.

## Capabilities

### New Capabilities
- `file-access`: the file port, the path policy and its adapters, as hosts and scripts see them.
- `io-library`: the `io` functions and file handles.
- `os-library`: the `os` functions and the ports each piece needs.

### Modified Capabilities
- `library-opt-in`: adds that libraries which reach outside the engine are opened only with their ports, and that the process functions are opened apart from the others.

## Impact

- Milestone: M2. Depends on `add-string-library` (`io.read("*n")` shares number scanning, `os.date` the format buffer) and `add-table-and-math-libraries` (landing order; `os.date("*t")` results are printed through `table` in the recorded scripts).
- Code: `src/Looah.StdLib` (`IoLibrary`, `OsLibrary`, `LuaPath`, the ports, `LuaMemoryFileSystem`), `src/Looah.StdLib/Host/` (`LuaFolder`, `SystemEnvironment`, `SystemProcess`), `src/Looah.Runtime` (`LuaExitException` and engine disposal, design D7 and D6), tests, `tests/conformance/io/**` and `os/**`.
- Public API: `LuaLibraries.Io(…)`, `OsTime(…)`, `OsFiles(…)`, `OsEnvironment(…)` and `OsProcess(…)`; the port interfaces and `LuaIoResult`; `LuaIoOptions`; `LuaExitException`; `LuaEngine : IDisposable` and `LuaEngine.Own(IDisposable)`.
- Banned-API list: unchanged. The disk, process and environment adapters are the first code in `Host/` besides `StreamOutput`.
- The reachability test gains cases with each of these libraries open, to prove what each grants and nothing more.
