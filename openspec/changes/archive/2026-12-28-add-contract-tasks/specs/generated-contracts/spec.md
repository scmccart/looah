## ADDED Requirements

### Requirement: Methods that return tasks run as jobs
The system SHALL run the function of a contract's method that returns `Task`, `Task<T>`, `ValueTask` or `ValueTask<T>` as a job on the scheduler that the host registered for the interface, and complete the task with the function's result.

#### Scenario: Waiting
- **WHEN** a host calls `OpenDoor("north")`, which returns `Task<int>`, and the script's `open_door` calls `wait(2)` and returns 3
- **THEN** the call returns once the function waits, and the task's result is 3 after the host has ticked 2 seconds

#### Scenario: Two schedulers
- **WHEN** two interfaces are registered with different schedulers of one engine, and the host ticks only one of them
- **THEN** only the functions of that one's interface go on

#### Scenario: No scheduler
- **WHEN** a host registers an interface that has such a method and gives no scheduler
- **THEN** `RegisterContract` throws an `ArgumentException` that says so

#### Scenario: Script error
- **WHEN** the function raises an error, before or after it waited, or the table has no such function, or the result doesn't convert
- **THEN** the call throws nothing, and the task fails with the `LuaException`

#### Scenario: Body
- **WHEN** such a method has a body in the interface and the table has nil for it
- **THEN** the caller gets the body's task
