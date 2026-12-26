# table-views Specification

## Purpose

Defines how a host reads and writes a Lua table through a generated .NET type, what a missing or wrong entry gives, and which types can be such a view.

## Requirements

### Requirement: Typed live access to a table
The system SHALL generate, for a partial struct or class marked `[LuaTableView]`, the partial properties it declares, each reading and writing one entry of a Lua table without metamethods.

#### Scenario: Reading and writing
- **WHEN** a host reads `view.Level` and then sets it to 8
- **THEN** it gets the table's `level` as a number, and a script then reads 8 there

#### Scenario: A script changes the table
- **WHEN** a script changes an entry after the view was made
- **THEN** the property's next read gives the new value

#### Scenario: Names
- **WHEN** a property is marked `[LuaMember("hp")]`
- **THEN** its entry is `hp`, and the others are named by the assembly's policy

#### Scenario: No allocation
- **WHEN** a host reads and writes numbers through a struct view, or reads a nested struct view
- **THEN** nothing is allocated

### Requirement: Missing and wrong entries
The system SHALL give null for a missing entry whose property can be null, and otherwise throw a `LuaException` that names the view and the entry.

#### Scenario: Missing and nullable
- **WHEN** the table lacks `title` and the host reads `string? Title`
- **THEN** it gets null

#### Scenario: Wrong type
- **WHEN** `level` is a string that isn't a number and the host reads `int Level`
- **THEN** it gets a `LuaException` that names the view, `level` and what was expected

#### Scenario: Inside a script's call
- **WHEN** that read happens in a .NET method a script called through `pcall`
- **THEN** the script gets the message as an error

#### Scenario: Setting null
- **WHEN** a host sets a property to null
- **THEN** the table no longer has the entry

#### Scenario: No table
- **WHEN** a host reads a property of `default(PlayerView)`
- **THEN** it gets an `InvalidOperationException`

### Requirement: Views convert
The system SHALL convert a view to the table it is over, and any table to a view, wherever generated conversions are used and in typed calls it is registered for.

#### Scenario: Nested view
- **WHEN** a view has a property whose type is another view and the host changes an entry through that
- **THEN** the nested table is changed

#### Scenario: Parameter and result
- **WHEN** a script passes a table to a bound method that takes a view and returns it
- **THEN** it gets the same table back

#### Scenario: Left out of a shape
- **WHEN** a script's table lacks the entry of a `[LuaTable]` type's member whose type is a struct view
- **THEN** the conversion fails with an error that names the entry

#### Scenario: Another engine
- **WHEN** a host gives a view to an engine other than the table's
- **THEN** it gets an `InvalidOperationException`

#### Scenario: Memory limit
- **WHEN** a script adds tables to a host's list of struct views under a memory limit
- **THEN** it can't keep more than the limit allows

### Requirement: What can't be a view is a build error
The system SHALL report a type or property it can't generate as a build error at its place.

#### Scenario: Type isn't partial
- **WHEN** a type marked `[LuaTableView]` isn't partial
- **THEN** the build fails with an error at the type

#### Scenario: Record
- **WHEN** a record is marked `[LuaTableView]`
- **THEN** the build fails with an error at the type, as its `ToString` would read a table that a script can make cyclic

#### Scenario: Property without a conversion
- **WHEN** a partial property's type has no Lua conversion
- **THEN** the build fails with one error, at the property
