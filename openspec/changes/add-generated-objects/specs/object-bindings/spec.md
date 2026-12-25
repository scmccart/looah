## ADDED Requirements

### Requirement: A binding can extend another
The system SHALL let a binding of a derived class name the binding of its base, which then accepts the derived binding's objects.

#### Scenario: Accepted by the base
- **WHEN** a method of the base's binding is called on an object of a binding that extends it
- **THEN** the method runs

#### Scenario: Not the other way
- **WHEN** a method of the derived binding is called on an object of the base's binding
- **THEN** it gets an error
