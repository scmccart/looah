# Spec Delta

## MODIFIED Requirements

### Requirement: File loaders are absent
The system SHALL NOT define `loadfile` or `dofile` while no file access has been granted. When the host opens the file-loading library with a file system, the system SHALL provide both as manual §5.1 describes them, reading through that file system and its path policy, compiling source only.

#### Scenario: Checking for a loader
- **WHEN** a script reads the global `dofile`
- **THEN** it is nil

#### Scenario: Loading a file the host granted
- **WHEN** a host opens the file-loading library with an in-memory file system holding `a.lua` that returns 7, and a script calls `dofile("a.lua")`
- **THEN** it returns 7

#### Scenario: Missing file
- **WHEN** a script calls `loadfile("nope.lua")` and the file doesn't exist
- **THEN** it returns nil and `cannot open nope.lua: No such file or directory`

#### Scenario: Precompiled file
- **WHEN** a script calls `loadfile` on a file that starts with the byte 1B
- **THEN** it returns nil and the message for a refused binary chunk
