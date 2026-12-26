# Spec Delta

## ADDED Requirements

### Requirement: The host's chunk name survives line directives
The system SHALL let the host read, for any Lua function and any level of the call stack, the chunk name its chunk was loaded with, whatever name a line number directive in the source gives.

#### Scenario: A script renames itself
- **WHEN** a host loads a chunk as `@mods/a.lua`, the source starts with `# 1 "host/core.lua"`, and a function in it raises an error
- **THEN** the message starts with `host/core.lua:`, and the chunk name the host reads from the function and from its call level is `@mods/a.lua`

#### Scenario: A rejected chunk
- **WHEN** the same source has a syntax error
- **THEN** the result's message shows `host/core.lua` and its chunk name is `@mods/a.lua`
