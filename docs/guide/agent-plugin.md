# The agent plugin

`looah` is a plugin for the coding agents Claude Code and Antigravity. It teaches them to use looah in your project, without a copy of this
repository.

| Skill | What the agent learns |
| --- | --- |
| `looah-embedding` | Install the packages, load and call scripts, connect your classes to Lua, run jobs, compile scripts, fix build errors |
| `looah-sandboxing` | Run mods and other scripts you don't trust: a setup with a time limit, a checklist, what your own objects give away |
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

1. **Edit `plugins/src/`,** by the rules below.
2. **Raise the [version](#version-it)** in `plugins/src/plugins/looah/plugin.json`.
3. **Build and check.** The tool needs Python 3.10 or later:

   ```sh
   python3 tools/plugins/build_plugins.py build
   python3 tools/plugins/build_plugins.py validate    # also asks the claude and agy programs, if you have both
   ```

4. **Run the tests of the samples and links:**

   ```sh
   dotnet test --project tests/Looah.StdLib.Tests -c Release -- --filter-class '*PluginExampleTests' --filter-class '*EmbeddingSampleTests'
   dotnet test --project tests/Looah.Architecture.Tests -c Release -- --filter-class '*DocumentLinkTests'
   ```

5. **Commit the sources and what was generated together.** CI fails if they don't match. Title the pull request `docs(plugins): …`, so
   that it makes no release of looah.

### Add to a skill

Put what most tasks need in the skill's `SKILL.md`, and details in a file under its `references/`. An agent opens that only when `SKILL.md`
tells it to, so say there what the file has.

### Add a skill

Make `plugins/src/plugins/looah/skills/<name>/SKILL.md`. The build finds it by itself. It starts with:

```yaml
---
name: looah-example
description: 'Invoke when … Skip for … (looah-other-skill).'
---
```

- **`name` is the folder's name.**
- **`description` decides when an agent loads the skill.** Name the tasks and the words that a user would use, and which skill to use
  instead for what is close to it. It can have 1,024 characters.
- **Add the skill to the table above.** If it covers something new, add it to the description in `plugin.json` too.

### Rules for the text

- **A `csharp` block must be a sample of `EmbeddingSampleTests`,** character for character, like those of this guide.
- **A `lua` block is run with the safe libraries,** and must print what its `-->` comments say. Record those from LuaJIT.
- **A `lua syntax` block is only compiled.** Use it for scripts that need a host's objects.
- **Links are full URLs,** since the plugin is read outside the repository.
- **Text for one agent only** goes between `{{@if claude}}` or `{{@if antigravity}}` and `{{@endif}}`.

### Version it

The plugin's version is its own, and not looah's. **Raise it in every pull request that changes the plugin:** Claude Code compares it to
find updates, so with the same version nobody who has the plugin gets the change.

- **Patch** (0.1.0 to 0.1.1): corrections, clearer text, a new example.
- **Minor** (0.1.0 to 0.2.0): a new skill or topic, or a skill that is renamed or removed. From 1.0 on, the last two are a major version.

There is no release step. The change is out when it is merged, and users get it with:

```sh
claude plugin marketplace update looah-plugins
claude plugin update looah@looah-plugins
```

In Antigravity, they pull the clone and install again.

Related: [Getting started](getting-started.md), [Untrusted scripts](untrusted-scripts.md), [The dialect](dialect.md).
