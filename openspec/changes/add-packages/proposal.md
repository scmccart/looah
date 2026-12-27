# Proposal

## Why

looah can only be used from its source. Hosts need NuGet packages, and the source generators work from a package only if it is laid out for them.

## What Changes

- **Two packages.** `Looah` has the runtime, the standard library and the generators. `Looah.IlTier` has the optional runtime compiler.
- **CI makes and uses them:** a project outside the repository installs both, and runs under the JIT and as a NativeAOT binary.
- **Publishing.** Each push to `main` puts a preview on GitHub Packages. A release goes to GitHub Packages, then to nuget.org.
- **An MIT licence file.**

**Out of scope:** cutting the first release, signing packages, an icon.

This follows M4, as preparation of the first release.

## Capabilities

### New Capabilities
- `packages`: what the NuGet packages contain, and when they are published.

### Modified Capabilities

None.

## Impact

- **New:** `LICENSE`, `packaging/`, `tools/pack.sh`, `tools/package-version.sh`, `tests/PackageConsumer`.
- **Workflows:** a job in `ci.yml`, two in `release.yml`.
- **No code or public API changes.** The assemblies now contain their symbols.
