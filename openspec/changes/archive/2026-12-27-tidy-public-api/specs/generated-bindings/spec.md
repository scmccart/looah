# generated-bindings

## MODIFIED Requirements

### Requirement: What can't be bound fails the build
The system SHALL report a member or class it can't bind, and a mark that can't apply to its member, as a build error at its declaration.

#### Scenario: Unsupported type
- **WHEN** a marked property has a type without a conversion
- **THEN** the build fails with an error at the property that names the type and the ways to convert it

#### Scenario: Read-only method
- **WHEN** a method or an event is marked `ReadOnly = true`
- **THEN** the build fails with an error that says it is for a property or a field
