# math-library Specification

## Purpose

Defines Lua 5.1's `math` library (manual §5.6) as looah provides it, and the engine's pseudo-random generator, which repeats exactly for a given seed and never reads the clock.

## Requirements

### Requirement: The math functions are available
The system SHALL provide every function and constant of manual §5.6, and `math.mod` as PUC-Rio 5.1.5 builds it by default, once the host opens the math library, and SHALL include it in the safe set.

#### Scenario: Reference corpus
- **WHEN** the conformance scripts under `tests/conformance/math` run
- **THEN** their output equals PUC-Rio 5.1.5's recorded output

#### Scenario: Edge values
- **WHEN** a script prints `math.floor(-0.5)`, `math.ceil(-0.5)`, `math.fmod(-7, 3)`, `math.frexp(8)`, `math.ldexp(0.5, 4)` and `math.huge`
- **THEN** the output is `-1`, `-0`, `-1`, `0.5 4`, `8` and `inf`

#### Scenario: Missing argument
- **WHEN** a script calls `math.max()`
- **THEN** the message contains `bad argument #1 to 'max' (number expected, got no value)`

### Requirement: Random numbers belong to the engine
The system SHALL give each engine its own generator, so that one engine's draws or seeding never change another's sequence.

#### Scenario: Two engines
- **WHEN** two engines with the same seed draw numbers, and one of them also draws in between
- **THEN** each engine's sequence is the same as when it runs alone

### Requirement: Random sequences depend only on the seed
The system SHALL produce the same sequence for the same seed on every platform, in every tier and in every run, starting from a seed the host sets through the engine options, and SHALL NOT read the clock or any entropy source.

#### Scenario: Host seed
- **WHEN** two engines are created with `RandomSeed = 42` and each prints `math.random()` 100 times
- **THEN** both print the same 100 numbers

#### Scenario: Default seed
- **WHEN** a script that never calls `randomseed` runs twice in new engines with default options
- **THEN** both runs print the same numbers

#### Scenario: Seeding from a script
- **WHEN** a script calls `math.randomseed(7)` and draws, then calls `math.randomseed(7)` again and draws
- **THEN** the two draws are the same

### Requirement: Random ranges follow manual §5.6
The system SHALL return a number in [0, 1) for `random()`, an integer in [1, m] for `random(m)` and in [m, n] for `random(m, n)`, raise "interval is empty" for an empty range, and "wrong number of arguments" for more than two.

#### Scenario: Empty interval
- **WHEN** a script calls `math.random(3, 1)`
- **THEN** the message contains `bad argument #2 to 'random' (interval is empty)`

#### Scenario: Too many arguments
- **WHEN** a script calls `math.random(1, 2, 3)`
- **THEN** the error message is `wrong number of arguments`

#### Scenario: Seed without an argument
- **WHEN** a script calls `math.randomseed()`
- **THEN** the message contains `bad argument #1 to 'randomseed' (number expected, got no value)`

### Requirement: The host can save and restore the generator
The system SHALL let the host read the generator's state and restore it later, so that a saved game continues the same sequence.

#### Scenario: Save and restore
- **WHEN** the host saves the state, the script draws 10 numbers, the host restores the state and the script draws 10 more
- **THEN** both sets of 10 are equal

### Requirement: Math calls allocate nothing
The system SHALL NOT allocate on a warm engine for any `math` function.

#### Scenario: Warm calls
- **WHEN** each `math` function runs 10,000 times after warm-up
- **THEN** `GC.GetAllocatedBytesForCurrentThread` shows zero bytes
