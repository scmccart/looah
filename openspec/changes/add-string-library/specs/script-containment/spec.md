# Spec Delta

## ADDED Requirements

### Requirement: One library call is bounded
The system SHALL bound the memory, .NET stack and work that one call of a standard library function can use, raising a catchable Lua error at the bound, so that a script can't stall or exhaust the host inside a call the interpreter doesn't see.

#### Scenario: Pattern that never finishes
- **WHEN** a script runs a pattern match that would backtrack exponentially
- **THEN** a "pattern too complex" error is raised and the engine stays usable

#### Scenario: Result past the limit
- **WHEN** a script asks a library function for a string longer than the engine's string limit
- **THEN** a "string length overflow" error is raised before the memory is allocated
