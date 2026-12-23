# Spec Delta

## MODIFIED Requirements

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

## ADDED Requirements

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
