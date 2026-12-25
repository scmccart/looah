# lua-errors Specification

## Purpose

Defines what an error carries, how its message reads, and how it is caught, so that scripts, hosts and the official test suite see the errors Lua 5.1 gives.

## Requirements

### Requirement: An error carries any Lua value
The system SHALL let an error carry any value, unchanged from where it is raised to where it is caught.

#### Scenario: Table as error
- **WHEN** Lua code raises an error with a table and the host catches it
- **THEN** the host gets the same table

### Requirement: Messages name the operation and the variable
The system SHALL word run-time errors as PUC-Rio 5.1.5 does, including the source position and the kind and name of the variable involved when it is known.

#### Scenario: Variable kinds
- **WHEN** a nil local `a`, global `x` or field `x` is indexed, or a nil method `foo` is called
- **THEN** the messages say `local 'a'`, `global 'x'`, `field 'x'` or `method 'foo'` followed by `(a nil value)`

#### Scenario: Unnamed value
- **WHEN** a table constructor is used directly in arithmetic
- **THEN** the message is `attempt to perform arithmetic on a table value`

#### Scenario: Position
- **WHEN** an error is raised by an instruction on line 3 of the chunk `@mod.lua`
- **THEN** the message starts with `mod.lua:3: `

### Requirement: Protected calls contain errors
The system SHALL let the host run a function so that an error in it is returned as a value, with the engine usable afterwards at any depth of nesting.

#### Scenario: Error below nested calls
- **WHEN** an error is raised 1000 Lua calls below a protected call
- **THEN** the protected call reports it, captured variables keep their values, and the next call works

#### Scenario: Error in the error handler
- **WHEN** a protected call's handler itself raises an error
- **THEN** the result is "error in error handling"

### Requirement: Uncaught errors reach the host with a traceback
The system SHALL raise an uncaught Lua error in .NET as one exception type that holds the error value and a traceback listing the active functions, innermost first, in PUC-Rio's format.

#### Scenario: Traceback with a tail call
- **WHEN** an error is raised in a function reached through a tail call
- **THEN** the traceback has a `(tail call)` line where the replaced function was

### Requirement: Exceptions from host functions become Lua errors
The system SHALL turn an exception thrown by a .NET function called from Lua into a Lua error that can be caught, and SHALL keep the original exception for the host.

#### Scenario: Exception through Lua
- **WHEN** a host function throws and no protected call catches it
- **THEN** the host gets the Lua error with the original as its inner exception

### Requirement: Faults in looah are not script errors
The system SHALL NOT let a protected call catch an exception that comes from a defect in looah itself.

#### Scenario: Internal fault
- **WHEN** an internal invariant fails inside a protected call
- **THEN** the exception reaches the host unchanged

### Requirement: Errors caught in Lua code are cheap
The system SHALL pass an error raised by `error` or `assert` to a protected call in the same run of Lua code without a .NET exception and without allocating anything but the error's own message.

#### Scenario: Error used for control flow
- **WHEN** a script repeatedly calls `pcall` on a Lua function that raises a table with `error`
- **THEN** no .NET exception is thrown and no bytes are allocated

#### Scenario: Same behaviour
- **WHEN** the same error is raised where only a protected call outside a .NET function, or the host, can catch it
- **THEN** its value, position, handler calls and traceback are the same as when it is caught in Lua code
