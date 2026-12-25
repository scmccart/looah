## ADDED Requirements

### Requirement: Errors caught in Lua code are cheap
The system SHALL pass an error raised by `error` or `assert` to a protected call in the same run of Lua code without a .NET exception and without allocating anything but the error's own message.

#### Scenario: Error used for control flow
- **WHEN** a script repeatedly calls `pcall` on a Lua function that raises a table with `error`
- **THEN** no .NET exception is thrown and no bytes are allocated

#### Scenario: Same behaviour
- **WHEN** the same error is raised where only a protected call outside a .NET function, or the host, can catch it
- **THEN** its value, position, handler calls and traceback are the same as when it is caught in Lua code
