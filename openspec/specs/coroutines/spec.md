# coroutines Specification

## Purpose

Defines coroutines as scripts and hosts see them: how they start, suspend, resume, end and fail, and where they may suspend.

## Requirements

### Requirement: The coroutine library follows Lua 5.1
The system SHALL provide `coroutine.create`, `resume`, `running`, `status`, `wrap` and `yield` as manual §5.2 describes them.

#### Scenario: Passing values
- **WHEN** a coroutine is resumed with values, yields others and returns
- **THEN** each `resume` returns true and the yielded or returned values, and each `yield` returns the values of the next `resume`

#### Scenario: Status
- **WHEN** a coroutine's status is read before it starts, from inside itself, from a coroutine it resumed, and after it ends
- **THEN** the results are `suspended`, `running`, `normal` and `dead`

#### Scenario: Main thread
- **WHEN** `coroutine.running()` is called outside any coroutine
- **THEN** it returns nil

### Requirement: Invalid resumes fail without harm
The system SHALL return false and PUC-Rio's message when a coroutine that is not suspended is resumed.

#### Scenario: Dead and running coroutines
- **WHEN** a dead coroutine is resumed, and a coroutine resumes itself
- **THEN** the messages are "cannot resume dead coroutine" and "cannot resume running coroutine"

### Requirement: Errors end the coroutine
The system SHALL make `resume` return false and the error value when a coroutine fails, and make a function from `wrap` raise it, leaving the coroutine dead.

#### Scenario: Error in a wrapped coroutine
- **WHEN** a wrapped coroutine raises a table as an error
- **THEN** the caller gets the same table as the error

### Requirement: Any Lua code may yield
The system SHALL allow a yield inside `pcall`, `xpcall`, metamethods and `for` iterators, and SHALL finish the interrupted operation when resumed.

#### Scenario: Yield inside a protected call
- **WHEN** a function run by `pcall` yields, is resumed and then raises an error
- **THEN** that `pcall` returns false and the error

#### Scenario: Yield inside a metamethod
- **WHEN** an `__index` function yields, is resumed and returns 9
- **THEN** the index expression that called it evaluates to 9

#### Scenario: Yield inside an iterator
- **WHEN** a `for` loop's iterator function yields
- **THEN** the loop continues with the iterator's results after the resume

### Requirement: Yielding where it is impossible is an error
The system SHALL raise "attempt to yield across a .NET call boundary" when a yield would have to suspend the main thread or a .NET function that is waiting for Lua to return.

#### Scenario: Host function in between
- **WHEN** Lua calls a .NET function that calls Lua, which yields
- **THEN** the error is raised at the yield and can be caught

### Requirement: Coroutines are cheap
The system SHALL run each coroutine without a .NET thread, and allocate nothing for a resume and yield in steady state.

#### Scenario: Many coroutines
- **WHEN** 100,000 simple coroutines are suspended at once
- **THEN** each uses at most 2 KB and the process has no additional threads

### Requirement: Nested resumes are limited
The system SHALL count resumes inside resumes toward the nesting limit.

#### Scenario: Nesting without end
- **WHEN** each coroutine creates and resumes another without end
- **THEN** a "C stack overflow" error is raised and the engine stays usable

### Requirement: Abandoned coroutines can be collected
The system SHALL let a suspended coroutine be collected when nothing refers to it.

#### Scenario: Dropped coroutine
- **WHEN** a script drops the only reference to a suspended coroutine and a full collection runs
- **THEN** objects only its stack referred to are collected

### Requirement: Hosts can drive coroutines
The system SHALL let a host create a coroutine from a function, resume it with values, read what it yielded, and see whether it ended or failed.

#### Scenario: Host resumes each frame
- **WHEN** a host resumes a coroutine once per frame until it ends
- **THEN** it can tell a yield, a completion and an error apart without catching an exception
