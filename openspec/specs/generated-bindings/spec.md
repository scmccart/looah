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
The system SHALL report a member or class it can't bind as a build error at its declaration.

#### Scenario: Unsupported type
- **WHEN** a marked property has a type without a conversion
- **THEN** the build fails with an error at the property that names the type and the ways to convert it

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
