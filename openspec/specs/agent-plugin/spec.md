# agent-plugin Specification

## Purpose

What the `looah` plugin teaches coding agents, how they install it from this repository, and what keeps its packages and samples right.

## Requirements

### Requirement: The repository ships the looah plugin
The repository SHALL ship one agent plugin, `looah`, that Claude Code installs by adding the repository as a marketplace, and Antigravity from a clone.

#### Scenario: Install in Claude Code
- **WHEN** a user adds the repository as a marketplace and installs `looah` from it
- **THEN** the skills `looah-embedding`, `looah-sandboxing` and `looah-scripting` are available

#### Scenario: Install in Antigravity
- **WHEN** a user installs the Antigravity package from a clone of the repository
- **THEN** the same three skills are available

### Requirement: Both packages are built from one source
The packages and the marketplace file SHALL be generated from `plugins/src/`, and CI SHALL fail when the committed ones differ from a fresh build.

#### Scenario: Stale output
- **WHEN** a skill's source changes and the packages aren't rebuilt
- **THEN** CI fails and names the files

### Requirement: The skills cover hosts, untrusted scripts and Lua
`looah-embedding` SHALL cover installing, running scripts, handling errors, connecting .NET and Lua, jobs, compiling, and every build error. `looah-sandboxing` SHALL give a setup that stops an endless loop, and a checklist for hosts. `looah-scripting` SHALL cover the dialect and how scripts use .NET objects.

#### Scenario: A script that never ends
- **WHEN** an agent adds mods to a game with the sandboxing skill
- **THEN** the skill sets the engine's time limit, which a script's `pcall` can't catch, and says where the host has to expect its exception

#### Scenario: A build error
- **WHEN** the build reports one of `LUA001` to `LUA017`
- **THEN** the embedding skill says what it means and what to do

### Requirement: Skills stand alone
Each skill SHALL be usable without a copy of the repository. Links SHALL be full URLs.

#### Scenario: Installed in another project
- **WHEN** an agent reads a skill in a project that uses looah's packages
- **THEN** what it needs is in the plugin's files, and links to more depth open on the web

### Requirement: The skills' samples are tested
Every C# sample SHALL be one that the repository's tests compile and run. Every Lua example SHALL run on looah and print what it says, or, if it needs a host's objects, compile.

#### Scenario: A change breaks an example
- **WHEN** a change to looah makes a Lua example print something else
- **THEN** the tests of that change fail and show the page and the difference
