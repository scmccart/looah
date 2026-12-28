## ADDED Requirements

### Requirement: Running time can be limited
The system SHALL let a host set how long scripts may run each time the host calls into the engine, on a clock of its choice, and SHALL stop a script that runs longer in a way that no script can catch. The limit SHALL hold in coroutines, scheduled jobs, handlers and finalizers, and SHALL be off by default. It is passed by at most the time that 1,000 instructions, with the library calls among them, take.

#### Scenario: Endless loop
- **WHEN** a script runs `while true do pcall(function() while true do end end) end` under a limit of 50 ms
- **THEN** the host's call throws `LuaTimeLimitException`, and the engine stays usable

#### Scenario: Each call from the host
- **WHEN** a host makes ten calls that each take more than half of the limit
- **THEN** none is stopped

#### Scenario: A script can't renew its time
- **WHEN** a script calls again and again a .NET function that calls back into the engine
- **THEN** the time of those calls is the script's, and it is stopped
