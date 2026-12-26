# userdata-finalizers Specification

## Purpose

Which userdata have their `__gc` metamethod run, when and on which thread it runs, where its errors go, and how userdata that wait for it are kept within the engine's memory limit.

## Requirements

### Requirement: A userdata's finalizer runs once it is garbage
The system SHALL call the `__gc` metamethod of a userdata with the userdata as its argument, at most once, after .NET has collected it (§2.10.1). The userdata's metatable SHALL have had a `__gc` when the userdata got it, or the userdata SHALL be one that `newproxy` made with a metatable. The handler SHALL be the one the metatable has when it is to run.

#### Scenario: A proxy's handler
- **WHEN** a script sets `__gc` in the metatable of `newproxy(true)`, drops the proxy and calls `collectgarbage()`
- **THEN** the handler has run when `collectgarbage` returns, and a second `collectgarbage()` doesn't run it again

#### Scenario: Order
- **WHEN** several proxies are collected together
- **THEN** their handlers run in the reverse order of their creation

#### Scenario: Brought back
- **WHEN** a handler stores its userdata in a global
- **THEN** the userdata and what it leads to can be used as before, and its handler doesn't run again

#### Scenario: Handler taken away
- **WHEN** `__gc` is removed from the metatable before the userdata is collected
- **THEN** nothing runs

### Requirement: Finalizers run on the engine's thread
The system SHALL run handlers only on the thread that uses the engine: in `collectgarbage`, in the host's calls of `Collect`, `RunFinalizers` and the scheduler's `Tick` and `RunPending`, and, while others wait, when a script makes a userdata with a finalizer or its memory is measured.

#### Scenario: Collected between calls
- **WHEN** .NET collects a userdata while no script runs
- **THEN** its handler runs in the host's next `RunFinalizers` or `Tick`, and not before

#### Scenario: A script that makes many
- **WHEN** a script makes and drops proxies in a loop, and .NET collects some of them
- **THEN** their handlers run while the loop goes on

#### Scenario: Handlers that make more
- **WHEN** each handler makes another userdata with the same handler
- **THEN** each call that runs handlers still ends

#### Scenario: Instruction budget
- **WHEN** a handler never ends, and the host has set a count hook that raises an error
- **THEN** the hook ends the handler

#### Scenario: Disposed engine
- **WHEN** the host disposes the engine
- **THEN** no handler runs, then or later

### Requirement: A finalizer's error has a place to go
The system SHALL raise an error of a handler that `collectgarbage` runs in the caller of `collectgarbage`. Any other handler's error SHALL go to `HandlerError` if the host set it, after which the other handlers run, and otherwise to the code that caused the handler to run. After an error, handlers that haven't run SHALL stay queued.

#### Scenario: Caught by a script
- **WHEN** a handler raises an error in `pcall(collectgarbage)`
- **THEN** `pcall` returns false and the error

#### Scenario: Reported to the host
- **WHEN** the first of two handlers raises an error in `RunFinalizers`, and the host set `HandlerError`
- **THEN** the option gets the error, and the second handler runs

### Requirement: Finalizers keep the memory limit
The system SHALL NOT count userdata that wait for their handler against the engine's memory limit, as it doesn't count other garbage, but SHALL bound what handlers and scripts add to those that wait, or pass on from one to the next.

#### Scenario: Large tables wait
- **WHEN** a script drops proxies whose metatables hold large tables, many times the limit in all
- **THEN** it isn't refused memory

#### Scenario: A handler that drops without end
- **WHEN** a handler makes and drops such proxies in an endless loop, and .NET collects them
- **THEN** it is refused memory once they reach a few times the limit

#### Scenario: A handler that fills the others
- **WHEN** a handler gets the userdata that wait from a table with weak keys, and stores a large table in the metatable of each
- **THEN** it is refused memory once it has added a few times the limit

#### Scenario: Data passed on
- **WHEN** each handler moves what its userdata leads to on to a new userdata and drops that, while the script adds more
- **THEN** the script is refused memory, and what the engine holds stays within a few times the limit

#### Scenario: Data passed on by a handler that exits
- **WHEN** such a handler ends with `os.exit`, and the script calls what runs it in `pcall`
- **THEN** the exit reaches the host, and what the engine holds stays within a few times the limit

#### Scenario: Garbage found late
- **WHEN** .NET finds dropped userdata only while handlers run, and those lead to more than the limit
- **THEN** no handler is refused memory because of it
