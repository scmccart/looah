# generated-bindings Specification

## Purpose

Defines how a host's attributes become bindings of its .NET classes at build time: what is generated, what members are called, how types convert, and what fails the build.

## Requirements

### Requirement: Attributes generate bindings
The system SHALL generate a class's binding at build time from its attributes, without reflection, and SHALL expose only the members marked.

#### Scenario: Marked class
- **WHEN** a partial class marked `[LuaObject]` has a property `Health` and a method `Heal(double)` marked `[LuaMember]`, and a script runs `p.health = 5 p:heal(3)`
- **THEN** `Health` is 8

#### Scenario: Unmarked member
- **WHEN** a script reads a public member that isn't marked
- **THEN** it gets nil

#### Scenario: Class the host doesn't own
- **WHEN** a partial class marked `[LuaBinding(typeof(Monster))]` includes `Species` and adds a static method that takes a `Monster` first
- **THEN** scripts read `m.species` and call the method with a colon

### Requirement: Member names follow one policy
The system SHALL name members in snake_case unless the member gives a name or the assembly chooses another policy.

#### Scenario: Default
- **WHEN** members `MaxHealth`, `HTTPServer` and `X2` are marked without a name
- **THEN** scripts use `max_health`, `http_server` and `x2`

#### Scenario: Clash
- **WHEN** two members of a class get the same name
- **THEN** the build fails with an error that names both

### Requirement: Derived classes extend their base
The system SHALL give the objects of a class marked `[LuaObject]` the members of its marked base classes, accept them where the base is expected, and keep one identity for an object whatever type the host declares.

#### Scenario: Derived object returned as its base
- **WHEN** a host method declared to return `Player` returns a `Mage`, whose class is marked and adds `mana`
- **THEN** the script reads `mana`, and the value is `rawequal` to the same object returned as `Mage`

#### Scenario: Derived object as an argument
- **WHEN** a script passes a `Mage` to a method that takes a `Player`
- **THEN** the method gets it

### Requirement: What can't be bound fails the build
The system SHALL report a member or class it can't bind, and a mark that can't apply to its member, as a build error at its declaration.

#### Scenario: Unsupported type
- **WHEN** a marked property has a type without a conversion
- **THEN** the build fails with an error at the property that names the type and the ways to convert it

#### Scenario: Read-only method
- **WHEN** a method or an event is marked `ReadOnly = true`
- **THEN** the build fails with an error that says it is for a property or a field

### Requirement: Hosts can supply conversions
The system SHALL convert a type by a marshaler the host names on a member or for the assembly.

#### Scenario: Assembly marshaler
- **WHEN** an assembly names a marshaler for `Vector2` and a marked property has that type
- **THEN** reading and assigning the property goes through it

### Requirement: Generation is incremental and deterministic
The system SHALL produce the same text for the same input, and SHALL reuse its results after an edit that changes nothing it read.

#### Scenario: Unrelated edit
- **WHEN** a file with no marked class changes
- **THEN** no binding is generated again

#### Scenario: Related edit
- **WHEN** a class used as a member's type gains `[LuaObject]` in another file
- **THEN** the binding of the class that uses it is generated again, and the error is gone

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
