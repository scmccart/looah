# Design

The layers don't change: nothing in `src/` knows of the plugin. The reasons and alternatives are in D-104.

## D1 Three skills

`looah-embedding` is for the host's C#, `looah-sandboxing` for hosts that run others' scripts, `looah-scripting` for the Lua. Each has the common cases in `SKILL.md`. Embedding and scripting have the rest in `references/`, which an agent reads when it needs them.

## D2 Sources and packages

`plugins/src/` is edited by hand. `tools/plugins/build_plugins.py`, copied unchanged from `agent-plugins`, makes `plugins/dist/claude`, `plugins/dist/antigravity` and `.claude-plugin/marketplace.json`. They are committed, since agents install from the repository.

## D3 Samples

A C# block must be in `EmbeddingSampleTests`, as the guide's must. A Lua block runs with the safe libraries and prints what its comments say. One that needs a host's objects is marked `lua syntax`, and only compiled.
