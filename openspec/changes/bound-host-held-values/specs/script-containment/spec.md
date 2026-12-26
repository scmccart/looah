## ADDED Requirements

### Requirement: Values given to the host are budgeted
The system SHALL count the Lua values, bound objects, and strings and collections of 256 bytes or more that a conversion of a script's value gives to the host against the engine's memory budget for as long as the host keeps them. It SHALL NOT refuse a script for what the host has dropped without having .NET collect first, unless the host lets scripts cause no collection.

#### Scenario: Chain through a property
- **WHEN** a script assigns `{ prev = h.leader, pad = pad }` to the `LuaTable` property `h.leader` without end
- **THEN** it gets a catchable "not enough memory"

#### Scenario: Method that keeps its argument
- **WHEN** a script passes tables or long strings without end to a method that stores them
- **THEN** it gets a catchable "not enough memory"

#### Scenario: Copy that doesn't fit
- **WHEN** a script assigns a string to a property and the copy would pass the limit
- **THEN** it gets a catchable "not enough memory", and the property holds what it held before

#### Scenario: Copies in many objects
- **WHEN** a script assigns one long string or large table to the properties of many host objects, each of which gets a copy
- **THEN** the copies count, and it gets a catchable "not enough memory"

#### Scenario: Values the host drops
- **WHEN** a script passes many times its budget in new tables or strings to a host that keeps none, or only the last
- **THEN** the script can go on

#### Scenario: Load after garbage
- **WHEN** a refused conversion has left garbage that fills the budget, and the host loads another chunk
- **THEN** the chunk loads
