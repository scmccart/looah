## ADDED Requirements

### Requirement: Marked classes convert without registration
The system SHALL convert an object of a class marked for scripts, wherever typed calls and globals convert, through the binding of the object's own class. From Lua it SHALL accept only values which that binding made, or one that extends it.

#### Scenario: Round trip
- **WHEN** a host sets a global to a `Mage`, declared as `Player`, without having registered either
- **THEN** scripts see a `Mage`, and reading the global as `Player` gives the same object

#### Scenario: An object shown another way
- **WHEN** a script holds a `Player` in a userdata that no binding of the class made
- **THEN** it doesn't convert to `Player`
