# Enforcement

What the build and tests check today, and what relies on review. When a rule gains a check, move it up.

## Checked

| Rule | Check |
| --- | --- |
| Dependency rule; pure-core R2, R4 (packages), R8 | `LayerTests`: each project's references and packages must equal an exact list |
| host-ports R9 | `LayerTests`: no `InternalsVisibleTo` from the runtime to the standard library |
| pure-core R1 (IO, clock, randomness, environment); host-ports R2, R5 | `src/BannedSymbols.txt`, an error everywhere except `src/Looah.StdLib/Host/` |
| engine R6, R7 | `src/BannedSymbols.DynamicCode.txt`, an error everywhere except `Looah.IlTier`; trim and AOT analyzers (`IsAotCompatible`) |
| types-and-errors R2, for a switch expression with no `_` arm | CS8509 as an error |
| No warnings of any kind in `src/` and `tests/` | `TreatWarningsAsErrors` |

Suppressing one of these in code needs a comment that names the rule and an entry under "Exceptions in force" in the [README](README.md).

## To add with the code it checks

| Rule | Check | When |
| --- | --- | --- |
| engine R1, R2, R13; testing R1, R2 | conformance corpus and official suite, run on every tier | M1 for the interpreter; each tier as it lands |
| engine R3, R4; testing R11 | recursion, nesting and memory attack tests | M1 |
| engine R5; testing R5 | allocation tests | M1 |
| engine R6 | NativeAOT publish in CI, with no warnings and matching output | M1 |
| host-ports R1, R6 | tests of a default state's globals, and path-escape tests | M2 |
| pure-core R5, R7; testing R6 | generator caching and determinism tests | M3 |

## Review only

engine R8–R12 and R14; pure-core R3 and R6; types-and-errors R1 and R3–R9; host-ports R3, R4, R7, R8 and R10; testing R3, R4, R7–R10 and R12.
