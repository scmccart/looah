---
paths:
  - "src/Looah.Generators/**"
---
# Generators: symbols or Lua in, C# out

Read `docs/architecture/pure-core.md` and `docs/architecture/types-and-errors.md` before non-trivial changes.

- Pipeline models are immutable, equatable and hold no `ISymbol`, `SyntaxNode` or `Compilation` (`pure-core R5`).
- Decide in the model, then print (`pure-core R6`). Output is deterministic (`pure-core R7`).
- No Looah reference and no shipped dependency (`pure-core R8`). `Microsoft.CodeAnalysis.CSharp` stays at 5.0.0 and `System.Memory` at 4.6.0: newer versions stop the generator loading in older hosts (D-011, D-037).
- What can't be bound is a diagnostic with an ID and a location, never a generator exception (`types-and-errors R4`).
- Generated code calls marshalers' statics directly, uses no reflection and has no AOT warnings (`engine R7`, D-014).
- Ship a snapshot, a test that compiles and runs the output, and a caching test (`testing R6`).

Enforced by: `LayerTests`, the Roslyn analyzer rules (`EnforceExtendedAnalyzerRules`), `BannedSymbols*.txt`.
