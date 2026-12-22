# Spec Delta

## ADDED Requirements

### Requirement: Libraries that reach outside are opened with their ports
The system SHALL open `io` and each piece of `os` only through a call that takes the port it uses, and SHALL NOT include any of them in the safe set or in any other set of libraries opened at once.

#### Scenario: Reading the sandbox from setup code
- **WHEN** a host opens the safe set and `io` with an in-memory file system
- **THEN** the reachability walk finds the safe set's list plus the `io` functions and file methods, and no `os` function

#### Scenario: Null port
- **WHEN** a host passes null as the file system for `io`
- **THEN** creating the library throws `ArgumentNullException`

### Requirement: Process functions are opened apart from the rest
The system SHALL provide `os.execute` and `os.exit` only in their own piece, so that a host can grant time, files and the environment without granting control of the process.

#### Scenario: Everything but the process
- **WHEN** a host opens `io` and the clock, file and environment pieces of `os`
- **THEN** `os.execute` and `os.exit` are nil
