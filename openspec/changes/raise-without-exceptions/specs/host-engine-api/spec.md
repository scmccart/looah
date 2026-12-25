## ADDED Requirements

### Requirement: Host functions can raise errors by returning
The system SHALL let a .NET function raise any Lua value as an error through its return value, with the same effect for scripts and hosts as throwing the error.

#### Scenario: Caught by the script
- **WHEN** a script calls such a function under `pcall`
- **THEN** `pcall` returns false and the value, and no .NET exception is thrown

#### Scenario: Not caught
- **WHEN** no protected call is active
- **THEN** the host gets a `LuaException` with the value and the traceback
