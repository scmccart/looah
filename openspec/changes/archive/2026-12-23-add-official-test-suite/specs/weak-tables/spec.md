# Spec Delta

## REMOVED Requirements

### Requirement: Weak keys do not keep their values alive
**Reason**: Lua 5.1 has no ephemerons, and .NET's dependent handles, which they need, let a small script stall the garbage collector for minutes (D-081).
**Migration**: An entry whose value refers to its own key now stays until the script removes it or drops the table, as in PUC-Rio 5.1 and LuaJIT.

## ADDED Requirements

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
