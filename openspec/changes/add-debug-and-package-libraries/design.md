# Design

## Context

The runtime keeps everything about a call in its `CallInfo` frame (engine R1). Prototypes carry line information and local-variable ranges from the front end, which mirrors PUC-Rio's code generator (D-044), and the runtime already builds PUC-Rio's tracebacks internally (`LuaErrors.Traceback`) and names functions as their callers named them (D-059). Host functions see call levels through `LuaCallContext.GetLevel`, which gives only the function and whether it was a tail call. The interpreter's loop is one large `Execute` method entered from saved frames (D-017, D-025), and it already leaves and re-enters at the same instruction when `LuaEngine.Interrupted` is set after a host call (D-065, D-069).

D-036 fixed module resolution: host overrides, then build-time compiled chunks, then the host's loaders; host-ports R10 made it a rule. D-066 moved `getfenv` and `setfenv` out of the safe set and asked whether a module system would want a safe `getfenv`.

Layers: StdLib for the libraries; Runtime for frame inspection, hooks and the hooked loop (all public, for host-ports R9). Rules: host-ports R1, R2, R5, R9 and R10; engine R1–R5, R13 and R14; testing R1, R2 and R9. Builds on D-025, D-036, D-044, D-057, D-059, D-062, D-065 and D-066.

Tiers: `require` and the file loaders are library code. Hooks touch the interpreter; the IL and build-time tiers (M4) don't run hooks, and a thread with a hook runs every frame in the interpreter, which can resume their frames because each compiled chunk carries its IR (D-035). Interop is unaffected.

## Goals / Non-Goals

**Goals:**
- `require` that finds modules wherever the host keeps them, with 5.1's messages and caching.
- `debug` complete enough for `db.lua`, profilers and debuggers, with zero cost to engines that never set a hook.

**Non-Goals:**
- A debugger protocol (DAP). Hosts can build one on hooks and the frame API.

## Decisions

### D1. The module-source port
```csharp
public interface ILuaModuleSource
{
    bool TryRead(string path, int maxLength, out ReadOnlyMemory<byte> source);
}
```
As built, `maxLength` is the engine's `MaxStringLength`. A source need read no more than one byte past it, and the loader refuses a longer result with "memory allocation error: block too big", so a huge file costs at most that much (D-075).
The Lua loader (loader 2) replaces each `?` in `package.path` with the module name, dots turned into `/`, passes each candidate through the path policy of `add-host-libraries` (`LuaPath.TryNormalize`), and asks the port. The first hit is compiled as source with the chunk name `@` plus the candidate, so errors read `mods/ui/button.lua:12: …`. Misses are listed in the error as 5.1 does (`no file 'mods/x.lua'`).
- **`package.path`** defaults to `?.lua;?/init.lua`. `LUA_PATH` isn't read: that would be the environment (host-ports R2).
- **Adapters:** `LuaModuleSources.FromFileSystem(ILuaFileSystem)` reads through any file port, so a host can reuse `LuaFolder` or an in-memory one; `LuaModuleSources.FromDictionary(…)` serves modules from memory.
- **Alternatives:** require-by-name with no path (simpler, but scripts that edit `package.path` stop working, and the "no file" list loses its meaning); reusing `ILuaFileSystem` directly as the port (it grants writes and handles, where a module source needs one read).

### D2. The order of loaders
`package.loaders` has 5.1's four entries, in 5.1's order, so scripts that insert a loader at a position keep working:

1. `package.preload`.
2. The Lua loader, which itself tries, by module name, the host's overrides (`LuaPackageOptions.Overrides`, a name-to-source map for mods, host-ports R10), then M4's compiled modules, then the module source through `package.path` (D1).
3. The C loader: searches `package.cpath`, which is empty, so it adds nothing to the message.
4. The all-in-one C loader: the same.

`package.loadlib` returns nil, "dynamic libraries not enabled; check your Lua installation" and "absent", as a PUC-Rio built without `dlopen` does.
- **Why overrides inside loader 2, not before preload:** `preload` is where scripts and hosts put Lua-side loaders in 5.1, and must keep working first. R10's order is among the host's sources, which all live in loader 2.
- **Alternative:** two loaders, dropping the C ones (smaller, but `table.insert(package.loaders, 2, f)` would then put a script's loader after the Lua loader in 5.1's numbering, and the official suite's `attrib.lua` counts entries).

### D3. `require`, `module` and environments
- `require` follows §5.3 and 5.1.5: `package.loaded` first, a sentinel while loading ("loop or previous error loading module 'x'" for a cycle, and still after a failed load, as 5.1.5 leaves it), the loader called with the name, and `true` stored when it returns nothing.
- The loaded chunk runs through `LuaCallContext.CallThen`, so loading pushes a frame rather than nesting a loop (engine R3), and a module's main chunk may yield, as with `pcall` (D-069). A second coroutine requiring a module that is still loading gets the loop error, as in 5.1.
- `module(name, ...)` creates or reuses the table, sets `_NAME`, `_M` and `_PACKAGE`, stores it in `package.loaded` and the globals, applies the options (`package.seeall`), and sets the environment of the Lua function that called it, through the public `TrySetEnvironment`.
- **The library is opt-in, not in `Safe`:** `module` changes the environment of its caller. A script that passes `module` to a function the host loaded with its own environment would make that function's environment the module table, and so could reach it through the module: the same escape D-066 closed for `setfenv`. So `LuaLibraries.Package(…)` is opened by name, and is not in `Safe`.
- **D-066's question answered:** no safe `getfenv` is needed; `module` never reads an environment it didn't make.
- **Alternative:** a `Package` without `module` in `Safe`. Possible later (open question 3); for now one opt-in library keeps 5.1's package table whole.

### D4. `loadfile` and `dofile`
`LuaLibraries.FileLoading(ILuaFileSystem files)` installs both as §5.1 describes them, reading through the port and the path policy, compiling source only, with the globals as environment. Without a name they read `io.stdin`'s stream if `io` was opened with one, and otherwise fail as a missing file. A file starting with 1B is refused with D-062's message. Messages follow 5.1.5 (`cannot open nope.lua: No such file or directory`); `dofile` raises them, `loadfile` returns nil and them. The source is capped at `MaxStringLength`, as `load` is (D-066).

### D5. Which `debug` functions, over the frame model
| Function | Decision |
| --- | --- |
| `traceback` | Yes: the runtime's existing PUC-Rio traceback, made public, with message and level, and the thread form |
| `getinfo` | Yes: `S`, `l`, `u`, `n`, `f` and `L`, from the frame and the prototype; levels as `GetLevel` counts them, so `pcall`'s flag counts as PUC-Rio's C frame (D-057) |
| `getlocal`, `setlocal` | Yes, for Lua frames, from the prototype's local ranges; `(*temporary)` for live registers without a name, as PUC-Rio; nil for .NET frames |
| `getupvalue`, `setupvalue` | Yes, for Lua closures; nil for .NET functions, which have none in looah |
| `getmetatable`, `setmetatable` | Yes, raw, for every type, including the per-engine type metatables (`debug.setmetatable(1, mt)` gives numbers a metatable in that engine) |
| `getfenv`, `setfenv` | Yes, for functions, as `LuaLibraries.Environments` but on any function; `setfenv(0, t)` still refused (D-066). Other objects have no environment in looah: nil, and "'setfenv' cannot change environment of given object" |
| `getregistry` | A per-engine table that `debug` creates, so code that stores things in it works; it exposes nothing of the engine |
| `sethook`, `gethook` | Yes: count, line, call, return and tail return, per thread (D6) |
| `debug` | No: it needs an interactive console |

Inspecting another thread's frames (`getinfo(co, level)`) works for suspended and normal coroutines, since their frames are saved.

### D6. Hooks cost nothing while unset
`Execute` becomes generic over a struct type parameter, `Execute<THooks>`, with two instantiations: `NoHooks`, whose checks are constants the JIT and the AOT compiler fold away, and `Hooks`, which tests the thread's hook mask before each instruction (count and line) and at calls and returns. `Run` picks the instantiation from the thread's mask when it enters the loop. `sethook` sets the mask and `LuaEngine.Interrupted`, so the running loop leaves at the host call's return (the D-065 exit) and `Run` re-enters at the same instruction in the other instantiation.
- **Why:** PUC-Rio tests the mask on every instruction. In looah's loop that is a load and a branch on every instruction of every script, for a feature most hosts never open. Measured cost decides between the two (open question 1), but the generic form makes it zero by construction and is AOT-safe, since the instantiations are over value types known at compile time (engine R6).
- **Alternative:** one loop with the per-instruction test, as PUC-Rio does (simpler; one copy of the code). Chosen if open question 1 measures it within noise.
- **Hook calls** run the hook function as a nested call (`LuaCallContext.Call`'s path), counted against `MaxNesting`, with hooks off inside it as in PUC-Rio. A yield inside a hook fails with the boundary message. A hook's error propagates from the hooked instruction.
- **Line events** fire when the line changes and on a backward jump, as `luaG_traceexec` does; recorded scripts compare event sequences with PUC-Rio.
- **Cost:** the code size of the loop doubles; the NativeAOT binary growth is measured and recorded.

### D7. Public frame API for the library
`LuaCallLevel` gains `Source`, `ShortSource`, `CurrentLine`, `LineDefined`, `LastLineDefined`, `What`, `Name`/`NameWhat`, `UpvalueCount`, and methods to read and write a local by index. `LuaEngine.Traceback(thread, message, level)` is public. Upvalue access goes on `LuaFunction`. These are host API too: a host's own debugger or error reporter uses them (host-ports R9).

### D8. Failures
- **Lua errors:** bad arguments ("level out of range" for `getinfo`/`getlocal`, "invalid option" for `getinfo`'s `what`), `require`'s "module 'x' not found:" with the list of places tried, the loop error, "name conflict for module 'x'" from `module`, errors raised by a module's chunk (unchanged, with its chunk name).
- **Diagnostics as Lua values:** a module or file with a syntax error fails `require` with "error loading module 'x' from file 'x.lua':" and the diagnostic, as 5.1.5 words it; `loadfile` returns nil and the diagnostic.
- **Host misuse:** a null port throws `ArgumentNullException`; a port that throws is a Lua error under D-061.

### D9. NativeAOT, trimming and allocation
No reflection. The hooked loop is a value-type instantiation. `require` of a cached module allocates nothing (a table lookup); a first load allocates the compiled function. `getinfo` allocates its result table, as in PUC-Rio. The engines without hooks keep M1's allocation tests and benchmarks unchanged.

## Risks / Trade-offs

- [Two instantiations of a 75 KB method double its JIT time and native size] → Measure tier-0 start-up and the AOT binary; if the size matters, the hooked copy can be the only one compiled lazily under the JIT.
- [`debug.setlocal` and `setupvalue` break invariants the interpreter relies on] → Locals and upvalues hold any value in Lua anyway; nothing in the loop assumes a register's type across instructions. `setlocal` on a .NET frame is refused.
- [`debug` exposes a host function's arguments through `getlocal` on its level] → .NET frames have no named locals and answer nil. `debug` is opt-in, and documented as granting everything a script can see on its stack.
- [The module order surprises hosts that expect `preload` after their overrides] → Documented in `docs/embedding.md` with the four loaders.

## Open Questions

1. **What does the per-instruction hook test cost in one loop?** Build both forms and run `ScriptBenchmarks` with a full job. If the single loop is within 2% on every script, keep one loop (simpler), else the generic pair. Record in the decision log. **Decided (D-075):** the generic pair. The single loop was 4–6% behind on `frame_events`, `tailcalls` and `frame_particles`.
2. **A host-level instruction budget.** Hosts want to stop a script after N instructions without opening `debug`. The `Hooks` instantiation could carry a host count hook. Is that M2 or M3? Proposed: note it here, design it with M3's scheduler. **Decided (D-075):** M2, through the public `LuaThread.SetHook`. A host's hook is inherited by coroutines, and `xpcall`'s handler runs hooked, so a script can't escape a budget.
3. **A safe `require` without `module`.** Many sandboxes want `require` for their own modules but not `module`. Should `LuaLibraries.Require(…)` (require, `package.loaded`, `preload`, `path`, `loaders`) be in `Safe`, with `module` and `seeall` apart? Decide with the reachability review. **Decided (D-075):** not now. `Package` stays opt-in, because its loaders need a host source anyway.
