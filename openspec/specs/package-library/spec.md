# package-library Specification

## Purpose

Defines Lua 5.1's module system (manual §5.3) as looah provides it: `require`, `module` and the `package` table, with modules found only through sources the host supplies, in a fixed order.

## Requirements

### Requirement: The package functions are available
The system SHALL provide `require`, `module`, `package.loaded`, `loaders`, `preload`, `path`, `cpath`, `config`, `loadlib` and `seeall` as manual §5.3 describes them, once the host opens the package library.

#### Scenario: Reference corpus
- **WHEN** the conformance scripts under `tests/conformance/package` run with an in-memory module source holding their modules
- **THEN** their output equals PUC-Rio 5.1.5's recorded output with the same files in its directory and `package.path` set to the same templates

#### Scenario: Configuration string
- **WHEN** a script prints `string.format("%q", package.config)`
- **THEN** the output is the five lines `/`, `;`, `?`, `!` and `-`, quoted as 5.1.5 prints them

### Requirement: Modules come only from the host
The system SHALL find module source only through `package.preload`, the host's overrides, build-time compiled modules and the host's module source, and SHALL read no file and no environment variable on its own.

#### Scenario: No source
- **WHEN** a host opens the package library without a module source and a script calls `require("x")`
- **THEN** the error lists `no field package.preload['x']` and the `package.path` candidates as not found, and no file system is touched

#### Scenario: Module from the host's source
- **WHEN** the host's source holds `ui/button.lua` and a script calls `require("ui.button")`
- **THEN** that source is compiled with the chunk name `@ui/button.lua` and its result returned

### Requirement: Lookup follows a fixed order
The system SHALL keep 5.1's four loaders in `package.loaders`, in order: `preload`, the Lua loader, and two native loaders that always fail; and inside the Lua loader SHALL try the host's overrides, then the modules of the host's script set, then the module source.

#### Scenario: Override wins
- **WHEN** a module `ai` exists both as a host override and in the module source
- **THEN** `require("ai")` returns the override's result

#### Scenario: Override of a compiled module
- **WHEN** a module `ai` exists as a host override, in the host's script set and in the module source
- **THEN** `require("ai")` returns the override's result

#### Scenario: Compiled module
- **WHEN** a module `ui.button` is in the host's script set and in the module source, with no override
- **THEN** `require("ui.button")` returns the result of the set's script, and the module source isn't asked

#### Scenario: Loader count
- **WHEN** a script reads `#package.loaders`
- **THEN** the result is 4

#### Scenario: Native libraries
- **WHEN** a script calls `package.loadlib("x", "y")`
- **THEN** it returns nil, `dynamic libraries not enabled; check your Lua installation` and `absent`

### Requirement: Paths in package.path pass the path policy
The system SHALL pass each candidate built from `package.path` through the same path policy as files, and SHALL skip candidates the policy refuses.

#### Scenario: Escaping template
- **WHEN** a script sets `package.path = "../?.lua"` and calls `require("x")`
- **THEN** the module source is never asked for `../x.lua`, and the error says the module was not found

### Requirement: require caches and detects loops as 5.1.5 does
The system SHALL return the value in `package.loaded` without loading again, store `true` when a loader returns nothing, and raise "loop or previous error loading module 'x'" for a module that requires itself or failed to load before.

#### Scenario: Nothing returned
- **WHEN** a preload function returns nothing and a script calls `require("m")`
- **THEN** `require` returns true and `package.loaded.m` is true

#### Scenario: Failed load
- **WHEN** a module's loader raises an error and the script calls `require` for it twice
- **THEN** the first call raises the loader's error and the second raises `loop or previous error loading module 'm'`

#### Scenario: Syntax error in a module
- **WHEN** the module source holds `bad.lua` containing `x =`
- **THEN** `require("bad")` raises `error loading module 'bad' from file 'bad.lua':` followed by the diagnostic

### Requirement: A module's main chunk may yield
The system SHALL run a loaded module's main chunk without nesting a .NET call, so that it may yield inside a coroutine.

#### Scenario: Yield while loading
- **WHEN** a coroutine calls `require` on a module whose main chunk yields, and is resumed
- **THEN** `require` returns the module's result after the resume

### Requirement: module sets up its table and its caller's environment
The system SHALL make `module(name, ...)` create or reuse the module table with `_NAME`, `_M` and `_PACKAGE`, register it in `package.loaded` and the globals, apply its options, and set the calling function's environment to it.

#### Scenario: seeall
- **WHEN** a chunk calls `module("mm", package.seeall)` and then assigns `x = 1` and calls `print`
- **THEN** `mm.x` is 1, `_M == mm`, and `print` is found through the globals

#### Scenario: Name conflict
- **WHEN** the global `x` is the number 1 and a chunk calls `module("x")`
- **THEN** the error message is `name conflict for module 'x'`
