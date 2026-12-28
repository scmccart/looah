# host-calls Specification

## Purpose

Defines how .NET code calls Lua functions with its own types and gets typed results back, and which types convert without extra work by the host.

## Requirements

### Requirement: Typed calls convert arguments and results
The system SHALL let a host call a Lua function with typed arguments and a typed result, for up to eight arguments, without allocating when the types themselves need no allocation.

#### Scenario: Numbers
- **WHEN** a host calls `add` with two doubles and asks for a double, 1000 times after a warm-up
- **THEN** each result is right and no bytes are allocated

#### Scenario: Several results
- **WHEN** a host asks for a pair of results
- **THEN** it gets the function's first two results, converted

### Requirement: Common .NET types convert
The system SHALL convert booleans, all built-in numeric types, strings, enums as numbers, nullable forms of these, and looah's own value types, in both directions.

#### Scenario: Number out of range
- **WHEN** a Lua number that isn't a whole number in range is converted to `int`
- **THEN** the conversion fails and nothing is rounded or wrapped

#### Scenario: Nil
- **WHEN** nil is converted to a nullable type
- **THEN** the result is null, while a non-nullable type fails

### Requirement: Hosts can add conversions
The system SHALL let a host register a conversion for its own type with an engine, written as a marshaler, and SHALL fail clearly for a type that has none.

#### Scenario: Unregistered type
- **WHEN** a typed call uses a type without a conversion
- **THEN** an exception names the type and says how to register one, before Lua code runs

### Requirement: A failed result conversion is reported
The system SHALL raise an error that names the function, the result position, and the expected and actual types when a result can't be converted.

#### Scenario: Wrong result type
- **WHEN** a function called for a double returns a table
- **THEN** the message says that result #1 is a table where a number was expected

### Requirement: Marshalers can be registered
The system SHALL let a host register a marshaler, such as a generated one, for typed calls.

#### Scenario: Config
- **WHEN** a host registers a marked type's marshaler and calls `engine.Invoke<Config>(chunk)` on a chunk that returns a table
- **THEN** it gets a `Config`

#### Scenario: Failure inside a result
- **WHEN** the returned table has a value of the wrong type
- **THEN** the error names the result, the place inside it, and what was expected

### Requirement: Marked classes convert without registration
The system SHALL convert an object of a class marked for scripts, wherever typed calls and globals convert, through the binding of the object's own class. From Lua it SHALL accept only values which that binding made, or one that extends it.

#### Scenario: Round trip
- **WHEN** a host sets a global to a `Mage`, declared as `Player`, without having registered either
- **THEN** scripts see a `Mage`, and reading the global as `Player` gives the same object

#### Scenario: An object shown another way
- **WHEN** a script holds a `Player` in a userdata that no binding of the class made
- **THEN** it doesn't convert to `Player`
