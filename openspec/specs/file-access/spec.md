# file-access Specification

## Purpose

Defines how scripts reach files: only through a file system the host supplies, with every path confined to that file system's root by the same rules on every platform.

## Requirements

### Requirement: Files are reached only through the host's file system
The system SHALL give scripts access to files only through a file system port the host passes when it opens a library, and SHALL hand that port only paths that passed the path policy.

#### Scenario: In-memory file system
- **WHEN** a host opens `io` with an in-memory file system holding `data/a.txt` and a script reads `io.open("data/a.txt"):read("*a")`
- **THEN** it gets the bytes the host stored, and nothing on disk is touched

#### Scenario: No port, no files
- **WHEN** a host opens only the safe set
- **THEN** `io` and `os` are nil

### Requirement: Paths cannot leave the root
The system SHALL refuse, with nil, a message and error number 13, any path that is absolute, names a drive, a UNC, device or alternate-data-stream path, contains a NUL or control byte, is not valid UTF-8, or whose `..` segments lead above the root.

#### Scenario: Escape attempts
- **WHEN** a script calls `io.open` with each of `../x`, `a/../../x`, `/etc/passwd`, `\\server\share\x`, `\\?\C:\x`, `\\.\pipe\x`, `C:x`, `C:\x`, `a.txt:stream`, `a\0b` and the bytes FF FE
- **THEN** each call returns nil, a message and 13, and the port is never called

#### Scenario: Harmless dots
- **WHEN** a script opens `a/./b/../c.txt` and `a//c.txt`
- **THEN** both open `a/c.txt` under the root

### Requirement: Paths follow the same rules on every platform
The system SHALL refuse Windows device names, segments ending in a dot or a space, and the characters `< > " | ? *` on every platform, and SHALL treat both `/` and `\` as separators.

#### Scenario: Device names
- **WHEN** a script opens `con`, `NUL.txt`, `sub/COM1.log` and `lpt9` on Linux
- **THEN** each is refused as on Windows

#### Scenario: Backslash
- **WHEN** a script opens `dir\file.txt`
- **THEN** it opens `dir/file.txt` under the root

### Requirement: Links cannot lead out of a folder on disk
The system SHALL refuse to open, create, remove or rename through the default folder adapter any path whose resolved target, following symbolic links and junctions, lies outside the folder's resolved root.

#### Scenario: Link to outside
- **WHEN** the root contains a symbolic link `out` to a directory outside it, and a script opens `out/secret.txt`
- **THEN** the call returns nil, a message and 13

#### Scenario: Link that stays inside
- **WHEN** the root contains a link `alias` to its own subdirectory `real`, and a script opens `alias/a.txt`
- **THEN** it opens `real/a.txt`

### Requirement: File system failures are Lua results
The system SHALL turn every expected file system failure into `nil`, a message starting with the path the script gave, and a POSIX error number, as manual §5.7 describes, and SHALL NOT let it surface as a .NET exception.

#### Scenario: Missing file
- **WHEN** a script calls `io.open("missing.txt")`
- **THEN** it returns nil, `missing.txt: No such file or directory` and 2

#### Scenario: Read-only file system
- **WHEN** a host wraps a file system as read-only and a script opens a file for writing
- **THEN** it returns nil, a message ending in `Read-only file system` and 30
