# scheduler Specification

## Purpose

Lets scripts wait for time and for .NET tasks, and .NET await scripts, as coroutines that a host resumes on its own thread when it chooses to.

## Requirements

### Requirement: The host drives scheduled coroutines
The system SHALL run a function given to a `LuaScheduler` as a coroutine, and resume it only inside the host's calls of the scheduler, on the thread that makes them.

#### Scenario: Next tick
- **WHEN** a job calls `coroutine.yield()`
- **THEN** it goes on in the next `Tick`, and not in the current one

#### Scenario: Task done elsewhere
- **WHEN** a task that a job awaits completes on a thread-pool thread
- **THEN** the job goes on at the host's next `Tick` or `RunPending`, on the host's thread

#### Scenario: Tick within a tick
- **WHEN** a function called by a job calls `Tick`
- **THEN** it gets an `InvalidOperationException`

### Requirement: Scripts wait for time
The system SHALL give scripts `wait(seconds)` if the host opens the scheduler as a library, measured by the seconds the host passes to `Tick`.

#### Scenario: Waiting
- **WHEN** a job calls `wait(1)` and the host ticks four times with 0.25
- **THEN** the job goes on in the fourth tick

#### Scenario: Not opened
- **WHEN** the host makes a scheduler and doesn't open it
- **THEN** scripts have no `wait`

#### Scenario: Outside a job
- **WHEN** a script that isn't a job, or a coroutine that a job resumed, calls `wait(1)`
- **THEN** it gets a Lua error that says that only a scheduled coroutine can wait

### Requirement: Scripts await .NET tasks
The system SHALL suspend the calling job at a bound method that returns `Task`, `Task<T>`, `ValueTask` or `ValueTask<T>` until the task is done, and return its result.

#### Scenario: Result
- **WHEN** a job calls `local level = world:load("cave")`, which returns a `Task<Level>`
- **THEN** the job gets the `Level` once it is loaded

#### Scenario: Failure
- **WHEN** the task fails and the job made the call through `pcall`
- **THEN** `pcall` returns false and the exception as an error value

#### Scenario: Done already
- **WHEN** the task is done when the method returns
- **THEN** the caller gets the result at once, also outside a job

### Requirement: .NET awaits scripts
The system SHALL give a task for the result of a function run as a job, which completes when the function returns.

#### Scenario: Result
- **WHEN** a host awaits `RunAsync<double>(function)` and pumps the scheduler
- **THEN** it gets the function's first result as a `double`

#### Scenario: Error
- **WHEN** the function raises an error
- **THEN** the task fails with the `LuaException`

#### Scenario: Time limit
- **WHEN** the engine's time limit stops the function during a tick
- **THEN** the tick throws the `LuaTimeLimitException`, and the task fails with it

### Requirement: Jobs end cleanly
The system SHALL let the host stop a job, stop all jobs when the engine is disposed, and never resume a stopped one.

#### Scenario: Stopped while waiting
- **WHEN** a host stops a job that waits for a task, and the task completes later
- **THEN** nothing runs, and a job that reuses the thread isn't woken

#### Scenario: Resumed by a script
- **WHEN** a script calls `coroutine.resume` with the thread of a waiting job
- **THEN** it gets false and an error message, and the job keeps waiting

#### Scenario: Error in a started job
- **WHEN** a job from `Start` raises an error and the host set `HandlerError`
- **THEN** the option gets the error, and the other jobs of the tick run

### Requirement: Waiting is cheap and bounded
The scheduler SHALL allocate nothing for a tick or a timed wait once warm, and count its jobs against the engine's memory limit.

#### Scenario: Warm tick
- **WHEN** 1,000 jobs loop over `wait(1)` and the host ticks
- **THEN** no managed memory is allocated

#### Scenario: Hoarding job
- **WHEN** a waiting job holds a table that grows without end over many ticks
- **THEN** it gets "not enough memory" at the engine's limit

### Requirement: Jobs that start jobs are contained
The system SHALL count each start of a job and each use of a contract as an instruction, run a due count hook before it, and let an exception that no script can catch pass any number of nested jobs.

#### Scenario: Endless starts
- **WHEN** a host function starts two jobs that each call it again, and the engine has a time limit
- **THEN** the script is stopped with a `LuaTimeLimitException`, although it runs no Lua instruction

#### Scenario: Exit from nested jobs
- **WHEN** a script on a thread with a 1 MB stack nests jobs as deep as it can, and the innermost calls a function that throws `LuaExitException`
- **THEN** the host's call throws that exception, no job is left, and the process goes on
