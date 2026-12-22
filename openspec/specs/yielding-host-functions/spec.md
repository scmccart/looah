# yielding-host-functions Specification

## Purpose

Defines how a .NET function can suspend the Lua coroutine that called it and continue later, so hosts can offer waiting operations that read like ordinary calls.

## Requirements

### Requirement: A host function can yield and continue
The system SHALL let a .NET function yield values from the calling coroutine and name code to continue with, which receives the values of the next resume and its own saved state.

#### Scenario: Waiting for a value
- **WHEN** a host function yields a request, and the host later resumes the coroutine with an answer
- **THEN** the Lua call returns what the continuation returns for that answer

#### Scenario: Yielding repeatedly
- **WHEN** a continuation yields again
- **THEN** the coroutine suspends again and the next resume runs the next continuation

### Requirement: Protected calls cover continuations
The system SHALL let `pcall` call a yielding host function directly, and SHALL catch an error or exception from its continuation.

#### Scenario: Continuation throws
- **WHEN** `pcall(fetch)` is called, `fetch` yields, and its continuation throws after the resume
- **THEN** `pcall` returns false and the error

### Requirement: Functions that don't yield allocate nothing
The system SHALL call a host function that doesn't yield without allocating, whether or not it could have yielded.

#### Scenario: Plain callback
- **WHEN** a host function that doesn't yield is called 100,000 times inside a coroutine
- **THEN** no bytes are allocated

### Requirement: Yielding outside a coroutine is a Lua error
The system SHALL raise a catchable error when a host function yields outside a coroutine.

#### Scenario: Called from the main thread
- **WHEN** a script calls a yielding host function outside a coroutine
- **THEN** the error is "attempt to yield across a .NET call boundary"
