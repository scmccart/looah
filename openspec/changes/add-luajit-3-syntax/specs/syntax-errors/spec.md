# Spec Delta

## MODIFIED Requirements

### Requirement: Diagnostics carry structured data
The system SHALL give each diagnostic a kind, a line, a column and the offending token, so that tools can use it without parsing the message. The line SHALL be the one line number directives give it, and a diagnostic that names a token SHALL also carry the token's physical line in the source.

#### Scenario: Position across comments and long strings
- **WHEN** an error follows a multi-line comment or long string
- **THEN** the line and column are those of the offending token in the original source

#### Scenario: Position after a directive
- **WHEN** a chunk is `# 50 "foo"` followed by a line `x = = 1`
- **THEN** the message starts with `foo:50:`, the line is 50 and the physical line is 2

## ADDED Requirements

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
