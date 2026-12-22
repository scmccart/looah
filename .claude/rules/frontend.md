---
paths:
  - "src/Looah.Frontend/**"
---
# Front end: source text in, IR or diagnostics out

Read `docs/architecture/pure-core.md` and `docs/architecture/types-and-errors.md` before non-trivial changes.

- No IO, clock, culture-dependent formatting or mutable statics (`pure-core R1`).
- No knowledge of `Value`, tables or the engine; the runtime converts IR constants (`pure-core R2`).
- The syntax tree and finished IR are immutable (`pure-core R3`).
- These sources also compile into `Looah.Generators` for `netstandard2.0`. Newer APIs go behind `#if NET` with identical results (`pure-core R4`).
- Bad source returns a diagnostic; nothing thrown leaves the assembly (`types-and-errors R3`).
- Error wording that Lua code can see matches PUC-Rio 5.1.5 (`types-and-errors R4`).
- An IR change affects every tier and the build-time generator: check them all.

Enforced by: `LayerTests`, `BannedSymbols.txt`, and the `netstandard2.0` build of both projects.
