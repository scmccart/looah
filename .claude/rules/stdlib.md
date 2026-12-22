---
paths:
  - "src/Looah.StdLib/**"
---
# Standard library: opt-in, sandboxed

Read `docs/architecture/host-ports.md` before non-trivial changes, and `docs/architecture/engine.md` for functions that call back into Lua.

- A default state exposes no `io`, `os`, `debug`, bytecode loading or other way out (`host-ports R1`).
- Reach files, console, clock and environment only through a port; default adapters live in `Host/` (`host-ports R2`, `R5`).
- Adapters translate, they don't decide (`host-ports R5`). File ports resolve paths and confine them (`host-ports R6`).
- Expected IO failures return `nil, message, code` (`host-ports R7`).
- Use only `Looah.Runtime`'s public API. If that isn't enough, raise a design issue; don't add `InternalsVisibleTo` from the runtime (`host-ports R9`).
- `Looah.StdLib` may expose its own internals to `Looah.StdLib.Tests`, and to nothing else, for test hooks that coverage needs (`host-ports R9`, D-072).
- Behaviour follows the Lua 5.1 manual, checked against PUC-Rio output (`testing R1`).

Enforced by: `LayerTests` and `BannedSymbols.txt` (an error outside `Host/`).
