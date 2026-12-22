# lua-values Specification

## Purpose

Defines the Lua values a .NET host creates, inspects and passes to scripts, how they compare, and how numbers convert to and from text.

## Requirements

### Requirement: Every Lua 5.1 type is represented
The system SHALL represent nil, booleans, numbers, strings, tables, functions, threads and userdata as one value type that reports its Lua type.

#### Scenario: Type names
- **WHEN** a host asks for the type name of a value of each kind
- **THEN** it gets `nil`, `boolean`, `number`, `string`, `table`, `function`, `thread` or `userdata`

#### Scenario: Default value
- **WHEN** a host creates a value without initialising it
- **THEN** it is nil

### Requirement: Scalars do not allocate
The system SHALL create, copy and compare nil, booleans and numbers without allocating memory.

#### Scenario: Arithmetic loop
- **WHEN** a million number values are created, stored in an array and compared
- **THEN** no bytes are allocated after the array

### Requirement: Every double is preserved
The system SHALL store every IEEE 754 double and give back the same number, treating all NaNs as NaN.

#### Scenario: Special values
- **WHEN** negative zero, both infinities, the smallest subnormal and NaNs with any payload are stored and read back
- **THEN** each number has its original bits, each NaN is a NaN, and none is mistaken for another type

### Requirement: Raw equality follows Lua
The system SHALL compare numbers by value, strings by content, and tables, functions, threads and userdata by identity. Values of different types SHALL never be equal (§2.5.2).

#### Scenario: Numbers and strings
- **WHEN** `0` is compared with `-0`, NaN with NaN, and `1` with `"1"`
- **THEN** the results are equal, not equal and not equal

#### Scenario: Hashing agrees with equality
- **WHEN** two values are equal
- **THEN** they have the same hash code

### Requirement: Truth follows Lua
The system SHALL treat nil and false as false and every other value as true (§2.4.4).

#### Scenario: Zero and the empty string
- **WHEN** the truth of `0` and `""` is asked for
- **THEN** both are true

### Requirement: Numbers become text as in Lua 5.1
The system SHALL format numbers as C's `%.14g` does, independent of culture. Infinities SHALL be `inf` and `-inf`, and every NaN SHALL be `nan`.

#### Scenario: Formatting
- **WHEN** 1e14, 1e15, 0.1, 1/3, 2^53 and 1e100 are formatted
- **THEN** the results are `1e+14`, `1e+15`, `0.1`, `0.33333333333333`, `9.007199254741e+15` and `1e+100`

#### Scenario: NaN sign
- **WHEN** a NaN with its sign bit set is formatted
- **THEN** the result is `nan`, as in LuaJIT, where PUC-Rio's result depends on the C library

### Requirement: Text becomes numbers as in Lua 5.1
The system SHALL convert a string to a number when it is a valid number with optional surrounding white space, including hexadecimal, `inf` and `nan`, and SHALL otherwise report that it isn't one.

#### Scenario: Accepted
- **WHEN** `"  12  "`, `"1e1"`, `"0x10"`, `"-0x10"`, `"0x1p4"` and `"12\0"` are converted
- **THEN** the results are 12, 10, 16, -16, 16 and 12, since PUC-Rio reads up to the first zero byte

#### Scenario: Rejected
- **WHEN** `""`, `"0x"`, `"1 2"` and `"1e"` are converted
- **THEN** each is reported as not a number
