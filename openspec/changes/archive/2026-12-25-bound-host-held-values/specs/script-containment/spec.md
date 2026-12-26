## MODIFIED Requirements

### Requirement: Memory an engine's scripts hold is budgeted
The system SHALL charge the storage that scripts make an engine allocate against a budget the host sets, and raise a catchable "not enough memory" error instead of allocating past it. What scripts can no longer reach SHALL NOT count, except what a weak table holds for a key .NET has not yet collected, and what scripts gave to the host. The engine MAY hold up to an eighth more than the budget before it notices. Memory that scripts have dropped and .NET has not collected is outside the budget.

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
- **THEN** the full collections the engine forces stay in proportion to the memory charged and the refusals, and a host's count hook sees the work

#### Scenario: Recovery
- **WHEN** the host clears the global that holds the memory after a refusal
- **THEN** later scripts run normally

#### Scenario: Refused table operation
- **WHEN** `table.insert`, or `setmetatable` with a different `__mode`, runs out of memory
- **THEN** it raises "not enough memory" and the table holds what it held before

#### Scenario: Nested readers
- **WHEN** a `load` reader calls `load` again, each giving a large first piece
- **THEN** the nesting stops with "not enough memory" within the budget

#### Scenario: Dropped engine
- **WHEN** the host drops an engine that hit its budget and runs a collection
- **THEN** the managed heap returns to within a fixed bound of its size before the engine was created

## ADDED Requirements

### Requirement: Values given to the host are budgeted
The system SHALL count the Lua values, bound objects, and strings and collections of 256 bytes or more that a conversion of a script's value gives to the host against the engine's memory budget for as long as the host keeps them. Before it refuses a script for what the host may have dropped, it SHALL have .NET collect young objects, and everything if it hasn't since a sixteenth of the limit was charged, unless the host lets scripts cause no collection.

#### Scenario: Chain through a property
- **WHEN** a script assigns `{ prev = h.leader, pad = pad }` to the `LuaTable` property `h.leader` without end
- **THEN** it gets a catchable "not enough memory"

#### Scenario: Method that keeps its argument
- **WHEN** a script passes tables or long strings without end to a method that stores them
- **THEN** it gets a catchable "not enough memory"

#### Scenario: Copy that doesn't fit
- **WHEN** a script assigns a string to a property and the copy would pass the limit
- **THEN** it gets a catchable "not enough memory", and the property holds what it held before

#### Scenario: Copies in many objects
- **WHEN** a script assigns one long string or large table to the properties of many host objects, each of which gets a copy
- **THEN** the copies count, and it gets a catchable "not enough memory"

#### Scenario: Values the host drops
- **WHEN** a script passes many times its budget in new tables or strings to a host that keeps none, or only the last
- **THEN** the script can go on

#### Scenario: Weak keys in a table the host holds
- **WHEN** a script assigns a table with weak keys to a property and fills it with large values whose keys it keeps
- **THEN** the values count, and it gets a catchable "not enough memory"

#### Scenario: Little room left
- **WHEN** a script really holds nine tenths of its limit and passes new tables without end to a host that keeps none
- **THEN** the script can go on

#### Scenario: Load after garbage
- **WHEN** a refused conversion has left garbage that fills the budget, and the host loads another chunk
- **THEN** the chunk loads
