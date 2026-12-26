# script-containment Specification Delta

## ADDED Requirements

### Requirement: What scripts add to a host's collections is budgeted
The system SHALL count what scripts add to a host's collection through a view against the engine's memory budget for as long as the collection lives and holds it.

#### Scenario: Endless appending
- **WHEN** a script appends numbers, long strings or tables to a list view without end
- **THEN** it gets a catchable "not enough memory", and the list holds what it held before that append

#### Scenario: A queue the host drains
- **WHEN** a script appends many times its budget in all, and the host clears the list between calls
- **THEN** the script can go on

#### Scenario: Collection dropped
- **WHEN** the host drops a collection that scripts filled, and .NET has collected it
- **THEN** it no longer counts
