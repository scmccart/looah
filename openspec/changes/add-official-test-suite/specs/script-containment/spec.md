# Spec Delta

## ADDED Requirements

### Requirement: Memory an engine's scripts hold is budgeted
The system SHALL charge the storage that scripts make an engine allocate against a budget the host sets, and raise a catchable "not enough memory" error instead of allocating past it, so that no script can exhaust the host's memory.

#### Scenario: Huge array
- **WHEN** a script appends numbers to a table in an endless loop under a 64 MB budget
- **THEN** a "not enough memory" error is raised, `pcall` catches it, and the engine runs further scripts normally

#### Scenario: Many small objects
- **WHEN** a script creates 10 million small tables and keeps them in a list under a 64 MB budget
- **THEN** the error is raised before the process's managed heap grows past the budget plus a fixed overhead

#### Scenario: Strings and coroutines
- **WHEN** scripts build strings by concatenation, `string.rep` and `gsub`, or create a million coroutines with grown stacks, each under a 64 MB budget
- **THEN** each ends with that error and the engine stays usable

#### Scenario: Dropped engine
- **WHEN** the host drops an engine that hit its budget and runs a collection
- **THEN** the managed heap returns to within a fixed bound of its size before the engine was created

### Requirement: Colliding string keys cannot make table work quadratic
The system SHALL bound the work of inserting and looking up string keys crafted to collide, while keeping table traversal order deterministic for engines created with the same options.

#### Scenario: Crafted keys
- **WHEN** a script inserts 100,000 string keys built to share one hash chain under the fixed seed, and looks each up
- **THEN** the time is within a small factor of the same work with random keys

#### Scenario: Deterministic order
- **WHEN** two processes run a script that builds a table with ordinary string keys and traverses it, with the same engine options
- **THEN** both visit the keys in the same order
