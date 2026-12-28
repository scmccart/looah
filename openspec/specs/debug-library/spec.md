# debug-library Specification

## Purpose

Defines Lua 5.1's `debug` library (manual §5.9) as looah provides it: an opt-in library that inspects and changes frames, locals, upvalues, metatables and environments, and runs hooks, at no cost to engines that never set one.

## Requirements

### Requirement: The debug functions are available when opened
The system SHALL provide `debug.traceback`, `getinfo`, `getlocal`, `setlocal`, `getupvalue`, `setupvalue`, `getmetatable`, `setmetatable`, `getfenv`, `setfenv`, `getregistry`, `sethook` and `gethook` as manual §5.9 describes them, only once the host opens the debug library, and SHALL NOT define `debug.debug`.

#### Scenario: Reference corpus
- **WHEN** the conformance scripts under `tests/conformance/debug`, and the corpus scripts marked `-- needs: debug`, run
- **THEN** their output equals PUC-Rio 5.1.5's recorded output

#### Scenario: No console
- **WHEN** a script with the debug library reads `debug.debug`
- **THEN** it is nil

### Requirement: Tracebacks match PUC-Rio
The system SHALL produce `debug.traceback`'s text in PUC-Rio 5.1.5's format, with the message, the levels and tail calls as it shows them, the same in every tier.

#### Scenario: Traceback from a function
- **WHEN** a script prints `debug.traceback("msg", 1)` inside a function called from the main chunk
- **THEN** the output equals PUC-Rio's recorded output, line for line

### Requirement: getinfo describes functions and levels
The system SHALL return `getinfo`'s fields for options `S`, `l`, `u`, `n`, `f` and `L` with PUC-Rio's values, for a level on the current thread or another thread, or for a function.

#### Scenario: Local function
- **WHEN** a local function `f` defined on line 1 of chunk `=(command line)` returns `debug.getinfo(1, "nSlu")`
- **THEN** `name` is `f`, `namewhat` is `local`, `what` is `Lua`, `source` is `=(command line)`, `currentline` and `linedefined` are 1, and `nups` is 0

#### Scenario: Level out of range
- **WHEN** a script calls `debug.getinfo(1000)`
- **THEN** it returns nil

### Requirement: Locals and upvalues can be read and written
The system SHALL read and write Lua frames' named locals and live temporaries and Lua closures' upvalues by index, show a .NET frame's own arguments read-only as `(*temporary)` and nothing else the function holds, and answer nil for the upvalues of .NET functions.

#### Scenario: Local by index
- **WHEN** the main chunk declares `local x = 5` and calls `debug.getlocal(1, 1)`
- **THEN** it returns `x` and 5

#### Scenario: Changing an upvalue
- **WHEN** a script calls `debug.setupvalue(f, 1, 10)` on a closure over a local `n`
- **THEN** it returns `n`, and `f` sees 10

#### Scenario: Arguments of a .NET function
- **WHEN** a script calls `debug.getlocal(0, 1)`
- **THEN** it returns `(*temporary)` and 0, `getlocal`'s own first argument

### Requirement: Hooks run on count, line, call and return events
The system SHALL call a thread's hook with PUC-Rio's event names and arguments, count instructions as PUC-Rio does, turn hooks off inside the hook, and report the hook with `gethook`.

#### Scenario: Count hook
- **WHEN** a script sets a count hook every 100 instructions and runs a 10,000-iteration numeric loop
- **THEN** the hook runs more than 50 times, and `gethook()` after `sethook()` returns nil, an empty mask and 0

#### Scenario: Line events
- **WHEN** a script with a line hook runs a function with a loop and a call
- **THEN** the sequence of line events equals PUC-Rio's recorded sequence

#### Scenario: Error in a hook
- **WHEN** a hook raises an error
- **THEN** the error propagates from the instruction being hooked and `pcall` around the code catches it

### Requirement: Hooks cost nothing while none is set
The system SHALL run engines and threads without a hook at the same speed and allocation as without the debug library.

#### Scenario: Benchmarks without hooks
- **WHEN** `ScriptBenchmarks` runs with a full job before and after this change, with no hook set
- **THEN** no script is slower by more than the run-to-run noise, and allocations are unchanged

### Requirement: Debug keeps the engine's fixed parts fixed
The system SHALL refuse `debug.setfenv(0, t)` with "cannot change environment", return a table owned by the debug library from `getregistry`, and expose no engine limit or internal object through any debug function.

#### Scenario: Registry
- **WHEN** a script stores a value in `debug.getregistry()` and the reachability walk runs with debug opened
- **THEN** the walk finds the stored value and nothing that reads or changes the engine's limits

### Requirement: A failed coroutine keeps its stack for debug
The system SHALL keep the frames of a coroutine that a Lua error ended, so that `debug.traceback` and `debug.getinfo` can read them, for as long as a script can reach the coroutine, and SHALL hold no more for it than for a suspended coroutine of the same depth.

#### Scenario: Traceback after an error
- **WHEN** a coroutine's function calls `error` and a script then calls `debug.traceback(co)`
- **THEN** the traceback starts with `[C]: in function 'error'` and lists the functions that were running

#### Scenario: Reused thread
- **WHEN** a coroutine made by `coroutine.wrap` fails and its thread is reused for another
- **THEN** the new coroutine sees nothing of the old one's frames, values, hook or environment

### Requirement: A traceback's size is bounded
The system SHALL cut a function's name in a traceback to at most 256 bytes, never inside a UTF-8 character, followed by `...`, in the host's tracebacks and `debug.traceback` alike.

#### Scenario: Long function name
- **WHEN** a traceback names a function whose name has 10 million bytes
- **THEN** each line shows at most 256 of them, then `...`

### Requirement: Threads have an environment
The system SHALL give each thread an environment, copied from the thread that creates it, which `setfenv(0, t)` and `debug.setfenv(co, t)` change and `getfenv(0)` and `debug.getfenv(co)` read. It is the default environment of chunks a script loads on that thread, and SHALL NOT change the engine's globals, the functions already loaded or what the host loads.

#### Scenario: Loading after setfenv
- **WHEN** a script calls `setfenv(0, t)` and then `loadstring("x = 1")()`
- **THEN** `t.x` is 1 and the global `x` is nil

#### Scenario: The host's own loads
- **WHEN** a script has called `setfenv(0, t)` and the host calls `LuaEngine.Load` without an environment
- **THEN** the chunk's environment is the engine's globals

### Requirement: A time limit can't be hooked away
The system SHALL raise an error from `debug.sethook` when the host set a time limit.

#### Scenario: Removing the hook
- **WHEN** a script under a time limit calls `debug.sethook()` in a `pcall`
- **THEN** the call fails, and the limit still stops the script
