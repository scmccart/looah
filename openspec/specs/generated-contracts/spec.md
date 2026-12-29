# generated-contracts Specification

## Purpose

.NET interfaces marked `[LuaContract]`, implemented by a script's table through a generated class, so that a host calls a script's objects as its own.

## Requirements

### Requirement: A Lua table implements a marked interface
The system SHALL generate, for an interface marked `[LuaContract]`, a class that implements it by calling the functions of a Lua table with the table as the first argument.

#### Scenario: Lua class
- **WHEN** a host converts an instance of a Lua class, whose methods are in its metatable's `__index`, to `IEnemyAi` and calls `Score(5, "you")`
- **THEN** the class's `score` runs with the instance as `self`, and its result is converted to the method's type

#### Scenario: Without self
- **WHEN** the interface is marked `PassSelf = false`
- **THEN** the function gets only the method's arguments

#### Scenario: Property
- **WHEN** the interface has a property `Name { get; set; }`
- **THEN** it reads and writes the table's `name`, through metamethods if the table has them

#### Scenario: Inherited interface
- **WHEN** a marked interface extends `IDisposable` and the host disposes the object
- **THEN** the table's `dispose` runs

### Requirement: Contracts convert like other types
The system SHALL convert a table to a marked interface wherever a table can be converted to a .NET type, and give the same table back.

#### Scenario: Parameter
- **WHEN** a script passes a table to a bound method that takes an `IPlugin`
- **THEN** the method gets an object that calls the table's functions

#### Scenario: Round trip
- **WHEN** the host gives that object to a script
- **THEN** it is the table the script passed

#### Scenario: Other implementation
- **WHEN** the host gives a script a C# object that implements the interface
- **THEN** the conversion fails with an exception that says the object has no table

### Requirement: Members with a body are optional
The system SHALL run the interface's default implementation of a member for which the table has nil.

#### Scenario: Default
- **WHEN** `OnTick` has a body in the interface and the table has no `on_tick`
- **THEN** the body runs, and other members it calls reach the script's functions

#### Scenario: Missing member
- **WHEN** a member without a body is called and the table has nil for it
- **THEN** the caller gets a `LuaException` that names the member and the interface

#### Scenario: Endless bodies
- **WHEN** a body uses the same member of another table, and a script's table refers to itself there
- **THEN** the caller gets a `LuaException` "C stack overflow" at the engine's nesting limit, and the process goes on

### Requirement: What can't be in a contract is a build error
The system SHALL report an interface that can't be a contract (LUA013), and each member that a table can't implement (LUA004, LUA001, LUA003), at its place. A member with a body SHALL be left to it if it is marked `[LuaIgnore]`, or if it is of another assembly's interface.

#### Scenario: Event
- **WHEN** a marked interface has an event with a body
- **THEN** the build fails with LUA004 at the event, which names `[LuaIgnore]`

#### Scenario: Ignored
- **WHEN** that event is marked `[LuaIgnore]`
- **THEN** the interface builds, and using the event runs its body

### Requirement: Errors reach the caller
The system SHALL throw a `LuaException` from the interface's member if the function raises an error or its result doesn't convert.

#### Scenario: Wrong result
- **WHEN** `score` returns a string and the method returns `double`
- **THEN** the caller gets an error that names the function and both types

### Requirement: Contracts are bounded
A contract SHALL count against the engine's memory limit while the host has it, and calling one SHALL count toward the count hook and allocate nothing once warm for numbers and booleans.

#### Scenario: Hoarding host object
- **WHEN** a script passes new tables without end to a bound method that keeps them as contracts
- **THEN** it gets "not enough memory" at the engine's limit

#### Scenario: Warm call
- **WHEN** a host calls `Score(1, 2)` in a loop
- **THEN** no managed memory is allocated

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
