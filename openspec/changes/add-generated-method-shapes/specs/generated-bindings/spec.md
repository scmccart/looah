# generated-bindings Specification Delta

## ADDED Requirements

### Requirement: Overloads are picked by arguments
The system SHALL treat methods with one Lua name as overloads, and call the first that a call's arguments fit, in an order fixed at build time that puts narrower parameter types first.

#### Scenario: By type
- **WHEN** `Set(int)`, `Set(double)` and `Set(string)` are marked and a script calls `o:set(1)`, `o:set(1.5)` and `o:set("x")`
- **THEN** each call reaches the overload of that type, whatever the order of declaration

#### Scenario: By number
- **WHEN** `Add(string)` and `Add(string, int)` are marked and a script calls `o:add("a")`, `o:add("a", nil)` and `o:add("a", 2)`
- **THEN** the first two reach `Add(string)` and the third `Add(string, int)`

#### Scenario: Derived class first
- **WHEN** `Hit(Monster)` and `Hit(Boss)` are marked, `Boss` derives from `Monster`, and a script passes a `Boss`
- **THEN** `Hit(Boss)` is called

#### Scenario: No overload fits
- **WHEN** a script calls `o:set(true)`
- **THEN** it gets an error that names the types it passed and those the overloads take

#### Scenario: Only one takes that number
- **WHEN** `Add(string)` and `Add(string, int)` are all the overloads and a script calls `o:add("a", "b")`
- **THEN** the error is that of argument 2

#### Scenario: Operators
- **WHEN** two static methods are marked as `__mul`, one for a vector and a number and one for two vectors
- **THEN** `v * 2` and `v * v` each reach theirs

#### Scenario: Ambiguous
- **WHEN** `Set(int)` and `Set(short)` are marked
- **THEN** the build fails with an error that names both

### Requirement: Optional, by-reference and variable parameters
The system SHALL give an optional parameter its default for nil or a missing argument, return `ref` and `out` parameters as further results in order, and pass the remaining arguments to a `params` array or read-only span.

#### Scenario: Optional
- **WHEN** a script calls `o:heal()` or `o:heal(nil)` on `Heal(double amount = 5)`
- **THEN** `amount` is 5

#### Scenario: Out
- **WHEN** a script calls `o:try_get("a")` on `bool TryGet(string key, out int value)`
- **THEN** it gets the return value and then `value`

#### Scenario: Ref
- **WHEN** a script calls `o:advance(1)` on `void Advance(ref int position)`
- **THEN** it gets the new position

#### Scenario: Params
- **WHEN** a script calls `o:sum(1, 2, 3)` on `Sum(params double[] values)`
- **THEN** `values` has three elements

#### Scenario: Wrong element
- **WHEN** the third argument is a string
- **THEN** the error is that of argument 3

### Requirement: Spans take lists without allocating
The system SHALL pass a list to a `ReadOnlySpan<T>` or `Span<T>` parameter in a buffer that is used again, store the elements of a `Span<T>` back into the table when the method returns, and pass a string to a `ReadOnlySpan<byte>` or `ReadOnlySpan<char>`.

#### Scenario: Read only
- **WHEN** a script repeatedly passes a table of 100 numbers to `Sum(ReadOnlySpan<double>)`
- **THEN** nothing is allocated once warm

#### Scenario: Written
- **WHEN** a method doubles the elements of a `Span<double>` and the script passed `{1, 2}`
- **THEN** the script's table is `{2, 4}`

#### Scenario: Exception
- **WHEN** the method throws after it changed the span
- **THEN** the table is unchanged and the buffer is used again

#### Scenario: Nested calls
- **WHEN** a script nests calls that each hold a long span, under a memory limit
- **THEN** it gets "not enough memory" once the spans in use reach the limit

#### Scenario: Copied elements
- **WHEN** a method takes a `Span<T>` of a `[LuaTable]` type
- **THEN** the build fails, as storing copies would replace the script's tables

### Requirement: The marked method is the one called
The system SHALL call the method that is marked or included, even if C# would prefer another for the same arguments. If generated code can't express that call, the method SHALL be a build error.

#### Scenario: Override beside a sibling
- **WHEN** a class overrides `Heal(double)`, marks it, and also has an unmarked `Heal(object)`
- **THEN** a script's call reaches `Heal(double)`

#### Scenario: Protected override beside a sibling
- **WHEN** the marked override is protected and an unmarked `Heal(object)` takes its arguments
- **THEN** the build fails with an error that names both

### Requirement: Including a method takes its overloads
The system SHALL include every overload of a method named in `[LuaInclude]`, those of base classes too, or only the one whose parameter types it names.

#### Scenario: All
- **WHEN** a binding includes `Add`, of which the bound class has two overloads
- **THEN** scripts can call both

#### Scenario: One
- **WHEN** the include says `Parameters = new[] { typeof(int) }`
- **THEN** scripts can call only that one
