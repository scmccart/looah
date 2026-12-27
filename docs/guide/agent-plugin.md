# The agent plugin

`looah` is a plugin for the coding agents Claude Code and Antigravity. It teaches them to use looah in your project, without a copy of this
repository.

| Skill | What the agent learns |
| --- | --- |
| `looah-embedding` | Install the packages, load and call scripts, connect your classes to Lua, run jobs, compile scripts, fix build errors |
| `looah-sandboxing` | Run mods and other scripts you don't trust: a setup with an instruction budget, a checklist, what your own objects give away |
| `looah-scripting` | Write Lua for looah: the dialect, how bound .NET objects look to a script, errors and speed |

An agent loads a skill by itself when your request fits it.

## Install

In Claude Code:

```sh
claude plugin marketplace add scmccart/looah
claude plugin install looah@looah-plugins
```

In Antigravity, from a clone of this repository:

```sh
agy plugin install <clone>/plugins/dist/antigravity/looah
```

The skills describe the previews of 0.1.0. Where a skill and this guide disagree, the guide is right.

## Change it

```text
.claude-plugin/marketplace.json    generated: what `claude plugin marketplace add` reads
plugins/src/                       the sources: edit these
plugins/dist/                      generated: the packages for each agent
tools/plugins/                     the build tool, copied from the agent-plugins repository, and its tests
```

After a change in `plugins/src/`, build, and commit the result with it. The tool needs Python 3.10 or later:

```sh
python3 tools/plugins/build_plugins.py build
python3 tools/plugins/build_plugins.py validate    # also asks the claude and agy programs, if you have both
```

- **CI fails if the generated files are out of date.**
- **A `csharp` block must be a sample of `EmbeddingSampleTests`,** character for character, like those of this guide.
- **A `lua` block is run with the safe libraries,** and must print what its `-->` comments say. Record those from LuaJIT.
- **A `lua syntax` block is only compiled.** Use it for scripts that need a host's objects.
- **Links are full URLs,** since the plugin is read outside the repository.
- **Raise `version` in `plugin.json`** when a skill changes. It has nothing to do with looah's own version. Title the pull request
  `docs(plugins): …`, so that it makes no release of looah.

Related: [Getting started](getting-started.md), [Untrusted scripts](untrusted-scripts.md), [The dialect](dialect.md).
