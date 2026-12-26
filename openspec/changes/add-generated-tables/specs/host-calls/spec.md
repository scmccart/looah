## ADDED Requirements

### Requirement: Marshalers can be registered
The system SHALL let a host register a marshaler, such as a generated one, for typed calls.

#### Scenario: Config
- **WHEN** a host registers a marked type's marshaler and calls `engine.Invoke<Config>(chunk)` on a chunk that returns a table
- **THEN** it gets a `Config`

#### Scenario: Failure inside a result
- **WHEN** the returned table has a value of the wrong type
- **THEN** the error names the result, the place inside it, and what was expected
