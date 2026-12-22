# table-library Specification

## Purpose

Defines Lua 5.1's `table` library (manual §5.5) as looah provides it, with the compatibility functions PUC-Rio 5.1.5 builds by default and its results, orders and messages.

## Requirements

### Requirement: The table functions are available
The system SHALL provide `table.concat`, `insert`, `maxn`, `remove` and `sort` as manual §5.5 describes them, and `foreach`, `foreachi`, `getn` and `setn` as PUC-Rio 5.1.5 builds them by default, once the host opens the table library, and SHALL include it in the safe set.

#### Scenario: Reference corpus
- **WHEN** the conformance scripts under `tests/conformance/table` run
- **THEN** their output equals PUC-Rio 5.1.5's recorded output

#### Scenario: Compatibility functions
- **WHEN** a script calls `table.getn({1, 2, 3})` and `table.foreach({1}, function(k, v) return "stop" end)`
- **THEN** they return 3 and `stop`

#### Scenario: setn
- **WHEN** a script calls `table.setn({}, 1)`
- **THEN** the error message is `'setn' is obsolete`

### Requirement: Table functions use raw access
The system SHALL read and write table elements without `__index` or `__newindex`, and take lengths without `__len`, as PUC-Rio 5.1.5 does.

#### Scenario: concat ignores __index
- **WHEN** `table.concat(t, ",", 1, 2)` is called on an empty table whose `__index` returns a number for every key
- **THEN** the error message is `invalid value (nil) at index 1 in table for 'concat'`

#### Scenario: getn ignores __len
- **WHEN** `table.getn` is called on an empty table whose metatable has `__len`
- **THEN** it returns 0

### Requirement: insert and remove follow 5.1.5 at the edges
The system SHALL make `insert` past the border write the element without moving others, `remove` outside `1..#t` return nothing, and `insert` with a wrong argument count raise "wrong number of arguments to 'insert'".

#### Scenario: Insert past the border
- **WHEN** a script calls `table.insert(t, 10, 9)` on `t = {5, 3, 1}`
- **THEN** `t[10]` is 9 and `#t` is 3

#### Scenario: Remove from an empty table
- **WHEN** a script calls `select("#", table.remove({}))`
- **THEN** the result is 0

### Requirement: sort orders as PUC-Rio's quicksort does
The system SHALL sort with the same sequence of comparisons and swaps as PUC-Rio 5.1.5, so that the final order, including the order of equal elements, and the comparator's calls are the same, and SHALL raise "invalid order function for sorting" where it does.

#### Scenario: Ties
- **WHEN** a script sorts 1,000 records by a field with only ten distinct values and prints them
- **THEN** the output equals PUC-Rio 5.1.5's recorded output

#### Scenario: Inconsistent comparator
- **WHEN** a script calls `table.sort({1, 2, 3, 4, 5}, function(a, b) return true end)`
- **THEN** the error message is `invalid order function for sorting`

#### Scenario: Mixed types
- **WHEN** a script calls `table.sort({1, "x"})`
- **THEN** the error message is `attempt to compare string with number`

### Requirement: sort survives a hostile comparator
The system SHALL NOT read or write outside `1..n` whatever the comparator returns or does to the table, and SHALL leave the table holding the same elements after a comparator raises an error.

#### Scenario: Error in the comparator
- **WHEN** a comparator raises an error part-way through sorting 100 distinct numbers
- **THEN** `pcall` returns false and the comparator's error, and the table still holds the same 100 numbers

#### Scenario: Comparator that changes the table
- **WHEN** a comparator sets random elements of the table to nil while it sorts
- **THEN** the sort ends with a result or a Lua error, and the engine stays usable

### Requirement: Comparators and iteration functions cannot yield
The system SHALL raise "attempt to yield across a .NET call boundary" when a `sort` comparator or a `foreach` or `foreachi` function yields, as PUC-Rio 5.1 and LuaJIT 2.1 refuse it too.

#### Scenario: Yield in a comparator
- **WHEN** a coroutine sorts with a comparator that calls `coroutine.yield`
- **THEN** the sort raises that error, which `pcall` inside the coroutine catches

### Requirement: concat checks its result before building it
The system SHALL raise "string length overflow" before allocating when the joined result would pass the engine's string limit.

#### Scenario: Huge join
- **WHEN** a script joins 10,000 references to one 1 MB string under a 256 MB limit
- **THEN** the error is raised and the engine stays usable

### Requirement: Common table calls allocate nothing in steady state
The system SHALL NOT allocate on a warm engine for `insert` and `remove` within presized storage, `getn`, `maxn`, and `sort` without a comparator over numbers or strings.

#### Scenario: Warm calls
- **WHEN** each of those calls runs 10,000 times after warm-up
- **THEN** `GC.GetAllocatedBytesForCurrentThread` shows zero bytes
