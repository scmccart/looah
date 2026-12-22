# os-library Specification

## Purpose

Defines Lua 5.1's `os` library (manual §5.8) as looah provides it: in separate pieces, each opened with the host port it needs, so that granting the clock never grants files, the environment or the process.

## Requirements

### Requirement: The os functions come in pieces with their ports
The system SHALL provide `os.clock`, `date`, `difftime`, `time` and `setlocale` with a clock port; `os.remove`, `rename` and `tmpname` with a file system; `os.getenv` with an environment port; and `os.execute` and `os.exit` with a process port, and SHALL define no `os` function whose piece the host didn't open.

#### Scenario: Clock only
- **WHEN** a host opens only the clock piece
- **THEN** `os.time` is a function and `os.remove`, `os.getenv`, `os.execute` and `os.exit` are nil

#### Scenario: Reference corpus
- **WHEN** the conformance scripts under `tests/conformance/os` run with a fake clock and a fixed time zone
- **THEN** their output equals PUC-Rio 5.1.5's recorded output under the same `TZ`

### Requirement: Time comes from the host's clock
The system SHALL take `os.time()`, `os.date()` and `os.clock()` from the clock port, and its time zone from the same port, and SHALL NOT read the system clock.

#### Scenario: Fake clock
- **WHEN** a host passes a fake clock set to 2000-01-01 00:00:00 UTC and a script prints `os.time()` and `os.date("!%Y-%m-%d %H:%M:%S")`
- **THEN** it prints 946684800 and `2000-01-01 00:00:00`

#### Scenario: Clock that doesn't move
- **WHEN** the fake clock is not advanced and a script calls `os.clock()` twice around a long loop
- **THEN** both calls return the same number

### Requirement: Dates and times follow C's mktime and strftime
The system SHALL normalise the fields of `os.time(t)` as C's `mktime` does in the clock's time zone, and format `os.date` as the C locale's `strftime` does, including `*t` and the `!` prefix.

#### Scenario: Normalised fields
- **WHEN** a script calls `os.time{year = 2000, month = 13, day = 1, hour = 12}` in UTC
- **THEN** the result equals `os.time{year = 2001, month = 1, day = 1, hour = 12}`

#### Scenario: Date table
- **WHEN** a script reads `os.date("!*t", 0)`
- **THEN** the fields are year 1970, month 1, day 1, hour 0, min 0, sec 0, wday 5, yday 1 and isdst false

### Requirement: Only the C locale exists
The system SHALL accept only `"C"`, `"POSIX"` and `""` in `os.setlocale`, returning `C`, and return nil for any other locale.

#### Scenario: Unknown locale
- **WHEN** a script calls `os.setlocale("de_DE")`
- **THEN** it returns nil

### Requirement: Exiting is the host's decision
The system SHALL pass `os.exit`'s code to the host's process port, and, when the port returns, unwind the script to the host with an exception carrying the code that no protected call catches.

#### Scenario: Host keeps running
- **WHEN** a host's process port records the code and returns, and a script calls `pcall(os.exit, 3)`
- **THEN** the host's call fails with an exit exception carrying 3, and the `pcall` never returns

#### Scenario: No process port
- **WHEN** a host opens every other piece and a script reads `os.exit`
- **THEN** it is nil

### Requirement: Environment variables come from the host
The system SHALL answer `os.getenv` from the host's environment port only.

#### Scenario: Allow-list
- **WHEN** a host's port answers only `GAME_LANG` and a script reads `os.getenv("PATH")` and `os.getenv("GAME_LANG")`
- **THEN** it gets nil and the host's value
