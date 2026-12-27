## MODIFIED Requirements

### Requirement: Hooks work with a compiler
The system SHALL run a thread that has a hook so that every event comes as it does without a compiler: before the same instruction, with the same stack. A hook that has only count events SHALL NOT keep functions from being compiled and running compiled.

#### Scenario: Instruction budget
- **WHEN** a host sets a count hook and runs a loop without end whose function is compiled
- **THEN** the hook runs after the same number of instructions as without a compiler

#### Scenario: Compiled under a budget
- **WHEN** a host sets a hook for every million instructions and a script runs a loop of ten million iterations
- **THEN** most of the iterations run compiled

#### Scenario: Memory measured under a budget
- **WHEN** a script with a memory limit and a count hook fills tables until the engine measures its memory
- **THEN** the measurement comes out of the countdown, and the next event comes where it does without a compiler

#### Scenario: Hook set while compiled code runs
- **WHEN** a .NET function that compiled code calls sets a hook
- **THEN** the hook is in effect when that function returns

#### Scenario: Other events added while compiled code runs
- **WHEN** a function that runs compiled under a count hook calls one that sets a hook with line events
- **THEN** the line events come from the next line on, as without a compiler
