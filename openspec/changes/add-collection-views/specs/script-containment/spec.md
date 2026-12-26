# script-containment Specification Delta

## ADDED Requirements

### Requirement: What scripts add to a host's collections is budgeted
The system SHALL count what scripts add to a host's collection through a view against the engine's memory budget for as long as the collection lives and holds it, and a collection made from a script's table for as long as it lives. It SHALL refuse Lua strings and objects in a collection where it can't count them.

#### Scenario: Endless appending
- **WHEN** a script appends numbers, long strings or tables to a list view without end
- **THEN** it gets a catchable "not enough memory", and the list holds what it held before that append

#### Scenario: A queue the host drains
- **WHEN** a script appends many times its budget in all, and the host clears the list between calls
- **THEN** the script can go on

#### Scenario: Collection dropped
- **WHEN** the host drops collections that scripts filled, many times the budget in all
- **THEN** the script can go on

#### Scenario: Collections kept through their views
- **WHEN** a script assigns new tables to a view property without end, and keeps the view it reads back each time
- **THEN** it gets a catchable "not enough memory"

#### Scenario: Small elements after large ones
- **WHEN** a script adds large elements, and replaces small ones many times after each
- **THEN** it gets a catchable "not enough memory" when the large ones reach the limit

#### Scenario: Text of any language
- **WHEN** a script replaces a string that isn't ASCII many times its budget in all
- **THEN** it can go on
