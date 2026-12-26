# lua-execution Specification

## Purpose

Defines what happens when looah runs a Lua chunk: operators, control flow, function calls, closures and tail calls, as described by the Lua 5.1 manual and PUC-Rio 5.1.5.

## Requirements

### Requirement: Operators follow Lua 5.1
The system SHALL evaluate arithmetic, comparison, logical, concatenation and length operators as in manual §2.5, converting numeric strings in arithmetic and numbers in concatenation.

#### Scenario: Modulo
- **WHEN** `5 % -3`, `-5 % 3` and `5.5 % 2` are evaluated
- **THEN** the results are -1, 1 and 1.5

#### Scenario: Coercion
- **WHEN** `"10" + 5` and `10 .. 20` are evaluated
- **THEN** the results are 15 and `"1020"`

#### Scenario: No coercion in comparison
- **WHEN** `1 == "1"` and `1 < "2"` are evaluated
- **THEN** the first is false and the second raises "attempt to compare number with string"

### Requirement: Calls adjust arguments and results
The system SHALL pad missing arguments with nil, drop extra ones, and expand a call or `...` at the end of a list to all its values and elsewhere to one (§2.5, §2.5.8).

#### Scenario: Expansion position
- **WHEN** `f` returns 1, 2 and `{f(), f()}` is evaluated
- **THEN** the table is `{1, 1, 2}`

#### Scenario: Parentheses
- **WHEN** `(f())` is used at the end of a list
- **THEN** it gives exactly one value

### Requirement: Closures share captured variables
The system SHALL give closures created in the same scope the same variable, and each loop iteration its own (§2.6).

#### Scenario: Loop variables
- **WHEN** closures created in three iterations of a `for` loop return the loop variable
- **THEN** they return three different values

#### Scenario: Distinct closures
- **WHEN** the same function expression is evaluated twice
- **THEN** the two functions aren't equal

### Requirement: Numeric for loops follow PUC-Rio
The system SHALL compute the initial value, limit and step once, require all three to be numbers or numeric strings, and stop when the variable passes the limit (§2.4.5).

#### Scenario: Bad initial value
- **WHEN** `for i = 'a', 2 do end` runs
- **THEN** the error is "'for' initial value must be a number"

#### Scenario: Zero step below the limit
- **WHEN** `for i = 1, 2, 0 do` runs
- **THEN** the body doesn't run, as in PUC-Rio

### Requirement: Tail calls use no stack
The system SHALL run `return f(args)` without growing the call stack, for Lua functions and for callable tables (§2.5.8).

#### Scenario: Deep mutual tail calls
- **WHEN** two functions tail-call each other ten million times
- **THEN** the call completes within the default limits

### Requirement: Functions have environments
The system SHALL look up a function's global names in its environment table, which a new function inherits from the one that creates it (§2.9).

#### Scenario: Separate environments
- **WHEN** two chunks are loaded with different environment tables and both set `x`
- **THEN** neither sees the other's `x`

### Requirement: Steady-state execution does not allocate
The system SHALL run calls, arithmetic, table access and loops without allocating, beyond the tables, closures and strings the script creates.

#### Scenario: Recursive function
- **WHEN** `fib(25)` runs a second time in the same engine
- **THEN** no bytes are allocated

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
