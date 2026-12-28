## ADDED Requirements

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
