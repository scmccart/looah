# script-containment Specification

## Purpose

Defines the limits that stop an untrusted script from ending the process that hosts it, and how they appear to the script and the host.

## Requirements

### Requirement: Runaway recursion is a Lua error
The system SHALL limit the depth of Lua calls to a number the host can set, and raise a catchable "stack overflow" error beyond it.

#### Scenario: Unbounded recursion
- **WHEN** a function calls itself without end, on a .NET thread with a 256 KB stack
- **THEN** a "stack overflow" error is raised and the engine stays usable

#### Scenario: Deep but finite recursion
- **WHEN** a function recurses 150,000 levels under the default limit
- **THEN** it completes

#### Scenario: Recursion through a metamethod
- **WHEN** an `__index` function reads the same missing key again without end
- **THEN** a "stack overflow" error is raised and the engine stays usable

### Requirement: Nesting between .NET and Lua is limited
The system SHALL limit how deeply .NET and Lua calls nest inside each other, and raise a catchable "C stack overflow" error beyond it.

#### Scenario: Mutual callbacks
- **WHEN** a host function and a Lua function call each other without end
- **THEN** the error is raised before the .NET stack runs out

### Requirement: Argument and result counts are limited
The system SHALL raise a catchable error when a call would pass or return more values than the stack limit allows.

#### Scenario: Huge argument list
- **WHEN** a call would pass 100 million values to a function
- **THEN** a "stack overflow" error is raised without allocating space for them

### Requirement: Scripts cannot change limits
The system SHALL let only the host set limits.

#### Scenario: Script access
- **WHEN** a test walks every value a script can reach from its globals
- **THEN** it finds nothing that reads or changes the engine's limits

### Requirement: One library call is bounded
The system SHALL bound the memory, .NET stack and work that one call of a standard library function can use, raising a catchable Lua error at the bound, so that a script can't stall or exhaust the host inside a call the interpreter doesn't see.

#### Scenario: Pattern that never finishes
- **WHEN** a script runs a pattern match that would backtrack exponentially
- **THEN** a "pattern too complex" error is raised and the engine stays usable

#### Scenario: Result past the limit
- **WHEN** a script asks a library function for a string longer than the engine's string limit
- **THEN** a "string length overflow" error is raised before the memory is allocated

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

### Requirement: Colliding keys cannot make work quadratic
The system SHALL bound the keys compared to insert, look up or step past any one key, whatever keys a script crafts, in ordinary and weak tables, in the engine's own string and shape structures, and while compiling. Table traversal order SHALL stay the same in every process for the same operations, for attacked tables too, unless the engine has reached its limits on shared table layouts (D-082).

#### Scenario: Crafted keys
- **WHEN** a script inserts 100,000 string or number keys built to share one hash under the fixed hash, looks each up and traverses the table
- **THEN** no single step compares more than a small fixed number of keys

#### Scenario: Weak tables
- **WHEN** a script fills a weak table with keys built to hash near one another
- **THEN** no single step compares more than a small fixed number of keys

#### Scenario: Crafted names and constants
- **WHEN** a script passes `load` a chunk with tens of thousands of names or constants built to collide
- **THEN** compiling compares no more of them for each, on average, than for ordinary names, and later strings of other scripts take no more comparisons than before

#### Scenario: Deterministic order
- **WHEN** two processes run a script that builds a table and traverses it, with ordinary keys or with crafted ones
- **THEN** both visit the keys in the same order

### Requirement: Replacing keys cannot make every insert a rehash
The system SHALL resize a table's hash part so that adding and removing keys in turn costs a bounded amount of work per operation on average, whatever the table's size.

#### Scenario: One key replaced in a full table
- **WHEN** a script holds 65,535 keys and repeatedly removes one and adds a new one
- **THEN** the slots visited by rehashes stay in proportion to the number of inserts

#### Scenario: A few keys replaced beside a large array
- **WHEN** a table holds an array of 2^20 items and two other keys, which a script replaces over and over
- **THEN** the slots visited by rehashes stay under a fixed number per write

#### Scenario: An array around half full
- **WHEN** a script removes and adds items so that a table's array part shrinks and grows in turn
- **THEN** the slots visited by rehashes stay under a fixed number per write

#### Scenario: Tables that only grow
- **WHEN** a script starts with an empty table and only adds keys to it
- **THEN** its parts have the sizes Lua 5.1 gives them

### Requirement: Bound objects count against the memory budget
The system SHALL charge the userdata of .NET objects, and what keeps their identity, to the engine's memory budget, and SHALL let both go once scripts have dropped them.

#### Scenario: Hoarding objects
- **WHEN** a script keeps every object a host function gives it, without end
- **THEN** it gets a catchable "not enough memory"

#### Scenario: Dropping objects
- **WHEN** a script calls such a function repeatedly and drops the results
- **THEN** it can go on, and the engine's measured memory stays bounded

### Requirement: Converting a script's table is bounded
The system SHALL bound the depth and the number of entries of one conversion of a script's table, and SHALL raise a Lua error beyond them.

#### Scenario: Cyclic table
- **WHEN** a script passes a table that contains itself where nested tables are expected
- **THEN** it gets an error, and the process goes on

#### Scenario: Exponential table
- **WHEN** each of 100 nested tables has the next one twice
- **THEN** the conversion ends with an error after a bounded number of entries

#### Scenario: Sparse table
- **WHEN** a script passes a table with few entries whose length is enormous where a list is expected
- **THEN** it gets an error, and no storage of that length is allocated

#### Scenario: Large empty table
- **WHEN** a list has one table with a million empty slots many times over
- **THEN** the conversion ends with an error after visiting a bounded number of slots

#### Scenario: Memory limit
- **WHEN** a small table would convert to objects larger in all than the memory limit
- **THEN** the conversion fails before it has made that much

#### Scenario: Colliding keys
- **WHEN** a script fills a table with numbers whose .NET hashes are equal and it converts to a dictionary
- **THEN** the dictionary hashes them differently

### Requirement: What scripts add to a host's collections is budgeted
The system SHALL count what scripts add to a host's collection through a view against the engine's memory budget for as long as the collection lives and holds it, and a collection made from a script's table for as long as it lives. It SHALL refuse Lua strings and objects in a collection where it can't count them.

#### Scenario: Endless appending
- **WHEN** a script appends numbers, long strings or tables to a list view without end
- **THEN** it gets a catchable "not enough memory", and the list holds what it held before that append

#### Scenario: A queue the host drains
- **WHEN** a script appends many times its budget in all, and the host clears the list between calls
- **THEN** the script can go on

#### Scenario: Collection dropped
- **WHEN** the host drops collections that scripts filled, many times the budget in all
- **THEN** the script can go on

#### Scenario: Collections kept through their views
- **WHEN** a script assigns new tables to a view property without end, and keeps the view it reads back each time
- **THEN** it gets a catchable "not enough memory"

#### Scenario: Small elements after large ones
- **WHEN** a script adds large elements, and replaces small ones many times after each
- **THEN** it gets a catchable "not enough memory" when the large ones reach the limit

#### Scenario: Text of any language
- **WHEN** a script replaces a string that isn't ASCII many times its budget in all
- **THEN** it can go on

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

### Requirement: Running time can be limited
The system SHALL let a host set how long scripts may run each time the host calls into the engine, on a clock of its choice, and SHALL stop a script that runs longer in a way that no script can catch. The limit SHALL hold in coroutines, scheduled jobs, handlers and finalizers, and SHALL be off by default. It is passed by at most the time that 1,000 instructions, with the library calls among them, take.

#### Scenario: Endless loop
- **WHEN** a script runs `while true do pcall(function() while true do end end) end` under a limit of 50 ms
- **THEN** the host's call throws `LuaTimeLimitException`, and the engine stays usable

#### Scenario: Each call from the host
- **WHEN** a host makes ten calls that each take more than half of the limit
- **THEN** none is stopped

#### Scenario: A script can't renew its time
- **WHEN** a script calls again and again a .NET function that calls back into the engine
- **THEN** the time of those calls is the script's, and it is stopped
