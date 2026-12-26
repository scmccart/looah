## ADDED Requirements

### Requirement: Converting a script's table is bounded
The system SHALL bound the depth and the number of entries of one conversion of a script's table, and SHALL raise a Lua error beyond them.

#### Scenario: Cyclic table
- **WHEN** a script passes a table that contains itself where nested tables are expected
- **THEN** it gets an error, and the process goes on

#### Scenario: Exponential table
- **WHEN** each of 100 nested tables has the next one twice
- **THEN** the conversion ends with an error after a bounded number of entries

#### Scenario: Sparse table
- **WHEN** a script passes a table with few entries whose length is enormous where a list is expected
- **THEN** it gets an error, and no storage of that length is allocated
