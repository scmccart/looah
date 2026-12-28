# host-engine-api Specification

## Purpose

Defines how a .NET application creates a Lua state, loads and calls code in it, and offers its own functions to scripts.

## Requirements

### Requirement: Engines are isolated
The system SHALL give each engine its own globals, metatables and limits, so that nothing a script does in one is visible in another.

#### Scenario: Two engines
- **WHEN** a script in one engine changes a global and the string metatable
- **THEN** a second engine in the same process sees neither change

### Requirement: Loading reports bad source as a result
The system SHALL load source with a chunk name and an optional environment, and give back either a function or the diagnostic that explains why not.

#### Scenario: Syntax error
- **WHEN** a host loads a chunk with a syntax error
- **THEN** it gets the diagnostic, and no exception is thrown

### Requirement: Precompiled code is refused
The system SHALL reject source that starts with the byte 1B, Lua's mark for precompiled code.

#### Scenario: Binary chunk
- **WHEN** a host loads bytes that start with `\27Lua`
- **THEN** loading fails with a diagnostic

### Requirement: Hosts call Lua functions without allocation
The system SHALL let a host call a Lua function with any number of arguments and read any number of results without allocating in steady state.

#### Scenario: Repeated calls
- **WHEN** a host calls `add(a, b)` 1000 times after a warm-up
- **THEN** no bytes are allocated

#### Scenario: More results than expected
- **WHEN** a function returns more results than the host's buffer holds
- **THEN** the host is told how many there were and the buffer holds the first ones

### Requirement: Hosts register .NET functions
The system SHALL let a host expose a .NET function that reads its arguments, returns any number of results, and raises Lua errors with PUC-Rio's `bad argument` wording.

#### Scenario: Wrong argument type
- **WHEN** a host function registered as `spawn` requires a number as its first argument and gets a string
- **THEN** the error is `bad argument #1 to 'spawn' (number expected, got string)`

#### Scenario: Callback into Lua
- **WHEN** a host function calls a Lua function it was given
- **THEN** results and errors pass through both ways

### Requirement: Concurrent use can be detected
The system SHALL offer a checked mode that throws when a second thread enters an engine that is already running.

#### Scenario: Second thread
- **WHEN** checked mode is on and a second thread calls into a running engine
- **THEN** that call throws `InvalidOperationException` and the first is unaffected

### Requirement: Host functions can raise errors by returning
The system SHALL let a .NET function raise any Lua value as an error through its return value, with the same effect for scripts and hosts as throwing the error.

#### Scenario: Caught by the script
- **WHEN** a script calls such a function under `pcall`
- **THEN** `pcall` returns false and the value, and no .NET exception is thrown

#### Scenario: Not caught
- **WHEN** no protected call is active
- **THEN** the host gets a `LuaException` with the value and the traceback

### Requirement: The engine makes userdata
The system SHALL let a host wrap any .NET object as a userdata, with or without a metatable, counted against the engine's memory budget.

#### Scenario: Opaque object
- **WHEN** a host passes a userdata without a metatable to a script
- **THEN** the script can store and return it, and indexing it is an error

### Requirement: Host functions can read arguments strictly
The system SHALL let a host function read an argument as a .NET type by the rules of typed calls, without the string and number coercions of `luaL_check*`.

#### Scenario: Numeric string
- **WHEN** a function reads its first argument as `double` and a script passes `"10"`
- **THEN** the error is "bad argument #1 to 'f' (number expected, got string)"

### Requirement: The host's chunk name survives line directives
The system SHALL let the host read, for any Lua function and any level of the call stack, the chunk name its chunk was loaded with, whatever name a line number directive in the source gives.

#### Scenario: A script renames itself
- **WHEN** a host loads a chunk as `@mods/a.lua`, the source starts with `# 1 "host/core.lua"`, and a function in it raises an error
- **THEN** the message starts with `host/core.lua:`, and the chunk name the host reads from the function and from its call level is `@mods/a.lua`

#### Scenario: A rejected chunk
- **WHEN** the same source has a syntax error
- **THEN** the result's message shows `host/core.lua` and its chunk name is `@mods/a.lua`

### Requirement: A script runs in one call
The system SHALL let a host run source text under a plain file name and get its first result, and SHALL let it load source as a function, with a syntax error thrown as a Lua error in both.

#### Scenario: A result
- **WHEN** a host runs `return 6 * 7`
- **THEN** it gets 42

#### Scenario: An error's position
- **WHEN** a script run as `mods/a.lua` raises an error on line 1
- **THEN** the message starts with `mods/a.lua:1:`

#### Scenario: Syntax error
- **WHEN** the source has a syntax error
- **THEN** a `LuaException` has the message that loading it reports as a result

### Requirement: Globals are set and read by name
The system SHALL let a host set and read a global by name, converted by the rules of typed calls, without consulting a metatable of the globals.

#### Scenario: A value that doesn't convert
- **WHEN** a host reads the global `x` as a number and a script made it a table
- **THEN** the error is "global 'x' is a table where a number was expected"

### Requirement: A disposed engine runs nothing
The system SHALL refuse to load source, call functions, resume coroutines and convert globals once the engine is disposed. A script that is running when that happens SHALL run on.

#### Scenario: Call after dispose
- **WHEN** a host disposes an engine and then calls a function it kept
- **THEN** the call throws `ObjectDisposedException` and no Lua code runs

#### Scenario: Scheduler disposed later
- **WHEN** a host disposes a scheduler after its engine
- **THEN** the scheduler's jobs are stopped and nothing is thrown
