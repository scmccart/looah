# Spec Delta

## ADDED Requirements

### Requirement: Memory an engine's scripts hold is budgeted
The system SHALL charge the storage that scripts make an engine allocate against a budget the host sets, and raise a catchable "not enough memory" error instead of allocating past it. What scripts can no longer reach SHALL NOT count, except what a weak table holds for a key .NET has not yet collected. The engine MAY hold up to an eighth more than the budget before it notices. Memory that scripts have dropped and .NET has not collected is outside the budget.

#### Scenario: Huge array
- **WHEN** a script appends numbers to a table in an endless loop under a small budget
- **THEN** a "not enough memory" error is raised, `pcall` catches it, and the engine runs further scripts normally

#### Scenario: Many small objects
- **WHEN** a script creates small tables without end and keeps them in a list under a small budget
- **THEN** the error is raised before the engine holds more than the budget and an eighth of it

#### Scenario: Strings and coroutines
- **WHEN** scripts build strings by concatenation, `string.rep` and `gsub`, or create coroutines with grown stacks, without end, each under a small budget
- **THEN** each ends with that error and the engine stays usable

#### Scenario: High churn
- **WHEN** a script allocates many times its budget and drops it, including as values of a weak-keyed table whose keys it drops
- **THEN** it runs to its end

#### Scenario: Weak values that keep their own keys
- **WHEN** a script fills a weak-keyed table with values that lead to their own keys
- **THEN** the error is raised

#### Scenario: Retrying at the limit
- **WHEN** a script catches the error and tries again without end
- **THEN** the collections the engine forces stay in proportion to the memory charged, and a host's count hook sees the work

#### Scenario: Recovery
- **WHEN** the host clears the global that holds the memory after a refusal
- **THEN** later scripts run normally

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
