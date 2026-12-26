# Spec

## ADDED Requirements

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
