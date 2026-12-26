# Spec

## MODIFIED Requirements

### Requirement: Collection requests are answered
The system SHALL make `collectgarbage("collect")` run a full collection after which unreachable weak entries are gone, and then the finalizers of the userdata it found unreachable, whose error it raises. `collectgarbage("count")` SHALL return the managed heap's size in KB. Tuning options SHALL be accepted without effect.

#### Scenario: Weak entry
- **WHEN** a script drops the last reference to a weak table's key and calls `collectgarbage()`
- **THEN** the entry is gone, even when the script built or stored the key just before the call

#### Scenario: Unknown option
- **WHEN** `collectgarbage("bad")` is called
- **THEN** the message contains `invalid option 'bad'`

#### Scenario: A finalizer fails
- **WHEN** the `__gc` of an unreachable userdata raises an error during `pcall(collectgarbage)`
- **THEN** `pcall` returns false and the error
