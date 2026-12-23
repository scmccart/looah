# Spec Delta

## MODIFIED Requirements

### Requirement: Protected calls return status and values
The system SHALL make `pcall` return true and all results, or false and the error value, and `xpcall` pass the error through its handler while the failed calls are still on the stack. As in LuaJIT 2.1, `xpcall(f, handler, ...)` SHALL pass its extra arguments to `f`.

#### Scenario: Non-string error
- **WHEN** `pcall(error, t)` is called with a table `t`
- **THEN** it returns false and the same table

#### Scenario: Arguments to xpcall
- **WHEN** `xpcall(function(a, b) return a + b end, print, 2, 3)` is called
- **THEN** it returns true and 5

### Requirement: Loaded code is always source
The system SHALL compile the text given to `load` and `loadstring`, return nil and a message when it is rejected, and refuse precompiled code. As in LuaJIT 2.1, `load`, `loadstring` and `loadfile` SHALL accept a mode (`"t"`, `"b"` or `"bt"`) and an environment for the loaded function, and `loadstring` SHALL behave as `load` does. As in LuaJIT, they are two functions, so `loadstring == load` is false.

#### Scenario: Syntax error
- **WHEN** `loadstring("x =", "=c")` is called
- **THEN** it returns nil and `c:1: unexpected symbol near '<eof>'`

#### Scenario: Precompiled code
- **WHEN** `loadstring("\27Lua")` is called
- **THEN** it returns nil and a message

#### Scenario: Environment argument
- **WHEN** `load("return x", "=c", "t", {x = 4})` is called and the result is called
- **THEN** it returns 4

#### Scenario: Binary-only mode
- **WHEN** `load("return 1", "=c", "b")` is called
- **THEN** it returns nil and LuaJIT 2.1's message for a text chunk refused by the mode

#### Scenario: Byte-order mark
- **WHEN** `loadstring("\239\187\191return 1")` is called and the result is called
- **THEN** it returns 1
