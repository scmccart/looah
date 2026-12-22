# metatables Specification

## Purpose

Defines which operations consult metatables and how metamethods are chosen and called, so that Lua class systems, proxies and userdata behave as they do in Lua 5.1.

## Requirements

### Requirement: Every Lua 5.1 metamethod is honoured
The system SHALL call the metamethods of manual §2.8 for arithmetic, `__concat`, `__len`, `__eq`, `__lt`, `__le`, `__index`, `__newindex` and `__call`, with the operands in their original order.

#### Scenario: Operand order
- **WHEN** `1 .. t` is evaluated and `t` has a `__concat` metamethod
- **THEN** it is called with `1` and `t` in that order

#### Scenario: Length of a table
- **WHEN** `#t` is evaluated and `t` is a table with a `__len` metamethod
- **THEN** the metamethod isn't called, because Lua 5.1 uses `__len` only for other types

### Requirement: Index chains follow tables and functions
The system SHALL follow `__index` and `__newindex` through tables, repeating the lookup on each, and SHALL call them when they are functions.

#### Scenario: Two-level class
- **WHEN** a method is found through an `__index` table's own `__index` table
- **THEN** the call receives the original object as `self`

#### Scenario: Endless chain
- **WHEN** a table is its own `__index` and a missing key is read
- **THEN** the error is "loop in gettable"

### Requirement: Comparison metamethods need agreement
The system SHALL use `__eq`, `__lt` and `__le` only when both operands have the same type and the same metamethod, and SHALL use `not (b < a)` for `a <= b` when `__le` is missing.

#### Scenario: Different equality functions
- **WHEN** two tables with different `__eq` functions are compared
- **THEN** the result is false and neither function is called

#### Scenario: Less-or-equal from less-than
- **WHEN** both operands share an `__lt` that returns false and have no `__le`
- **THEN** `a <= b` is true

### Requirement: Metamethod changes take effect at once
The system SHALL use the metatable's current contents for each operation, however it was changed.

#### Scenario: Method added later
- **WHEN** `__index` is added to a metatable after its object has already been read
- **THEN** the next read uses it

### Requirement: Values of every type can have a metatable
The system SHALL let the host set one metatable shared by all values of a type other than table and userdata, and one for each userdata.

#### Scenario: Indexing a string
- **WHEN** the host sets a string metatable whose `__index` is a table with a function `len`
- **THEN** `("abc"):len()` calls that function with `"abc"`
