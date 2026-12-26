---
paths:
  - "src/Looah.Runtime/**"
  - "src/Looah.IlTier/**"
---
# Engine: values, interpreter, tiers

Read `docs/architecture/engine.md` before non-trivial changes. Its decision table links to the measurements behind each design.

- Every tier runs the shared `CallInfo` frame and returns a `CompiledResult`; compiled code goes back to the loop instead of nesting one (`engine R1`).
- An operation's semantics live once, in a helper all tiers use (`engine R2`).
- Lua-to-Lua calls don't recurse in .NET, except compiled code within 64 KB of stack; re-entries count against the nesting limit (`engine R3`).
- Scripts are untrusted: anything they can grow has a cap or belongs to the engine (`engine R4`, `engine R9`).
- No steady-state allocation on the hot path (`engine R5`), and benchmarks before and after a change to it (`engine R14`).
- Dynamic code only in `Looah.IlTier`; the runtime never references it (`engine R6`).
- `Unsafe` access states the invariant it rests on (`engine R12`).
- `pcall` must not swallow looah's own bugs (`types-and-errors R6`).

Enforced by: `LayerTests`, `BannedSymbols*.txt`, the AOT analyzers. The rest is review until the M1 tests exist (`docs/architecture/enforcement.md`).
