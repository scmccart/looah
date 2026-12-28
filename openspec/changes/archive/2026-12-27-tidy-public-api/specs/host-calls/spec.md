# host-calls

## MODIFIED Requirements

### Requirement: Hosts can add conversions
The system SHALL let a host register a conversion for its own type with an engine, written as a marshaler, and SHALL fail clearly for a type that has none.

#### Scenario: Unregistered type
- **WHEN** a typed call uses a type without a conversion
- **THEN** an exception names the type and says how to register one, before Lua code runs
