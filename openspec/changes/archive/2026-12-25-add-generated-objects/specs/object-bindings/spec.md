## ADDED Requirements

### Requirement: A binding can extend another
The system SHALL let a binding of a derived class name the binding of its base, which then accepts the derived binding's objects.

#### Scenario: Accepted by the base
- **WHEN** a method of the base's binding is called on an object of a binding that extends it
- **THEN** the method runs

#### Scenario: Not the other way
- **WHEN** a method of the derived binding is called on an object of the base's binding
- **THEN** it gets an error

### Requirement: Extending a binding exposes nothing it hides
The system SHALL refuse a binding, or an object given to one, whose hidden members a script could reach by passing the object through a binding it extends.

#### Scenario: Redefined member
- **WHEN** a binding defines a member that a binding it extends has
- **THEN** the build fails, or making a hand-written binding throws

#### Scenario: Object with a fuller binding
- **WHEN** a binding that extends `Player`'s is given an object whose own binding also extends `Player`'s and is another one
- **THEN** the host gets an exception and scripts don't get the object
