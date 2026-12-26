# Spec

## MODIFIED Requirements

### Requirement: Open files are limited and owned by the engine
The system SHALL refuse to open more files at once than the host's limit, with nil, "Too many open files" and 24. It SHALL close a file once its handle has been collected, and SHALL collect before it refuses a file, if the host allows collections. It SHALL close every file an engine still has open when the engine is disposed.

#### Scenario: Too many files
- **WHEN** a script opens files without closing them past the limit, and keeps their handles
- **THEN** the next `io.open` returns nil, a message ending in `Too many open files` and 24

#### Scenario: Dropped files
- **WHEN** a script opens more files than the limit in a loop and keeps none of the handles
- **THEN** every `io.open` succeeds

#### Scenario: A dropped file's contents
- **WHEN** a script writes to a file, drops its handle without closing it, and calls `collectgarbage()`
- **THEN** the file holds everything written

#### Scenario: Disposed engine
- **WHEN** a script writes to a file without closing it and the host disposes the engine
- **THEN** the file holds everything written, and its handle is closed
