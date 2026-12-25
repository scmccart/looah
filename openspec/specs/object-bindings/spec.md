# object-bindings Specification

## Purpose

Defines how .NET objects a host exposes look to scripts: what scripts can reach, when two values are the same object, and what it costs to use them.

## Requirements

### Requirement: Scripts reach only what a binding defines
The system SHALL let a host expose a .NET object to scripts as a userdata whose properties and methods are the ones its binding defines, and no others.

#### Scenario: Property and method
- **WHEN** a binding defines a writable property `health` and a method `heal`, and a script runs `p.health = 5 p:heal(3)`
- **THEN** the object's property is 8, and `p.health` reads 8

#### Scenario: Member not defined
- **WHEN** a script reads a public .NET member the binding doesn't define
- **THEN** it gets nil

#### Scenario: Assigning to a member that can't be assigned
- **WHEN** a script assigns to a method, a read-only property or an unknown name
- **THEN** a Lua error names the member and the type, with the script's position, and nothing changes

#### Scenario: Wrong type assigned
- **WHEN** a script assigns a string to a number property
- **THEN** a Lua error says what was expected, and the property is unchanged

### Requirement: Objects keep their identity
The system SHALL give an object the same userdata under one binding for as long as a script keeps it, unless the binding turns this off.

#### Scenario: Table key
- **WHEN** a script stores a value in a table under an object, and the host passes the object again
- **THEN** the lookup finds the value, and `rawequal` of the two is true

#### Scenario: Two bindings of one object
- **WHEN** an object is passed under two bindings
- **THEN** each userdata offers only its own binding's members

#### Scenario: Borrowed method
- **WHEN** a script takes a method from one binding's object and calls it on an object of another binding of the same type
- **THEN** it gets an error, and the method doesn't run

#### Scenario: Object of another binding as a value
- **WHEN** a script passes an object of another binding of the same type as an argument, or assigns it to a property
- **THEN** it gets an error naming the type expected

#### Scenario: Turned off
- **WHEN** a binding turns identity off and an object is passed twice
- **THEN** the two userdata are equal with `==`

### Requirement: Bindings are out of scripts' reach
The system SHALL keep scripts from reading or replacing a binding's metatable, and a binding SHALL belong to one engine.

#### Scenario: Metatable protected
- **WHEN** a script calls `getmetatable(p)` and `setmetatable(p, {})`
- **THEN** the first returns the type's name and the second raises an error

### Requirement: Member access allocates nothing
The system SHALL read, assign and call members without allocating, apart from what a value itself needs, and SHALL allocate nothing to pass an object that a script still holds.

#### Scenario: Steady state
- **WHEN** a script reads and assigns a number property and calls a method in a loop
- **THEN** no bytes are allocated

### Requirement: Exceptions from accessors are Lua errors
The system SHALL turn an exception a property accessor throws into a Lua error whose value is the exception.

#### Scenario: Accessor throws
- **WHEN** a property's getter throws and the script reads it under `pcall`
- **THEN** `pcall` returns false and a userdata holding the exception
