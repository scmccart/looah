# base-library Specification

## Purpose

Defines the basic functions of Lua 5.1 (§5.1) that looah provides without file access, with the results and error messages of PUC-Rio 5.1.5.

## Requirements

### Requirement: The basic functions are available
The system SHALL provide `_G`, `_VERSION`, `assert`, `collectgarbage`, `error`, `gcinfo`, `getmetatable`, `ipairs`, `load`, `loadstring`, `newproxy`, `next`, `pairs`, `pcall`, `print`, `rawequal`, `rawget`, `rawset`, `select`, `setmetatable`, `tonumber`, `tostring`, `type`, `unpack` and `xpcall` as manual §5.1 describes them (`gcinfo` and `newproxy`, which it doesn't mention, as PUC-Rio 5.1.5 does), and `getfenv` and `setfenv` in a library of their own.

#### Scenario: Version
- **WHEN** a script reads `_VERSION`
- **THEN** it is `Lua 5.1`

#### Scenario: Reference corpus
- **WHEN** the conformance scripts for each function run
- **THEN** their output equals PUC-Rio 5.1.5's recorded output

#### Scenario: Proxies
- **WHEN** a script calls `newproxy(true)` and passes the result to `newproxy`
- **THEN** both proxies are userdata sharing one new, empty metatable

### Requirement: File loaders are absent
The system SHALL NOT define `loadfile` or `dofile` while no file access has been granted. When the host opens the file-loading library with a file system, the system SHALL provide both as manual §5.1 describes them, reading through that file system and its path policy, compiling source only.

#### Scenario: Checking for a loader
- **WHEN** a script reads the global `dofile`
- **THEN** it is nil

#### Scenario: Loading a file the host granted
- **WHEN** a host opens the file-loading library with an in-memory file system holding `a.lua` that returns 7, and a script calls `dofile("a.lua")`
- **THEN** it returns 7

#### Scenario: Missing file
- **WHEN** a script calls `loadfile("nope.lua")` and the file doesn't exist
- **THEN** it returns nil and `cannot open nope.lua: No such file or directory`

#### Scenario: Precompiled file
- **WHEN** a script calls `loadfile` on a file that starts with the byte 1B
- **THEN** it returns nil and the message for a refused binary chunk

### Requirement: Argument errors use PUC-Rio's wording
The system SHALL report a wrong argument as `bad argument #n to 'name' (reason)`, with PUC-Rio's reason.

#### Scenario: Wrong argument
- **WHEN** a script calls `setmetatable(1, {})`
- **THEN** the message contains `bad argument #1 to 'setmetatable' (table expected, got number)`

### Requirement: Protected calls return status and values
The system SHALL make `pcall` return true and all results, or false and the error value, and `xpcall` pass the error through its handler while the failed calls are still on the stack. As in LuaJIT 2.1, `xpcall(f, handler, ...)` SHALL pass its extra arguments to `f`.

#### Scenario: Non-string error
- **WHEN** `pcall(error, t)` is called with a table `t`
- **THEN** it returns false and the same table

#### Scenario: Arguments to xpcall
- **WHEN** `xpcall(function(a, b) return a + b end, print, 2, 3)` is called
- **THEN** it returns true and 5

### Requirement: Error positions follow the level
The system SHALL add to a string error the position that its level names: the caller of `error` for 1, that function's caller for 2, and none for 0.

#### Scenario: Level two
- **WHEN** a function calls `error("m", 2)`
- **THEN** the message has the position where that function was called

### Requirement: Metatables can be protected
The system SHALL make `getmetatable` return the `__metatable` field when there is one, and `setmetatable` refuse to replace such a metatable.

#### Scenario: Protected metatable
- **WHEN** a script sets a new metatable on a table whose metatable has `__metatable`
- **THEN** the error is "cannot change a protected metatable"

### Requirement: Loaded code is always source
The system SHALL compile the text given to `load` and `loadstring`, return nil and a message when it is rejected, and refuse precompiled code. As in LuaJIT 2.1, `load`, `loadstring` and `loadfile` SHALL accept a mode (`"t"`, `"b"` or `"bt"`) and an environment for the loaded function, and `loadstring` SHALL behave as `load` does. As in LuaJIT, they are two functions, so `loadstring == load` is false.

#### Scenario: Syntax error
- **WHEN** `loadstring("x =", "=c")` is called
- **THEN** it returns nil and `c:1: unexpected symbol near '<eof>'`

#### Scenario: Precompiled code
- **WHEN** `loadstring("\27Lua")` is called
- **THEN** it returns nil and a message

#### Scenario: Environment argument
- **WHEN** `load("return x", "=c", "t", {x = 4})` is called and the result is called
- **THEN** it returns 4

#### Scenario: Binary-only mode
- **WHEN** `load("return 1", "=c", "b")` is called
- **THEN** it returns nil and LuaJIT 2.1's message for a text chunk refused by the mode

#### Scenario: Byte-order mark
- **WHEN** `loadstring("\239\187\191return 1")` is called and the result is called
- **THEN** it returns 1

### Requirement: Loaded source and printed lines are bounded
The system SHALL refuse to gather more source in `load`, or to print a longer line, than the engine's string limit, with the error "memory allocation error: block too big".

#### Scenario: Endless reader
- **WHEN** `load` is given a reader that never returns nil or an empty string
- **THEN** the call fails with that error once the pieces pass the limit

### Requirement: Collection requests are answered
The system SHALL make `collectgarbage("collect")` run a full collection after which unreachable weak entries are gone, and then the finalizers of the userdata it found unreachable, whose error it raises. `collectgarbage("count")` SHALL return the managed heap's size in KB. Tuning options SHALL be accepted without effect.

#### Scenario: Weak entry
- **WHEN** a script drops the last reference to a weak table's key and calls `collectgarbage()`
- **THEN** the entry is gone, even when the script built or stored the key just before the call

#### Scenario: Unknown option
- **WHEN** `collectgarbage("bad")` is called
- **THEN** the message contains `invalid option 'bad'`

#### Scenario: A finalizer fails
- **WHEN** the `__gc` of an unreachable userdata raises an error during `pcall(collectgarbage)`
- **THEN** `pcall` returns false and the error

### Requirement: A reader's chunk is compiled as it is read
The system SHALL compile the pieces a reader function gives `load` as they arrive, call it no more after the first syntax error, and return nil and the error when the reader raises one, yields or gives something that isn't a string.

#### Scenario: Early syntax error
- **WHEN** `load` is given a reader that returns `*a = 123` one byte at a time
- **THEN** it returns nil and a message after two calls of the reader

#### Scenario: Yield in the reader
- **WHEN** a reader called by `load` in a coroutine yields
- **THEN** `load` returns nil and an error about yielding across a call boundary, and the coroutine goes on
