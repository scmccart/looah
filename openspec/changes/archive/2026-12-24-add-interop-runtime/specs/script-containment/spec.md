## ADDED Requirements

### Requirement: Bound objects count against the memory budget
The system SHALL charge the userdata of .NET objects, and what keeps their identity, to the engine's memory budget, and SHALL let both go once scripts have dropped them.

#### Scenario: Hoarding objects
- **WHEN** a script keeps every object a host function gives it, without end
- **THEN** it gets a catchable "not enough memory"

#### Scenario: Dropping objects
- **WHEN** a script calls such a function repeatedly and drops the results
- **THEN** it can go on, and the engine's measured memory stays bounded
