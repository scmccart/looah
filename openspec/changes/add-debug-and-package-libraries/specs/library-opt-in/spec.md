# Spec Delta

## ADDED Requirements

### Requirement: debug and package are opened by name
The system SHALL keep the debug, package and file-loading libraries out of the safe set, because `debug` reaches every frame and metatable, `module` sets the environment of its caller, and the file loaders read files.

#### Scenario: Safe set alone
- **WHEN** a host opens only the safe set
- **THEN** `debug`, `require`, `module`, `package`, `loadfile` and `dofile` are nil

#### Scenario: Debug opened
- **WHEN** a host opens the safe set and the debug library
- **THEN** the reachability walk finds the safe set's list plus the debug functions and the debug registry table
