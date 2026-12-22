# string-library Specification

## Purpose

Defines Lua 5.1's `string` library (manual §5.4) and its patterns (§5.4.1) as looah provides them, with PUC-Rio 5.1.5's results and messages, and the limits that keep one call from an untrusted script within bounds.

## Requirements

### Requirement: The string functions are available
The system SHALL provide `string.byte`, `char`, `find`, `format`, `gfind`, `gmatch`, `gsub`, `len`, `lower`, `match`, `rep`, `reverse`, `sub` and `upper` as manual §5.4 describes them, once the host opens the string library, and SHALL include the string library in the safe set.

#### Scenario: Reference corpus
- **WHEN** the conformance scripts under `tests/conformance/string` run
- **THEN** their output equals PUC-Rio 5.1.5's recorded output

#### Scenario: Negative positions
- **WHEN** a script calls `string.sub("abc", -100, 100)` and `string.byte("abc", 0, 10)`
- **THEN** they return `abc` and 97, as §5.4 clamps positions

#### Scenario: Compatibility name
- **WHEN** a script iterates `string.gfind("a b", "%a")`
- **THEN** it gets `a` then `b`, as with `gmatch`

### Requirement: Strings have a metatable that indexes the string table
The system SHALL give strings a metatable whose `__index` is the engine's `string` table, so that functions can be called as methods (§5.4).

#### Scenario: Method call
- **WHEN** a script evaluates `("x"):rep(3):upper()`
- **THEN** the result is `XXX`

#### Scenario: Shared within one engine only
- **WHEN** a script sets `getmetatable("").__index.shout = string.upper` in one engine
- **THEN** `("a"):shout()` works in that engine and fails with "attempt to call method 'shout' (a nil value)" in another

### Requirement: Patterns follow manual §5.4.1
The system SHALL match patterns with the single-character classes, sets, the `*`, `+`, `-` and `?` items, anchors, captures including position captures, back-references, `%b` and `%f` as PUC-Rio 5.1.5 does, on bytes.

#### Scenario: Balanced match
- **WHEN** a script calls `string.gsub("f(a(b)c)d", "%b()", "[]")`
- **THEN** it returns `f[]d` and 1

#### Scenario: Position captures
- **WHEN** a script calls `string.match("hello", "()ll()")`
- **THEN** it returns 3 and 5

#### Scenario: Frontier
- **WHEN** a script calls `string.gsub("THE (quick) fox", "%f[%a]%a+", "W")`
- **THEN** it returns `W (W) W` and 3

#### Scenario: Anchor in gmatch
- **WHEN** a script iterates `string.gmatch("^a^a", "^a")`
- **THEN** it gets `^a` twice, because 5.1's `gmatch` treats `^` as a literal character

#### Scenario: Empty matches
- **WHEN** a script calls `string.gsub("abc", "", "-")`
- **THEN** it returns `-a-b-c-` and 4

### Requirement: Malformed patterns are errors with PUC-Rio's messages
The system SHALL raise a Lua error with PUC-Rio 5.1.5's message for a malformed pattern or an invalid capture reference.

#### Scenario: Unclosed set
- **WHEN** a script calls `string.find("a", "[a")`
- **THEN** the error message is `malformed pattern (missing ']')`

#### Scenario: Bad capture index
- **WHEN** a script calls `string.gsub("abc", "%w", "%2")`
- **THEN** the error message is `invalid capture index`

#### Scenario: Too many captures
- **WHEN** a pattern has 40 nested captures
- **THEN** the error message is `too many captures`

### Requirement: Character classes are those of the C locale
The system SHALL classify bytes and change case as the C locale does: only ASCII bytes belong to letter, digit, space, punctuation and control classes, and `upper` and `lower` change only ASCII letters.

#### Scenario: Bytes outside ASCII
- **WHEN** a script calls `string.upper("àbc")` with the source in UTF-8
- **THEN** the result is the bytes of `à` unchanged followed by `BC`

### Requirement: gsub replacements follow §5.4
The system SHALL accept a string with `%0`–`%9` and `%%`, a table indexed by the first capture, or a function called with the captures, and SHALL keep the original match when the table or function gives false or nil.

#### Scenario: Table replacement
- **WHEN** a script calls `string.gsub("hello world", "(o)", {o = "0"})`
- **THEN** it returns `hell0 w0rld` and 2

#### Scenario: Function keeps the match
- **WHEN** the replacement function returns nil for every match
- **THEN** the subject is returned unchanged with the number of matches

#### Scenario: Invalid replacement value
- **WHEN** the replacement function returns a table
- **THEN** the error message is `invalid replacement value (a table)`

#### Scenario: Match limit
- **WHEN** a script calls `string.gsub("hello world", "%w+", "%0 %0", 1)`
- **THEN** it returns `hello hello world` and 1

### Requirement: format follows C's printf as PUC-Rio uses it
The system SHALL implement `string.format`'s conversions `c d i o u x X e E f g G q s %` with flags, width and precision as PUC-Rio 5.1.5 on x86-64 Linux, without depending on the host's C library.

#### Scenario: Mixed conversions
- **WHEN** a script calls `string.format("%5.3s|%-5d|%+.3e|%#x|%o|%c%c", "abcdef", 42, 12345.678, 255, 8, 72, 105)`
- **THEN** the result is `  abc|42   |+1.235e+04|0xff|10|Hi`

#### Scenario: Exact decimal expansion
- **WHEN** a script calls `string.format("%.20f", 0.1)`
- **THEN** the result is `0.10000000000000000555`

#### Scenario: Quoting
- **WHEN** a script calls `string.format("%q", "a\r\0b\n")`
- **THEN** the result is `"a\r\000b\` followed by a newline and `"`

#### Scenario: Width too long
- **WHEN** a script calls `string.format("%100d", 1)`
- **THEN** the error message is `invalid format (width or precision too long)`

#### Scenario: Unknown conversion
- **WHEN** a script calls `string.format("%a", 1)`
- **THEN** the error message is `invalid option '%a' to 'format'`

#### Scenario: Agreement with tostring
- **WHEN** a property test formats every double of the recorded format corpus (boundaries, ties, powers of two and ten, and thousands of generated values) and the infinities and NaNs with `string.format("%.14g", x)`
- **THEN** every result equals `tostring(x)`

### Requirement: Results cannot pass the string limit
The system SHALL raise "string length overflow" before building any result of `rep`, `format`, `gsub` or `char` that would be longer than the engine's string limit, and the engine SHALL stay usable.

#### Scenario: Huge repetition
- **WHEN** a script calls `string.rep("x", 1e10)` under the default limit
- **THEN** the error is raised at once, without allocating the result

#### Scenario: Growing substitution
- **WHEN** a script repeatedly replaces each character of a string with ten copies of itself
- **THEN** the error is raised when the result would pass the limit, and `pcall` returns false

### Requirement: Pattern matching is bounded
The system SHALL raise "pattern too complex" when one matching call passes the engine's step budget or backtracking depth, without overflowing the .NET stack, and SHALL let the host set the step budget.

#### Scenario: Exponential backtracking
- **WHEN** a script calls `string.find(("a"):rep(5000), ("a?"):rep(5000) .. ("a"):rep(5000))`
- **THEN** the call fails with "pattern too complex" within the budget, and the engine stays usable

#### Scenario: Deep pattern on a small stack
- **WHEN** a script matches `("a?"):rep(100000)` against 100,000 `a`s on a .NET thread with a 256 KB stack
- **THEN** the call either matches or fails with a Lua error, and the process continues

#### Scenario: Host raises the budget
- **WHEN** a host sets a larger step budget and runs a pattern that needs more steps than the default
- **THEN** the pattern matches

### Requirement: Common string calls allocate nothing in steady state
The system SHALL NOT allocate on a warm engine for `string.byte`, `string.len`, `#`, plain `string.find`, `string.find` and `string.match` without captures, and `string.sub` with a result of 40 bytes or fewer that is already cached.

#### Scenario: Warm calls
- **WHEN** each of those calls runs 10,000 times after warm-up
- **THEN** `GC.GetAllocatedBytesForCurrentThread` shows zero bytes

### Requirement: string.dump is absent
The system SHALL NOT define `string.dump`, because looah has no precompiled format and refuses precompiled code.

#### Scenario: Checking for dump
- **WHEN** a script with the string library reads `string.dump`
- **THEN** it is nil
