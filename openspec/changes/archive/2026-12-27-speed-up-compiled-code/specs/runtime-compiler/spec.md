## ADDED Requirements

### Requirement: What compiled code remembers of tables never shows
The system SHALL let compiled code remember where an instruction last found a name, and SHALL give the same result as a lookup by name whatever has happened to the table, its metatables or the environment since. What it remembers SHALL NOT keep a table, a key or a table's layout alive.

#### Scenario: One instruction, many kinds of table
- **WHEN** one compiled instruction gets and sets the same field of tables with different layouts, with many keys, with weak keys and with metatables in turn
- **THEN** each access gives what it gives in the interpreter

#### Scenario: Metamethod changed
- **WHEN** a compiled function changes the `__index` field of a table that objects have as their metatable
- **THEN** the next access to an object uses the new value

#### Scenario: Field removed and set again
- **WHEN** a field is set to nil, the table grows by other keys, and the field is set again
- **THEN** compiled code sees nil and then the new value

### Requirement: Protected calls stay in compiled code
The system SHALL run a compiled function that compiled code calls through `pcall` or `xpcall` without returning to the interpreter first, within the bound on the .NET stack. Errors in it SHALL be caught as in the interpreter.

#### Scenario: Successful pcall
- **WHEN** a compiled function calls another compiled function through `pcall`
- **THEN** both are on the .NET stack at once, with no interpreter between them

#### Scenario: Nested errors
- **WHEN** 30 nested `pcall`s of compiled functions each catch an error and raise another
- **THEN** the messages are the same as in the interpreter
