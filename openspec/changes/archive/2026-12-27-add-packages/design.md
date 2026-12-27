# Design

Builds on D-011 (the oldest Roslyn supported), D-034 (the IL tier is separate) and D-037 (the generator has no dependencies). The layers don't change; `packaging/` only packs what `src/` builds. The reasons and alternatives are in D-103.

## D1 Two packages, listed by hand

`packaging/<id>/<id>.nuspec` lists each file. `Looah` has three assemblies in `lib/net10.0` and the generator in `analyzers/dotnet/cs`. `Looah.IlTier` depends on exactly its own version of `Looah`.

## D2 Versions

release-please owns the version. A preview is the patch after it, with `-preview.` and the workflow's run number, so it sorts after the last release and before the next, whatever that is.

## D3 The check is a user's project

`tools/pack.sh` copies `tests/PackageConsumer` to a temporary folder, where none of the repository's build files apply, and restores looah from the new packages only. The same script runs in CI and before publishing.

## D4 Publishing

GitHub Packages takes the workflow's own token. nuget.org takes a short-lived key by trusted publishing, so no key is stored. Its job is skipped until the maintainer has set the repository variable `NUGET_USER`.
