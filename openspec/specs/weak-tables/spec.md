# weak-tables Specification

## Purpose

Defines how tables with weak keys or values let their entries be collected, so scripts can build caches and attach data to objects without leaking them.

## Requirements

### Requirement: Weakness follows the metatable's mode
The system SHALL make a table's keys weak when its metatable's `__mode` contains `k` and its values weak when it contains `v`, read when the metatable is set (§2.10.2).

#### Scenario: Weak values
- **WHEN** a table with mode `v` holds the only reference to another table and a full collection runs
- **THEN** the entry is gone from reads and traversal

#### Scenario: Setting the mode on an existing table
- **WHEN** a metatable with mode `k` is set on a table that already has entries
- **THEN** the existing entries become weak

### Requirement: Only objects are collected from weak tables
The system SHALL remove entries only for tables, functions, threads and userdata. Strings, numbers and booleans SHALL count as values, not objects.

#### Scenario: String key
- **WHEN** a table with mode `k` has a string key nothing else refers to
- **THEN** the entry survives collection

### Requirement: Weak keys do not keep their values alive
The system SHALL let an entry with a weak key be collected even when its value refers to the key.

#### Scenario: Value refers to key
- **WHEN** a table with mode `k` maps an object to a table containing that object, and nothing else refers to either
- **THEN** a full collection removes the entry

#### Scenario: Cycle through .NET
- **WHEN** the only path back to the key runs through a .NET object in a userdata
- **THEN** a full collection still removes the entry

### Requirement: Traversal of a weak table is safe during collection
The system SHALL let a traversal continue correctly when entries are collected while it runs.

#### Scenario: Collection between steps
- **WHEN** a full collection runs between two traversal steps
- **THEN** the traversal finishes without an error and visits every surviving entry once
