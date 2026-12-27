# packages Specification

## Purpose

What looah's NuGet packages contain, how their versions relate, and when they are published.

## Requirements

### Requirement: What the packages contain
The system SHALL come as two NuGet packages of the same version, licensed MIT: `Looah`, with the runtime, the standard library, their API documentation and the source generators, and `Looah.IlTier`, with the runtime compiler. Neither SHALL bring other packages into a host.

#### Scenario: Install the main package
- **WHEN** a .NET 10 project outside the repository references `Looah` alone
- **THEN** it can run scripts, open the standard library, and use `[LuaObject]` and `[LuaScripts]`, with no other setting than its scripts as `AdditionalFiles`

#### Scenario: NativeAOT from packages
- **WHEN** a project that references both packages is published as a NativeAOT binary with warnings as errors
- **THEN** it builds and gives the same results as under the JIT

### Requirement: The runtime compiler matches the runtime
`Looah.IlTier` SHALL depend on exactly its own version of `Looah`.

#### Scenario: Different versions
- **WHEN** a project references `Looah.IlTier` and another version of `Looah`
- **THEN** restoring the project fails if that version is older, and gives NuGet's warning NU1608 if it is newer

### Requirement: Publishing
A push to `main` that passes the tests and makes no release SHALL publish a preview to GitHub Packages, whose version is above the last release and below the next, unless a later push replaces it before it starts. A release SHALL be published under its own version to GitHub Packages and then to nuget.org, from the release's tag. Packages that a project outside the repository can't use SHALL NOT be published.

#### Scenario: A preview
- **WHEN** a change is merged after release 0.1.0
- **THEN** GitHub Packages gets `0.1.1-preview.N`, and nuget.org gets nothing

#### Scenario: Publishing a release failed
- **WHEN** a release is tagged but its packages weren't published, and the maintainer runs the workflow with the tag
- **THEN** the packages missing from either place are published, built from the tag

#### Scenario: nuget.org isn't set up
- **WHEN** a release is made and the repository names no nuget.org profile
- **THEN** the packages go to GitHub Packages, and the workflow succeeds without nuget.org
