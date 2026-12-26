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

### Requirement: Traversal of a weak table is safe during collection
The system SHALL let a traversal continue correctly when entries are collected while it runs.

#### Scenario: Collection between steps
- **WHEN** a full collection runs between two traversal steps
- **THEN** the traversal finishes without an error and visits every surviving entry once

### Requirement: A weak key's value lives until the key dies
The system SHALL hold the value of an entry with a weak key strongly until the key is collected, as Lua 5.1 does. An entry whose value leads to its own key SHALL stay while the table does. Once a key is collected, its entry SHALL be absent from reads and traversal at once, and a collection the script or host requests SHALL release the entry's value.

#### Scenario: Value refers to key
- **WHEN** a table with mode `k` maps an object to a table containing that object, and nothing else refers to either
- **THEN** the entry survives a full collection

#### Scenario: Cycle through .NET
- **WHEN** the only path from the value back to the key runs through a .NET object in a userdata
- **THEN** the entry survives a full collection

#### Scenario: Value does not refer to key
- **WHEN** nothing but a table with mode `k` refers to a key, its value doesn't lead to it, and the script asks for a collection
- **THEN** the entry is gone, and the value is reclaimed by the next collection if nothing else refers to it

#### Scenario: A value collected during a traversal
- **WHEN** a script traverses a table with mode `kv`, and the current key's value is collected while the key is alive
- **THEN** `next` continues from that key

### Requirement: Weak tables cost the collector linear time
The system SHALL NOT let a script make a garbage collection take more than linear time through weak tables, however their entries lead to one another, and SHALL bound the clean-up a single write does after a collection.

#### Scenario: Chain
- **WHEN** a weak-keyed table holds a chain of entries, each value being the next key, and the first key is alive
- **THEN** a full collection keeps every entry, in time proportional to their number

### Requirement: A finalized userdata leaves weak tables in two steps
The system SHALL remove a userdata with a finalizer from weak values before its finalizer runs, and from weak keys only after it has run, at the next collection that finds the userdata unreachable (§2.10.2). A weak table that only such a userdata leads to SHALL work in its finalizer.

#### Scenario: Key and value
- **WHEN** a userdata with a finalizer is both a key and a value of a table with mode `kv`, and its finalizer runs
- **THEN** the finalizer finds the entry it is the key of, and not the one it is the value of

#### Scenario: After the finalizer
- **WHEN** the finalizer has run and didn't store the userdata, and another collection runs
- **THEN** the entry is gone

#### Scenario: A weak table collected with the userdata
- **WHEN** a finalizer reads and writes a weak table that only its userdata's metatable leads to
- **THEN** the table works as before the collection

#### Scenario: Dead weak tables beside dead userdata
- **WHEN** a script keeps dropping weak tables and userdata with finalizers, and .NET finds some of both in every collection
- **THEN** the memory of the weak tables is freed as the script goes on
