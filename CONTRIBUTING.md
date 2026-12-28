# Contributing

Bug reports and pull requests are welcome. For a way out of the sandbox, see [SECURITY.md](SECURITY.md) instead.

## Report a bug

Give the script, what you expected, what happened, and the version. looah follows Lua 5.1, and LuaJIT for LuaJIT's extensions,
so the output of PUC-Rio Lua 5.1.5 or LuaJIT for the same script settles most questions.
[The dialect](docs/guide/dialect.md) lists the differences that are meant.

## Change something

For anything larger than a fix, open an issue first, so that we can agree on it before you write it.

You need the .NET 10 SDK:

```sh
dotnet build Looah.slnx -c Release
dotnet test --solution Looah.slnx -c Release
git config core.hooksPath scripts/hooks   # once: checks your commit messages (needs Node 22.12 or later)
```

- **Read the [architecture doc](docs/architecture/README.md) for the layer you touch.** Its rules are what a review checks. The
  reasons are in the [decision log](docs/spikes/decision-log.md).
- **Add a test that fails without your change.** Record expected Lua output from PUC-Rio 5.1.5 or LuaJIT, not from looah.
- **Write your own code.** Don't copy from other Lua implementations, whatever their license.
- **For a claim about speed, add a BenchmarkDotNet result.**
- **If a user would notice the change,** update its page in the [guide](docs/README.md).
- **Titles follow [Conventional Commits](https://www.conventionalcommits.org),** such as `fix(stdlib): …`. A pull request is squashed into one
  commit with its title.

[CLAUDE.md](CLAUDE.md) has the rest of the conventions. It is written for coding agents, but holds for everyone.

Your contribution is under the [MIT license](LICENSE), as looah is.
