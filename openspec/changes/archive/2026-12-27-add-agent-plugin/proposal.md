# Proposal

## Why

Many hosts and mods will be written with a coding agent, and agents don't know looah. They would guess an API from other Lua engines.

## What Changes

- **An agent plugin, `looah`,** for Claude Code and Antigravity, installed from this repository. It has three skills: embedding looah, running untrusted scripts, and writing Lua for it.
- **Its sources and built packages** follow the maintainer's `agent-plugins` repository, with the same build tool.
- **Tests run its samples,** and CI checks that the packages are current.

**Out of scope:** language servers, hooks or MCP servers in the plugin, and listing it in other marketplaces.

This follows the guide and the packages, as preparation of the first release.

## Capabilities

### New Capabilities
- `agent-plugin`: what the plugin teaches, how it is installed, and what keeps it right.

### Modified Capabilities

None.

## Impact

- **New:** `plugins/`, `.claude-plugin/marketplace.json`, `tools/plugins/`, `docs/guide/agent-plugin.md`, `PluginExampleTests`.
- **Changed:** a job in `ci.yml`, `EmbeddingSampleTests` and `DocumentLinkTests` also read the plugin.
- **No product code or public API changes.**
