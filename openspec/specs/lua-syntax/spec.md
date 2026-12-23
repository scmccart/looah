# lua-syntax Specification

## Purpose

Defines the Lua source text looah accepts and how its literals, names, operators and statements are read, so that scripts written for Lua 5.1 compile unchanged.

## Requirements

### Requirement: The complete Lua 5.1 grammar is accepted
The system SHALL accept every chunk that the grammar in the Lua 5.1 manual (§2 and §8) allows, including variable arguments, method definitions and calls, and generic `for`.

#### Scenario: Every statement and expression form
- **WHEN** a chunk uses each production of manual §8 at least once
- **THEN** it compiles without a diagnostic

#### Scenario: Variable arguments
- **WHEN** the chunk `local a, b = ... return select('#', ...), {...}` is compiled
- **THEN** it compiles, because a chunk is itself a vararg function (§2.4.1)

#### Scenario: Statement after return
- **WHEN** the chunk `return 1 x=2` is compiled
- **THEN** it is rejected, because `return` must end a block (§2.4.4)

### Requirement: Source and string literals are bytes
The system SHALL treat source as a sequence of bytes and SHALL preserve every byte inside a string literal exactly, whatever its encoding. As in LuaJIT 2.1, the bytes 128–255 SHALL be accepted in names.

#### Scenario: Non-ASCII text in a literal
- **WHEN** a literal contains `é` encoded in UTF-8
- **THEN** the string constant has the two bytes C3 A9

#### Scenario: Invalid UTF-8 in a literal
- **WHEN** a literal contains the single byte FF
- **THEN** the string constant has the single byte FF

#### Scenario: Non-ASCII byte in a name
- **WHEN** the chunk `local café = 1 return café` is compiled with the source in UTF-8
- **THEN** it compiles, and the local's name has the bytes of `café`

### Requirement: String escapes follow Lua 5.1
The system SHALL support the escapes of manual §2.1 in quoted strings, treat an unknown escaped character as itself, and normalise line endings inside strings to one newline. As in LuaJIT 2.1, it SHALL also support `\xXX`, `\z` and `\u{XXX}`, and reject their malformed forms with LuaJIT's messages.

#### Scenario: Decimal and unknown escapes
- **WHEN** the literal `'a\65\0\q'` is read
- **THEN** it has the bytes `a`, `A`, 0 and `q`

#### Scenario: Long string
- **WHEN** a long string `[==[` … `]==]` starts with a line break
- **THEN** the first line break is dropped, no escape is interpreted, and CR LF, LF CR and CR each become one newline

#### Scenario: Hexadecimal escape
- **WHEN** the literal `"\x41\x7a"` is read
- **THEN** it has the bytes `A` and `z`

#### Scenario: Skipping white space
- **WHEN** a literal is `"a\z`, a newline, spaces, and `b"`
- **THEN** it has the bytes `a` and `b`

#### Scenario: Unicode escape
- **WHEN** the literal `"\u{48}\u{20AC}"` is read
- **THEN** it has the bytes 48, E2, 82 and AC

#### Scenario: Malformed hexadecimal escape
- **WHEN** the literal `"\x4"` followed by a quote is read
- **THEN** the chunk is rejected with the message LuaJIT 2.1 gives

### Requirement: Number literals are read exactly
The system SHALL read decimal and hexadecimal number literals as the nearest double, with the same result on every platform and in every host that runs the front end. As in LuaJIT 2.1, hexadecimal literals SHALL accept a fraction and a binary exponent with an optional sign.

#### Scenario: Correct rounding
- **WHEN** the literals `0.1`, `2.2250738585072011e-308`, `9007199254740993` and a 700-digit decimal are read
- **THEN** each equals the IEEE 754 round-to-nearest-even result

#### Scenario: Hexadecimal
- **WHEN** the literals `0xff` and `0xffffffffffffffffff` are read
- **THEN** they are 255 and the nearest double to the full value, without wrapping

#### Scenario: Same result in both builds
- **WHEN** the number corpus is read by the .NET Standard and the .NET 10 builds of the front end
- **THEN** every result is bit-identical

#### Scenario: Hexadecimal floating point
- **WHEN** the literals `0x1.8p-3`, `0x.8` and `0x1P2` are read
- **THEN** they are 0.1875, 0.5 and 4

### Requirement: Operator precedence and evaluation order match the reference
The system SHALL apply the precedence and associativity of manual §2.5.6, and SHALL evaluate operands, arguments and multiple assignments in PUC-Rio 5.1.5's order.

#### Scenario: Associativity
- **WHEN** `2^3^2`, `-2^2` and `1 .. 2 .. 3` are compiled
- **THEN** they mean `2^(3^2)`, `-(2^2)` and `1 .. (2 .. 3)`

#### Scenario: Multiple assignment
- **WHEN** `i, t[i] = i+1, 20` is compiled
- **THEN** `t[i]` uses the value `i` had before the assignment (§2.4.3)

### Requirement: Compilation is deterministic and free of side effects
The system SHALL produce the same output for the same source and chunk name, independent of culture, time, earlier compilations and concurrent ones.

#### Scenario: Different culture
- **WHEN** `x = 1.5` is compiled under a culture that uses a decimal comma
- **THEN** the result is identical to the one under the invariant culture

#### Scenario: Concurrent compilation
- **WHEN** many threads compile the same chunks at once
- **THEN** every result equals the single-threaded one

### Requirement: goto and labels are accepted
The system SHALL accept `goto name` and `::name::` statements with Lua 5.2's visibility rules, as LuaJIT 2.1 does by default, and SHALL keep `goto` an ordinary name wherever it does not start a `goto` statement.

#### Scenario: Continue idiom
- **WHEN** a loop body ends with `::continue::` and skips odd numbers with `goto continue`
- **THEN** it compiles and runs, with the same output as LuaJIT 2.1

#### Scenario: goto as a name
- **WHEN** the chunk `local goto = 1 return goto` is compiled
- **THEN** it compiles and returns 1

#### Scenario: Jump into a local's scope
- **WHEN** a `goto` jumps forward past a `local` declaration to a label that is not at the end of the block
- **THEN** the chunk is rejected with LuaJIT 2.1's message naming the local

#### Scenario: Closing captured locals
- **WHEN** a loop creates a closure over a local and leaves the block with `goto`, on each iteration
- **THEN** every closure sees its own iteration's value, as in LuaJIT 2.1
