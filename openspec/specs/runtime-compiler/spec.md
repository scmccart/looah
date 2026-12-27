# runtime-compiler Specification

## Purpose

Compiling hot Lua functions to .NET code while they run, for hosts that turn it on: when it happens, that scripts can't tell, and what bounds it.

## Requirements

### Requirement: The host turns the compiler on
The system SHALL compile Lua functions at run time only in an engine whose options have a compiler. An engine without one SHALL run every function in the interpreter.

#### Scenario: Default engine
- **WHEN** an engine is created without a compiler and a function is called 100,000 times
- **THEN** nothing is compiled

#### Scenario: Engine with a compiler
- **WHEN** an engine has a compiler and a function reaches the call threshold
- **THEN** the function is compiled, and later calls run the compiled code

### Requirement: Compiled code behaves as the interpreter does
The system SHALL give the same results, output, error messages, line numbers and tracebacks whether a function is compiled, interpreted or changes from one to the other while it runs. The only exception is the line that a traceback of "not enough memory" gives for the running function, which isn't exact in either.

#### Scenario: Conformance
- **WHEN** the conformance corpus and the official Lua 5.1 suite run with every function compiled at its first call
- **THEN** each gives what it gives in the interpreter

#### Scenario: Error in compiled code
- **WHEN** a compiled function adds a table and a number inside `pcall`
- **THEN** the message has the same text, position and variable name as in the interpreter

#### Scenario: Yield through compiled code
- **WHEN** a coroutine yields from a function that compiled functions called, and is resumed
- **THEN** it continues where it left off, and the compiled functions run compiled again

### Requirement: Hot loops move into compiled code
The system SHALL count loop iterations as well as calls, and SHALL continue a running loop in compiled code once it is available.

#### Scenario: One long loop
- **WHEN** a main chunk that is called once runs a loop of ten million iterations
- **THEN** most of the iterations run compiled

### Requirement: Limits hold in compiled code
The system SHALL apply the engine's limits on call depth, stack, nesting and memory to compiled code as to interpreted code, and no script SHALL be able to overflow the .NET stack through it.

#### Scenario: Unbounded recursion
- **WHEN** a compiled function calls itself without end on a thread with a 256 KB stack
- **THEN** a "stack overflow" error is raised at the same depth as in the interpreter, and the engine stays usable

#### Scenario: Memory limit
- **WHEN** compiled code adds to a table without end
- **THEN** "not enough memory" is raised as in the interpreter

### Requirement: Hooks work with a compiler
The system SHALL run a thread that has a hook so that every event comes as it does without a compiler.

#### Scenario: Instruction budget
- **WHEN** a host sets a count hook and runs a loop without end whose function is compiled
- **THEN** the hook runs after the same number of instructions as without a compiler

#### Scenario: Hook set while compiled code runs
- **WHEN** a .NET function that compiled code calls sets a hook
- **THEN** the hook is in effect when that function returns

### Requirement: Compiled code is bounded
The system SHALL limit the compiled code an engine holds, and SHALL make room again when the functions it belongs to are collected. At the limit, functions SHALL run in the interpreter.

#### Scenario: Endless loading
- **WHEN** a script loads and heats new functions without end and drops them
- **THEN** the compiled code held stays within the limit, and functions are still compiled

### Requirement: Compiled code doesn't allocate by itself
The system SHALL run compiled calls, arithmetic, table access and loops without allocating in steady state.

#### Scenario: Recursive function
- **WHEN** a compiled `fib(25)` runs again
- **THEN** no bytes are allocated

### Requirement: Builds without dynamic code leave the compiler out
The system SHALL let a host guard the compiler so that a NativeAOT build, or one with the feature switch `Looah.IlTier` off, contains none of it and has no trim or AOT warnings.

#### Scenario: NativeAOT
- **WHEN** a program that turns the compiler on behind the documented check is published with NativeAOT
- **THEN** there are no warnings and scripts run in the interpreter
