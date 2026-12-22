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
