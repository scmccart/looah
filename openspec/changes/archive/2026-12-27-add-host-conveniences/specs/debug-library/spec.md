## ADDED Requirements

### Requirement: A time limit can't be hooked away
The system SHALL raise an error from `debug.sethook` when the host set a time limit.

#### Scenario: Removing the hook
- **WHEN** a script under a time limit calls `debug.sethook()` in a `pcall`
- **THEN** the call fails, and the limit still stops the script
