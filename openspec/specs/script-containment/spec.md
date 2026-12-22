# script-containment Specification

## Purpose

Defines the limits that stop an untrusted script from ending the process that hosts it, and how they appear to the script and the host.

## Requirements

### Requirement: Runaway recursion is a Lua error
The system SHALL limit the depth of Lua calls to a number the host can set, and raise a catchable "stack overflow" error beyond it.

#### Scenario: Unbounded recursion
- **WHEN** a function calls itself without end, on a .NET thread with a 256 KB stack
- **THEN** a "stack overflow" error is raised and the engine stays usable

#### Scenario: Deep but finite recursion
- **WHEN** a function recurses 150,000 levels under the default limit
- **THEN** it completes

#### Scenario: Recursion through a metamethod
- **WHEN** an `__index` function reads the same missing key again without end
- **THEN** a "stack overflow" error is raised and the engine stays usable

### Requirement: Nesting between .NET and Lua is limited
The system SHALL limit how deeply .NET and Lua calls nest inside each other, and raise a catchable "C stack overflow" error beyond it.

#### Scenario: Mutual callbacks
- **WHEN** a host function and a Lua function call each other without end
- **THEN** the error is raised before the .NET stack runs out

### Requirement: Argument and result counts are limited
The system SHALL raise a catchable error when a call would pass or return more values than the stack limit allows.

#### Scenario: Huge argument list
- **WHEN** a call would pass 100 million values to a function
- **THEN** a "stack overflow" error is raised without allocating space for them

### Requirement: Scripts cannot change limits
The system SHALL let only the host set limits.

#### Scenario: Script access
- **WHEN** a test walks every value a script can reach from its globals
- **THEN** it finds nothing that reads or changes the engine's limits

### Requirement: One library call is bounded
The system SHALL bound the memory, .NET stack and work that one call of a standard library function can use, raising a catchable Lua error at the bound, so that a script can't stall or exhaust the host inside a call the interpreter doesn't see.

#### Scenario: Pattern that never finishes
- **WHEN** a script runs a pattern match that would backtrack exponentially
- **THEN** a "pattern too complex" error is raised and the engine stays usable

#### Scenario: Result past the limit
- **WHEN** a script asks a library function for a string longer than the engine's string limit
- **THEN** a "string length overflow" error is raised before the memory is allocated
