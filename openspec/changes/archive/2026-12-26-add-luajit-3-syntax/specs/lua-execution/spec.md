# Spec Delta

## ADDED Requirements

### Requirement: Bit operators work on 32-bit integers
The system SHALL evaluate `~`, `&`, `|`, `<<`, `>>` and `~>>` on numbers as LuaJIT 2.1 does: each operand is reduced to a signed 32-bit integer as `bit.tobit` does, shift counts use their low five bits, and the result is a signed 32-bit integer. The operators SHALL NOT depend on the `bit` library being open or unchanged.

#### Scenario: Results
- **WHEN** a script evaluates `~0`, `5 ~ 3`, `1 << 33`, `-1 >> 1`, `-1 ~>> 1` and `0xffffffff | 0`
- **THEN** the results are -1, 6, 2, 2147483647, -1 and -1

#### Scenario: Constants and variables agree
- **WHEN** each operator is applied to the same boundary values once as literals and once as locals
- **THEN** the results are equal, and equal to the matching `bit` function's

#### Scenario: Without the library
- **WHEN** a script sets `bit = nil` and evaluates `5 & 4`
- **THEN** the result is 4

#### Scenario: Allocation
- **WHEN** a warm loop applies each operator 10,000 times
- **THEN** `GC.GetAllocatedBytesForCurrentThread` shows zero bytes

### Requirement: Bit operators accept only numbers
The system SHALL raise `attempt to perform arithmetic on` with the name and type of the first operand that is not a number, including a string that would convert to one, and SHALL NOT look up a metamethod, as in LuaJIT 2.1.

#### Scenario: Numeric string
- **WHEN** a script evaluates `s << 1` with a local `s` holding `"3"`
- **THEN** it raises `attempt to perform arithmetic on local 's' (a string value)`

#### Scenario: Metamethod
- **WHEN** a table's metatable has `__band` and a script applies `&` to the table
- **THEN** it raises an error and `__band` is not called
