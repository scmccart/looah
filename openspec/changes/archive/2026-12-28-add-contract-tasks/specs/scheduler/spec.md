## ADDED Requirements

### Requirement: Jobs that start jobs are contained
The system SHALL count each start of a job and each use of a contract as an instruction, run a due count hook before it, and let an exception that no script can catch pass any number of nested jobs.

#### Scenario: Endless starts
- **WHEN** a host function starts two jobs that each call it again, and the engine has a time limit
- **THEN** the script is stopped with a `LuaTimeLimitException`, although it runs no Lua instruction

#### Scenario: Exit from nested jobs
- **WHEN** a script on a thread with a 1 MB stack nests jobs as deep as it can, and the innermost calls a function that throws `LuaExitException`
- **THEN** the host's call throws that exception, no job is left, and the process goes on
