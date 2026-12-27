## MODIFIED Requirements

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
