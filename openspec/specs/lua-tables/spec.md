# lua-tables Specification

## Purpose

Defines how Lua tables store, measure and enumerate entries without metatables involved, for scripts and for hosts that build or read tables from .NET.

## Requirements

### Requirement: Any value except nil and NaN is a key
The system SHALL accept any other value as a key. Writing with a nil or NaN key SHALL raise PUC-Rio's error, and reading with one SHALL give nil (§2.2, §2.8).

#### Scenario: Invalid keys
- **WHEN** a value is stored under nil, then under NaN
- **THEN** the errors are "table index is nil" and "table index is NaN"

#### Scenario: Equal number keys
- **WHEN** a value is stored under `3.0` or `-0`
- **THEN** it is found under `3` or `0`

### Requirement: Storing nil removes an entry
The system SHALL treat a key whose value is nil as absent.

#### Scenario: Removal
- **WHEN** nil is stored under an existing key
- **THEN** reading the key gives nil and traversal doesn't visit it

### Requirement: Length is a border, chosen as PUC-Rio does
The system SHALL give a length `n` where `t[n]` is non-nil and `t[n+1]` is nil, or 0 (§2.5.5). For tables built by the same operations it SHALL choose the border PUC-Rio 5.1.5 chooses in the recorded cases.

#### Scenario: Sequence
- **WHEN** a table holds values at 1 to 1000 only
- **THEN** its length is 1000

#### Scenario: Holes
- **WHEN** the 20 recorded border cases, such as `{1, 2, nil, 4}`, are run
- **THEN** each length equals the recorded one

### Requirement: Traversal visits each entry once
The system SHALL visit every entry exactly once, in the same order each time while the table is unchanged, and SHALL allow existing entries to be changed or removed during traversal (§5.1 `next`).

#### Scenario: Clearing during traversal
- **WHEN** a traversal sets every visited key to nil
- **THEN** every original key is visited once and the table ends empty

#### Scenario: Unknown key
- **WHEN** traversal continues from a key that was never in the table
- **THEN** the error is "invalid key to 'next'"

### Requirement: Traversal order is reproducible
The system SHALL give the same traversal order in every run for tables built by the same operations with number, string and boolean keys.

#### Scenario: Repeated runs
- **WHEN** the same script builds and traverses such a table in two processes
- **THEN** the order is the same

### Requirement: Hosts can presize and enumerate tables
The system SHALL let a host create a table with expected array and record sizes and enumerate it, without allocating per entry.

#### Scenario: Presized array
- **WHEN** a host creates a table for 1000 array items and stores them in order
- **THEN** nothing is allocated after creation

### Requirement: Small records are compact
The system SHALL store a table with three string keys in at most 176 bytes.

#### Scenario: Record size
- **WHEN** a million tables `{x=…, y=…, z=…}` are created with number values
- **THEN** each accounts for at most 176 bytes

### Requirement: Scripts cannot grow shared table data without bound
The system SHALL limit the memory an engine keeps for describing record layouts, whatever keys scripts use, without changing behaviour once the limit is reached.

#### Scenario: Many distinct layouts
- **WHEN** a script creates and drops a million records with different key names
- **THEN** the engine's memory returns to within a fixed bound of its starting size, and every record behaved correctly
