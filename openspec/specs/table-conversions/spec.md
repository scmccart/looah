# table-conversions Specification

## Purpose

Defines how a host's marked types and its collections are copied to and from Lua tables: what a table must have, what happens to missing and unknown keys, and how failures are reported.

## Requirements

### Requirement: Marked types convert to and from tables
The system SHALL generate, for a partial type marked `[LuaTable]`, a conversion that copies its public settable members to and from a table, without reflection.

#### Scenario: Round trip
- **WHEN** a host gives a script an object of a marked type and gets the table back
- **THEN** the object it gets has equal members

#### Scenario: Copy
- **WHEN** a script changes a table made from an object
- **THEN** the object is unchanged

### Requirement: Missing keys keep defaults
The system SHALL leave a member whose key is missing at the value a new object has, and SHALL refuse a table without a key for a required member.

#### Scenario: Default
- **WHEN** a member has the initializer `= 10` and the table has no such key
- **THEN** the member is 10

#### Scenario: Default of an init member
- **WHEN** an `init` member gets 5 in the constructor and the table has no such key
- **THEN** the member is 5

#### Scenario: Required
- **WHEN** a table lacks the key of a `required` member
- **THEN** the conversion fails and names the key

### Requirement: Unknown keys follow the type's policy
The system SHALL ignore keys no member has, unless the type refuses or collects them.

#### Scenario: Refused
- **WHEN** a type refuses unknown keys and a table has a misspelt one
- **THEN** the conversion fails and names the key

### Requirement: Collections convert by copying
The system SHALL convert arrays, lists and dictionaries of convertible types to and from tables, with lists starting at 1.

#### Scenario: Nested
- **WHEN** a member is a `List<Item>`, `Item` is marked, and a script assigns `{ { count = 1 }, { count = 2 } }`
- **THEN** the list has two items

#### Scenario: Nils in a list
- **WHEN** a list of optional numbers is expected and the table is `{ 1, nil, 3, nil }`
- **THEN** the list is 1, null, 3

#### Scenario: Keys that become one
- **WHEN** two keys of a table become the same key of the dictionary, or the other way round
- **THEN** the conversion fails, and no entry is lost

#### Scenario: Not a list
- **WHEN** a list is expected and the table has only string keys
- **THEN** the conversion fails

### Requirement: Failures name the place
The system SHALL name the key or index inside the value that failed to convert.

#### Scenario: Deep failure
- **WHEN** the third item of `items` has a string for `count`
- **THEN** the message names `items[3].count` and what was expected

### Requirement: Conversions run no script code
The system SHALL read and write tables without metamethods while converting.

#### Scenario: Metatable
- **WHEN** a table with an `__index` metamethod is converted
- **THEN** the metamethod isn't called
