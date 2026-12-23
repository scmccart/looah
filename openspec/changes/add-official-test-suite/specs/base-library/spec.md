# Spec Delta

## MODIFIED Requirements

### Requirement: The basic functions are available
The system SHALL provide `_G`, `_VERSION`, `assert`, `collectgarbage`, `error`, `gcinfo`, `getmetatable`, `ipairs`, `load`, `loadstring`, `newproxy`, `next`, `pairs`, `pcall`, `print`, `rawequal`, `rawget`, `rawset`, `select`, `setmetatable`, `tonumber`, `tostring`, `type`, `unpack` and `xpcall` as manual §5.1 describes them (`gcinfo` and `newproxy`, which it doesn't mention, as PUC-Rio 5.1.5 does), and `getfenv` and `setfenv` in a library of their own.

#### Scenario: Version
- **WHEN** a script reads `_VERSION`
- **THEN** it is `Lua 5.1`

#### Scenario: Reference corpus
- **WHEN** the conformance scripts for each function run
- **THEN** their output equals PUC-Rio 5.1.5's recorded output

#### Scenario: Proxies
- **WHEN** a script calls `newproxy(true)` and passes the result to `newproxy`
- **THEN** both proxies are userdata sharing one new, empty metatable

## ADDED Requirements

### Requirement: A reader's chunk is compiled as it is read
The system SHALL compile the pieces a reader function gives `load` as they arrive, call it no more after the first syntax error, and return nil and the error when the reader raises one, yields or gives something that isn't a string.

#### Scenario: Early syntax error
- **WHEN** `load` is given a reader that returns `*a = 123` one byte at a time
- **THEN** it returns nil and a message after two calls of the reader

#### Scenario: Yield in the reader
- **WHEN** a reader called by `load` in a coroutine yields
- **THEN** `load` returns nil and an error about yielding across a call boundary, and the coroutine goes on
