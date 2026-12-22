# lua-strings Specification

## Purpose

Defines Lua strings as immutable byte sequences, how they compare, and how a .NET host exchanges them with its own strings, without scripts being able to leak memory through them.

## Requirements

### Requirement: Strings are immutable byte sequences
The system SHALL store strings as bytes, including zero bytes and invalid UTF-8, and measure length in bytes.

#### Scenario: Length
- **WHEN** the length of `é` in UTF-8 and of `a\0b` is asked for
- **THEN** the results are 2 and 3

### Requirement: Strings compare by content
The system SHALL treat strings with the same bytes as equal however they were created, and SHALL order strings by unsigned byte value.

#### Scenario: Equal strings from different sources
- **WHEN** one string comes from a constant, one from concatenation and one from the host, all with the same bytes
- **THEN** they are equal and find the same table entry

#### Scenario: Ordering
- **WHEN** `"a"`, `"a\0"`, `"b"` and `"\255"` are sorted
- **THEN** they are in that order

### Requirement: .NET strings convert as UTF-8
The system SHALL convert .NET strings to Lua strings as UTF-8 and back. Bytes that aren't valid UTF-8 SHALL become U+FFFD in the .NET string, and hosts SHALL be able to read the bytes themselves.

#### Scenario: Round trip
- **WHEN** a .NET string with characters outside the basic plane is converted to Lua and back
- **THEN** the result equals the original

#### Scenario: Binary data
- **WHEN** a host reads a Lua string holding the byte FF as bytes
- **THEN** it gets the byte FF

### Requirement: Unreachable strings can be collected
The system SHALL NOT keep strings alive that neither a script nor the host can reach, beyond a fixed amount per engine.

#### Scenario: Many distinct strings
- **WHEN** 10 million distinct short strings are created and dropped
- **THEN** after a collection, the engine's memory is within a fixed bound of its starting size

### Requirement: String size is limited
The system SHALL refuse to create a string longer than a limit the host can set, with an error a script can catch.

#### Scenario: Repeated doubling
- **WHEN** a string is concatenated with itself until it passes the limit
- **THEN** a "string length overflow" error is raised and the engine stays usable

### Requirement: String hashing is deterministic
The system SHALL give a string the same hash in every process, so that a script's table traversal order doesn't change between runs.

#### Scenario: Two processes
- **WHEN** two processes run a script that builds a table with string keys and traverses it
- **THEN** both visit the keys in the same order
