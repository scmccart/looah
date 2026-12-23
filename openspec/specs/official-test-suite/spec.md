# official-test-suite Specification

## Purpose

Defines how looah uses the official Lua 5.1 test suite as its conformance gate: vendored unmodified, run on every tier, with every line that can't pass listed with a reason.

## Requirements

### Requirement: The suite is vendored unmodified
The system SHALL keep the files of `lua5.1-tests.tar.gz` byte for byte as distributed, with Lua's licence and the archive's source and SHA-256, and SHALL fail its tests if any vendored file changes.

#### Scenario: Edited file
- **WHEN** a byte of a vendored suite file is changed
- **THEN** the manifest test fails and names the file

### Requirement: Every suite file runs on every tier
The system SHALL run each file `all.lua` lists as its own test on every tier, with `_U` set and the libraries the suite needs, and pass a file only when it reaches its end without an uncaught error.

#### Scenario: Passing file
- **WHEN** the runner runs `sort.lua` on the interpreter tier
- **THEN** the file completes with no error and its test passes

#### Scenario: A new tier
- **WHEN** a tier is added to the tier list
- **THEN** every suite file runs on it with no change to the runner

#### Scenario: NativeAOT
- **WHEN** the NativeAOT harness runs the suite
- **THEN** every file that passes under the JIT passes, and the harness prints the same results

### Requirement: Skips name their lines and their reason
The system SHALL skip only lines or files listed in the skip list with a content hash, a category from a fixed set (`internal`, `standalone`, `bytecode`, `gc`, `luajit`, `limit`, `platform`) and a reason, and SHALL fail when a listed line's text no longer matches its hash.

#### Scenario: Moved line
- **WHEN** a skip entry's line range no longer holds the text its hash was taken from
- **THEN** the runner fails that file with a message naming the entry

#### Scenario: Internal tests
- **WHEN** the runner reaches `api.lua`
- **THEN** it is skipped as a whole file with the category `internal`, and the test output shows the reason

### Requirement: The suite runs hermetically
The system SHALL run the suite with files in a temporary copy of its directory, a fake clock, and a process port that runs no command, so that no run depends on or changes anything outside it.

#### Scenario: Files test
- **WHEN** `files.lua` creates, writes and removes files
- **THEN** it does so only inside the temporary copy, which is deleted afterwards

### Requirement: Results are reported by category
The system SHALL report, for each tier, the number of files run and passed and the number of skipped lines per category, in the milestone's benchmark report.

#### Scenario: M2 report
- **WHEN** `docs/benchmarks/m2.md` is written
- **THEN** it holds those counts for the interpreter under the JIT and under NativeAOT
