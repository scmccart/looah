# syntax-errors Specification

## Purpose

Defines what a host or script learns when Lua source is rejected, and the limits that keep hostile source from harming the process compiling it.

## Requirements

### Requirement: Rejected source is a result, not an exception
The system SHALL report source it rejects as a result carrying one diagnostic, for the first error found, and SHALL NOT throw for any input.

#### Scenario: Syntax error
- **WHEN** `x = 1 2` is compiled
- **THEN** the result is a rejection with one diagnostic and no compiled function

#### Scenario: Arbitrary input
- **WHEN** random bytes, truncated scripts or an empty input are compiled
- **THEN** each gives either a compiled function or a diagnostic, and nothing is thrown

### Requirement: Diagnostics carry structured data
The system SHALL give each diagnostic a kind, a line, a column and the offending token, so that tools can use it without parsing the message. The line SHALL be the one line number directives give it, and a diagnostic that names a token SHALL also carry the token's physical line in the source.

#### Scenario: Position across comments and long strings
- **WHEN** an error follows a multi-line comment or long string
- **THEN** the line and column are those of the offending token in the original source

#### Scenario: Position after a directive
- **WHEN** a chunk is `# 50 "foo"` followed by a line `x = = 1`
- **THEN** the message starts with `foo:50:`, the line is 50 and the physical line is 2

### Requirement: Messages match PUC-Rio 5.1.5
The system SHALL render a diagnostic as `chunk:line: message near 'token'` with PUC-Rio 5.1.5's wording.

#### Scenario: Common errors
- **WHEN** the chunk named `=c` is `x = 1 2`, `a.b`, `for`, `x = 3x` or `return 1 x=2`
- **THEN** the messages are `c:1: unexpected symbol near '2'`, `c:1: '=' expected near '<eof>'`, `c:1: '<name>' expected near '<eof>'`, `c:1: malformed number near '3x'` and `c:1: '<eof>' expected near 'x'`

#### Scenario: Unclosed block
- **WHEN** an `if` on line 3 is still open at the end of the source on line 5
- **THEN** the message is `c:5: 'end' expected (to close 'if' at line 3) near '<eof>'`

#### Scenario: Ambiguous call
- **WHEN** a call's `(` is on the line after its function expression
- **THEN** the message is `ambiguous syntax (function call x new statement) near '('`

### Requirement: Chunk names are shortened for display
The system SHALL show a chunk name as PUC-Rio does: `=name` and `@file` without their prefix, and any other name as `[string "first line..."]`, shortened to the same length.

#### Scenario: Source used as its own name
- **WHEN** a chunk whose name is its own multi-line source has an error
- **THEN** the message starts with `[string "` followed by the first line and `..."]`

#### Scenario: Long file name
- **WHEN** an `@` name is longer than PUC-Rio's display limit
- **THEN** its beginning is replaced by `...`

### Requirement: Source limits match PUC-Rio 5.1.5
The system SHALL reject a function with more than 200 local variables or 60 upvalues, and nesting deeper than PUC-Rio's limit of 200 C levels (198 syntax levels from `loadstring`, D-046), with PUC-Rio's messages.

#### Scenario: Too many locals
- **WHEN** a main chunk declares 201 local variables
- **THEN** the message contains `main function has more than 200 local variables`

#### Scenario: Deep nesting
- **WHEN** an expression has 300 nested parentheses
- **THEN** the message is `chunk has too many syntax levels`

### Requirement: Hostile source cannot crash the host
The system SHALL compile or reject any source without exhausting the .NET stack, on a thread with a 256 KB stack.

#### Scenario: Long chains
- **WHEN** a chunk contains `a+a+…` with 100,000 terms, or `f()()…` or `a.b.b…` with 100,000 links
- **THEN** it compiles or is rejected with a diagnostic, and the process survives

#### Scenario: Function too large for the IR
- **WHEN** a function needs more registers, constants or jump distance than an instruction can encode
- **THEN** it is rejected with a diagnostic

#### Scenario: Code-generation limits have no token
- **WHEN** a function exceeds the register or jump limit
- **THEN** the message has PUC-Rio's wording (`function or expression too complex`, `control structure too long`) without `near`, and a syntax error later in the source is reported instead (D-047)

### Requirement: Messages for LuaJIT syntax match LuaJIT 2.1
The system SHALL reject malformed uses of LuaJIT's syntax extensions with the message LuaJIT 2.1 gives, and SHALL keep PUC-Rio 5.1.5's message for source that uses none of them.

#### Scenario: Recorded corpus
- **WHEN** the scripts of the syntax-error corpus are compiled by both builds of the front end
- **THEN** each message equals its recording, from LuaJIT 2.1 for its extensions and from PUC-Rio 5.1.5 for the rest

### Requirement: Compile time grows in step with the source
The system SHALL compile or reject source that repeats any LuaJIT 3.0 construct in time near-linear in its length.

#### Scenario: Long safe-navigation chain
- **WHEN** chunks with 10,000 and 20,000 `?.x` links are compiled
- **THEN** the jump-list steps taken for the second are about twice those of the first, not four times

#### Scenario: Many constants
- **WHEN** a chunk declares constants in many nested functions and many locals inside them
- **THEN** each new local is checked against the constants by one lookup

#### Scenario: Long chunk name in a directive
- **WHEN** a directive gives a chunk name of one megabyte and 10,000 functions follow
- **THEN** the name is shortened for display once, not once per function
