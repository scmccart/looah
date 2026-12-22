# library-opt-in Specification

## Purpose

Defines what an untrusted script can reach in a new engine and how a host deliberately gives it more, so that a sandbox can be read from the host's setup code.

## Requirements

### Requirement: A new engine has no libraries
The system SHALL create an engine whose globals are empty until the host opens a library or adds values.

#### Scenario: Empty globals
- **WHEN** a host creates an engine and enumerates its globals
- **THEN** there are none

### Requirement: Each library is opened by name
The system SHALL open only the libraries the host lists, and SHALL offer a set of safe libraries that contains nothing reaching files, processes, the environment, the clock or engine internals.

#### Scenario: Safe set
- **WHEN** a host opens the safe set and a test walks everything a script can reach from its globals, including metatables and environments
- **THEN** it finds only functions on a reviewed list

### Requirement: Environment functions are opted into
The system SHALL keep `getfenv` and `setfenv` out of the safe set, in a library the host opens by name, because they reach the environment of any Lua function a script can get hold of and of the functions that called it.

#### Scenario: Safe set alone
- **WHEN** a host opens only the safe set
- **THEN** `getfenv` and `setfenv` are nil

### Requirement: Printed text goes to the host
The system SHALL send each `print` call to an output the host supplies, as bytes ending in a newline, and discard it when the host supplies none.

#### Scenario: No output configured
- **WHEN** a script calls `print("x")` in an engine without an output
- **THEN** nothing is written to the process's console and no error is raised

#### Scenario: Values that aren't strings
- **WHEN** `print(1, nil, t)` is called and `t` has a `__tostring` metamethod
- **THEN** the output gets the three texts separated by tabs

### Requirement: Libraries are separate per engine
The system SHALL give each engine its own library tables.

#### Scenario: Changed library function
- **WHEN** a script replaces the global `print` or a field of a library table
- **THEN** other engines are unaffected

### Requirement: Libraries that reach outside are opened with their ports
The system SHALL open `io` and each piece of `os` only through a call that takes the port it uses, and SHALL NOT include any of them in the safe set or in any other set of libraries opened at once.

#### Scenario: Reading the sandbox from setup code
- **WHEN** a host opens the safe set and `io` with an in-memory file system
- **THEN** the reachability walk finds the safe set's list plus the `io` functions and file methods, and no `os` function

#### Scenario: Null port
- **WHEN** a host passes null as the file system for `io`
- **THEN** creating the library throws `ArgumentNullException`

### Requirement: Process functions are opened apart from the rest
The system SHALL provide `os.execute` and `os.exit` only in their own piece, so that a host can grant time, files and the environment without granting control of the process.

#### Scenario: Everything but the process
- **WHEN** a host opens `io` and the clock, file and environment pieces of `os`
- **THEN** `os.execute` and `os.exit` are nil

### Requirement: debug and package are opened by name
The system SHALL keep the debug, package and file-loading libraries out of the safe set, because `debug` reaches every frame and metatable, `module` sets the environment of its caller, and the file loaders read files.

#### Scenario: Safe set alone
- **WHEN** a host opens only the safe set
- **THEN** `debug`, `require`, `module`, `package`, `loadfile` and `dofile` are nil

#### Scenario: Debug opened
- **WHEN** a host opens the safe set and the debug library
- **THEN** the reachability walk finds the safe set's list plus the debug functions and the debug registry table
