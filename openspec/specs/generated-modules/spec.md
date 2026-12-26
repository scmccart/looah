# generated-modules Specification

## Purpose

Libraries of host functions, generated from classes marked `[LuaModule]`, which a host opens as it opens the standard libraries.

## Requirements

### Requirement: A marked class is a library
The system SHALL generate a `LuaLibrary` from a partial class marked `[LuaModule]`, which installs a table with a function for each of its marked methods.

#### Scenario: Instance method
- **WHEN** a host opens `new GameApi(world)`, whose instance method `Spawn(string kind, int count)` is marked
- **THEN** a script's `game.spawn("orc", 3)` calls that object's method

#### Scenario: Two engines
- **WHEN** a host opens one module object in two engines
- **THEN** scripts of each engine can call it, and results belong to the engine of the caller

#### Scenario: Globals
- **WHEN** the module is marked `Global = true`
- **THEN** its functions and values are globals, and no table is made

#### Scenario: Wrong argument
- **WHEN** a script calls `game.spawn({})`
- **THEN** it gets the error "bad argument #1 to 'spawn' (string expected, got table)"

### Requirement: Constants are values
The system SHALL put marked constants and readonly fields in the table, converted when the module is installed, and refuse at build time members whose value can change.

#### Scenario: Constant
- **WHEN** a constant `MaxPlayers` is marked
- **THEN** `game.max_players` is its value

#### Scenario: Property
- **WHEN** a property is marked
- **THEN** the build fails with LUA004, which names a method and a `[LuaObject]` as alternatives

### Requirement: Classes of others
The system SHALL take the static methods and constants that `[LuaInclude]` names from the class that `Type` names.

#### Scenario: Static class
- **WHEN** a module has `Type = typeof(MathF)` and includes `Log`
- **THEN** scripts call it as `mathf.log`, with its overloads

#### Scenario: Instance member
- **WHEN** `[LuaInclude]` names only instance members of the class
- **THEN** the build fails with LUA006

### Requirement: The host can add to a module
The system SHALL call the partial method `OnInstall`, if the host writes it, with the engine and the table after filling it.

#### Scenario: Class object
- **WHEN** `OnInstall` stores a class object under `Player`
- **THEN** a script reaches it as `game.Player`

### Requirement: Calls allocate nothing
Calling a module's function SHALL allocate nothing once warm, but for what its parameters and results need as .NET values: numbers and booleans need nothing, and a `string` parameter needs a .NET string.

#### Scenario: Warm call
- **WHEN** a script calls `game.add(1, 2)` in a loop
- **THEN** no managed memory is allocated
