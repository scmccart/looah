<!-- rtk-instructions v2 -->
# Command output

Command output here is condensed to save tokens, keeping every signal and
dropping costly noise. Treat it as the complete result: run commands
normally, and batch related commands into one call to avoid extra turns.
Truncated results state their recovery path in their own output. Re-run a
command as `rtk bypass <cmd>` only when its result is unusable: empty when
output was clearly expected, contradicting its exit code, or garbled.
<!-- /rtk-instructions -->

## Project

looah aims to be the fastest and most accurate Lua implementation for .NET. It targets .NET 10 and uses its full capabilities; interop with .NET code is to be driven by Roslyn source generators (which, unlike the runtime, must target `netstandard2.0`). Shared MSBuild settings live in `Directory.Build.props`.

## Commit messages

Commits follow Conventional Commits, checked by commitlint (`commitlint.config.mjs`):
- Subject is `type(scope)!: subject`. Types: `feat`, `fix`, `docs`, `test`, `ci`, `build`, `refactor`, `perf`, `style`, `chore`, `revert`.
- Scopes are lower-case and name the area: `parser`, `compiler`, `vm`, `runtime`, `stdlib`, `interop`, `generators`, `bench`, `tests`, `ci`, `openspec`, `deps`.
- The subject starts lowercase, except for an acronym (`docs: README, …`). Headers are at most 100 characters.
- `!` marks a breaking change (a changed key, config, API or default).
- Merges keep `Merge …`, which the linter skips.
- `git config core.hooksPath scripts/hooks` (once per clone) runs `scripts/lint-commits --edit` as a `commit-msg` hook. `scripts/lint-commits` alone checks the commits not on `origin/main`; `scripts/lint-commits BASE` checks `BASE..HEAD`; `scripts/lint-commits --title TITLE` checks a PR title.
- PRs are squash-merged, so the PR title becomes the commit on `main` with ` (#NN)` appended. Titles follow the same rules, and are at most 93 characters to leave room for the suffix. The squash commit's body is empty (the repository's squash default is the PR title alone), so mark a breaking change in the title with `!`.
- `.github/workflows/commits.yml` checks every pushed and PR commit; `.github/workflows/pr-title.yml` checks PR titles (a required check), with the script and rules taken from the base commit.
- It runs commitlint through `npx` (Node ≥ 22.12), with `COMMITLINT_VERSION` pinned in `scripts/lint-commits` and moved by hand. To vet a bump, run `scripts/lint-commits $(git rev-list --max-parents=0 HEAD)` (from the root commit) over the whole history.
- Spec work under `openspec/` uses `docs(openspec): …`.

## Releases

- `.github/workflows/release.yml` runs release-please (`release-please-config.json`, `.release-please-manifest.json`) on every push to `main`. It keeps a release PR, `chore(release): X.Y.Z`, open. The `simple` release type bumps `<Version>` in `Directory.Build.props` (via `extra-files`) and `version.txt` and writes `CHANGELOG.md` with `feat`/`fix`/`perf`/`revert` sections; other types are left out of the notes.
- Versions follow the commits since the last release: `fix`/`perf` bump the patch, `feat` the minor, `!` or a `BREAKING CHANGE` footer the major. Before 1.0, breaking changes bump the minor. Use `feat`/`fix` for anything a user would notice, since the notes show nothing else.
- Merging the release PR tags `vX.Y.Z` and publishes a GitHub Release with that version's notes.
- release-please authenticates with a fine-grained PAT (secret `RELEASE_PLEASE_TOKEN`), because PRs opened with `GITHUB_TOKEN` trigger no workflows.
- Don't edit the version or `CHANGELOG.md` by hand. To force a version, set `"release-as": "X.Y.Z"` on the package in `release-please-config.json`, and remove it after that release. A `Release-As:` commit footer doesn't work here, because squash commits have no body.
