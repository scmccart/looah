# io-library Specification

## Purpose

Defines Lua 5.1's `io` library (manual §5.7) as looah provides it over a host's file system, with PUC-Rio 5.1.5's results, and the limits that keep a script from exhausting files or disk.

## Requirements

### Requirement: The io functions are available when the host grants files
The system SHALL provide `io.close`, `flush`, `input`, `lines`, `open`, `output`, `read`, `tmpfile`, `type`, `write`, `stdin`, `stdout`, `stderr` and the file methods `close`, `flush`, `lines`, `read`, `seek`, `setvbuf` and `write` as manual §5.7 describes them, only once the host opens `io` with a file system.

#### Scenario: Reference corpus
- **WHEN** the conformance scripts under `tests/conformance/io` run against an in-memory file system
- **THEN** their output equals PUC-Rio 5.1.5's recorded output, run in a temporary directory

#### Scenario: Read formats
- **WHEN** a file holds `12.5 x\nline2\n` and a script reads `"*n"`, `1`, `"*l"`, `"*l"`, `"*l"` and `"*a"`
- **THEN** the results are 12.5, a space, `x`, `line2`, nil and the empty string

### Requirement: popen is absent
The system SHALL NOT define `io.popen` in any configuration.

#### Scenario: Checking for popen
- **WHEN** a host opens `io` with a file system and a script reads `io.popen`
- **THEN** it is nil

### Requirement: Standard output is the engine's output
The system SHALL write `io.write` and `io.stdout:write` to the same output as `print`, in order, and SHALL refuse to close a standard file with nil and "cannot close standard file".

#### Scenario: Interleaving
- **WHEN** a script calls `print("a")`, `io.write("b")` and `print("c")`
- **THEN** the output is `a`, newline, `bc`, newline

#### Scenario: Closing stdout
- **WHEN** a script calls `io.stdout:close()`
- **THEN** it returns nil and `cannot close standard file`

### Requirement: Files are bytes without line-ending translation
The system SHALL read and write exactly the bytes in the file, in every mode and on every platform.

#### Scenario: Text mode on Windows
- **WHEN** a script on Windows writes `"a\nb"` in mode `w` and reads it back in mode `rb`
- **THEN** it reads the three bytes `a`, LF, `b`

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

### Requirement: Writing is limited by a quota
The system SHALL count the bytes an engine writes through `io` and fail a write that would pass the host's quota with nil, "No space left on device" and 28.

#### Scenario: Filling the disk
- **WHEN** a host sets a 1 MB quota and a script writes in a loop
- **THEN** the write that would pass 1 MB returns nil, that message and 28, and no more bytes reach the file system

### Requirement: Closed files are errors to use
The system SHALL raise "attempt to use a closed file" for any method called on a closed file, and SHALL report closed files as `closed file` from `io.type` and `file (closed)` from `tostring`.

#### Scenario: Read after close
- **WHEN** a script closes a file and then calls its `read`
- **THEN** the error message contains `attempt to use a closed file`

### Requirement: Buffering modes are honoured
The system SHALL make what a script writes visible to the file's other handles at each write after `setvbuf("no")` and at each line's end after `setvbuf("line")`, and SHALL report a failed flush as the write's failure.

#### Scenario: Line buffering
- **WHEN** a script calls `f:setvbuf("line")`, writes `x` and then `a\n`, and reads the file through a second handle after each write
- **THEN** the second handle sees nothing after the first write and `xa\n` after the second
