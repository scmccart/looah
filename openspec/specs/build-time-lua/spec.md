# build-time-lua Specification

## Purpose

Compile a project's Lua scripts to C# when it is built, in sets that the host names, so that they run faster where there is no dynamic code (NativeAOT) and behave exactly as they do from source.

## Requirements

### Requirement: A marked class is a set of the project's scripts
The system SHALL give a static partial class marked with `LuaScriptsAttribute` a set of the `.lua` files among the project's additional files under the folder it names. Each script SHALL have the module name and the chunk name that `require` gives a file at that path with the default `package.path`.

#### Scenario: Names
- **WHEN** a set's folder has `ai.lua`, `ui/button.lua` and `ui/init.lua`
- **THEN** its modules are `ai`, `ui.button` and `ui`, and an error in the second is reported at `ui/button.lua` and its line

#### Scenario: Syntax error
- **WHEN** a script of a set has a syntax error
- **THEN** the build fails with the message looah gives at run time, at the script's file and line

#### Scenario: Two files for one module
- **WHEN** a set's folder has `ui.lua` and `ui/init.lua`
- **THEN** the build fails and names both

#### Scenario: Not UTF-8
- **WHEN** a script of a set has bytes that aren't UTF-8 text
- **THEN** the build fails at that script

### Requirement: Scripts of a set behave as from source
The system SHALL run a script loaded from a set with the results, error messages, tracebacks, memory limits, yields and hook events that it has when loaded from its source.

#### Scenario: Conformance
- **WHEN** the conformance corpus runs from a set
- **THEN** each script's output is the recorded output

#### Scenario: Yield in a generated function
- **WHEN** a generated function's callee yields and is resumed
- **THEN** the function goes on after the call

#### Scenario: Instruction budget
- **WHEN** a host sets a count hook and runs a script of a set
- **THEN** each event comes at the same instruction as from source

### Requirement: Generated code needs no code generation at run time
The system SHALL run the generated functions of a set in an engine without a compiler, under NativeAOT and trimming, with no warnings from either.

#### Scenario: NativeAOT
- **WHEN** a NativeAOT host loads a script from a set and calls its functions
- **THEN** the generated functions run, not the interpreter

### Requirement: Generated code that doesn't fit isn't used
The system SHALL interpret a script whose generated code was made from other instructions than the runtime's own for the same source.

#### Scenario: Another version of looah
- **WHEN** a library with a set was built with a looah whose compiler gives other instructions
- **THEN** its scripts load and run interpreted

### Requirement: Functions too long to optimize stay interpreted
The system SHALL generate no code for a function that .NET wouldn't optimize, and SHALL say so in the build at the function's line, without a warning. The script's other functions SHALL be compiled.

#### Scenario: Long function
- **WHEN** a script has a function of thousands of instructions and a short one
- **THEN** the build has an information message at the long one, and both give the results they give from source

### Requirement: Debug builds interpret
The system SHALL generate no code for functions when the project is compiled without optimization. The scripts SHALL still be in the set.

#### Scenario: Debug build
- **WHEN** a project with a set is built in its Debug configuration
- **THEN** its scripts run interpreted, with the same results
