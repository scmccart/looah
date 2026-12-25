## ADDED Requirements

### Requirement: The engine makes userdata
The system SHALL let a host wrap any .NET object as a userdata, with or without a metatable, counted against the engine's memory budget.

#### Scenario: Opaque object
- **WHEN** a host passes a userdata without a metatable to a script
- **THEN** the script can store and return it, and indexing it is an error

### Requirement: Host functions can read arguments strictly
The system SHALL let a host function read an argument as a .NET type by the rules of typed calls, without the string and number coercions of `luaL_check*`.

#### Scenario: Numeric string
- **WHEN** a function reads its first argument as `double` and a script passes `"10"`
- **THEN** the error is "bad argument #1 to 'f' (number expected, got string)"
