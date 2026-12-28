## MODIFIED Requirements

### Requirement: The skills cover hosts, untrusted scripts and Lua
`looah-embedding` SHALL cover installing, running scripts, handling errors, connecting .NET and Lua, jobs, compiling, and every build error. `looah-sandboxing` SHALL give a setup that stops an endless loop, and a checklist for hosts. `looah-scripting` SHALL cover the dialect and how scripts use .NET objects.

#### Scenario: A script that never ends
- **WHEN** an agent adds mods to a game with the sandboxing skill
- **THEN** the skill sets the engine's time limit, which a script's `pcall` can't catch, and says where the host has to expect its exception

#### Scenario: A build error
- **WHEN** the build reports one of `LUA001` to `LUA017`
- **THEN** the embedding skill says what it means and what to do
