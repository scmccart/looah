# Host ports

Scripts reach the outside world only through ports the host supplies. Governs `Looah.StdLib` and the parts of `Looah.Runtime` that load modules, print or tell the time. Code review enforces the **Rules** section; reviewers cite rules by number (`host-ports R1`).

## Why

Mods are untrusted, and hosts differ: a game's files may live in an archive, its console may be an in-game log, and its clock may pause. Ports let a host decide each of these, make the sandbox something you can read from the setup code, and let the library run in tests without a disk or a clock.

## The idea

The host composes a state out of explicit choices. A new state has no libraries at all; a library that can reach outside the script needs its port to be opened.

```csharp
using var engine = new LuaEngine(new LuaEngineOptions { Output = gameLog });
engine.Open(LuaLibraries.Safe);                          // base, coroutine, string, table and math
engine.Open(LuaLibraries.Io(new LuaFolder(modRoot)));    // explicit opt-in, with its port
engine.Open(LuaLibraries.OsTime(gameClock));             // os.time, os.date and os.clock on the game's TimeProvider
```

| Capability | Port | Used by | Without a port |
| --- | --- | --- | --- |
| Text output | `ILuaOutput` | `print`, `io.write`, `io.stdout` | discarded |
| Files | `ILuaFileSystem` | `io`, `os.remove`, `os.rename`, `os.tmpname`; later `loadfile`, `dofile` | the functions don't exist |
| Clock | `TimeProvider` | `os.time`, `os.date`, `os.clock`, `os.difftime` | the functions don't exist |
| Environment | `ILuaEnvironment` | `os.getenv` | the function doesn't exist |
| Process | `ILuaProcess` | `os.execute`, `os.exit` | the functions don't exist |
| Module source | `require` | only modules compiled at build time are found |

## Rules

- **R1. A new state MUST give scripts no way out.** `io`, `os`, `debug`, loading bytecode, and anything else that reaches files, processes, the environment or the engine's internals exists only after the host opens it. A convenience "open everything safe" never includes them.
- **R2. Library code MUST reach the outside only through a port.** No direct `File`, `Console`, `Environment`, `Process` or `DateTime` calls. Time comes from a `TimeProvider` that the host passes. The engine's own time limit, off by default, uses `LuaEngineOptions.Clock`, which no script can read.
- **R3. Ports exist only for what the host provides.** There is no interface over tables, the compiler or the interpreter for the sake of mocking.
- **R4. A port MUST speak .NET primitives and looah types**, and be small enough to implement in a few lines. It never exposes engine internals.
- **R5. Default adapters live in `src/Looah.StdLib/Host/`, the only folder that may call the banned APIs.** An adapter translates and decides nothing: path policy, for example, is a function it calls.
- **R6. A file port MUST confine paths to its root by resolving them first.** `..`, absolute paths, links and platform oddities (`C:`, `\\?\`, device names) are test cases, not afterthoughts.
- **R7. Expected IO failures MUST become Lua's `nil, message, code`**, as the 5.1 manual describes, not .NET exceptions.
- **R8. Random numbers MUST be per engine and seedable by the host**, so one mod can't disturb another's sequence and replays work.
- **R9. `Looah.StdLib` MUST use only the public API of `Looah.Runtime`**, with no `InternalsVisibleTo` from the runtime. If a library function can't be written that way, neither can a host's own library: extend the public API through a design. The library MAY expose its own internals to its own test project (`Looah.StdLib.Tests`) and nothing else, for test hooks such as `sort`'s probe; that reaches no runtime internals (D-072).
- **R10. Module lookup order is fixed:** host overrides, then build-time compiled modules, then the host's loaders (D-036).

## Anti-patterns

- **An `AllowUnsafe = true` option that turns on `io`, `os` and `debug` together.** Instead: the host opens each one.
- **An `ILuaTable` interface so tests can mock a table.** Instead: use a real table; it's cheap.
- **A default that is convenient but unsafe,** such as `loadstring` accepting bytecode.

## PR checklist

- [ ] Nothing new is reachable from a default state (R1), and a test proves it.
- [ ] No banned API outside `Host/` (R2, R5).
- [ ] Path handling has escape-attempt tests (R6).
- [ ] No new `InternalsVisibleTo` from the runtime to the library, and the library's own only to its tests (R9).

## References

The architecture plugin's `ports-and-adapters` skill; D-028, D-036 in the [decision log](../spikes/decision-log.md).
