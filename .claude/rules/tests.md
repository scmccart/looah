---
paths:
  - "tests/**"
  - "bench/**"
---
# Tests and benchmarks

Read `docs/architecture/testing.md` before adding a new kind of test.

- Expected Lua output is recorded from PUC-Rio 5.1.5 (LuaJIT 2.1 for its extensions), never from looah (`testing R1`).
- Conformance scripts run on every tier (`testing R2`).
- Vendored suites stay unmodified; use a skip list with reasons (`testing R3`).
- No sleeps, wall clock, network, retries or shared statics (`testing R4`, `R7`, `R8`).
- Allocation-free paths have a zero-byte test (`testing R5`).
- A benchmark that decides something uses a full job and names its machine and runtime (`testing R9`).
- Changing `LayerTests` means the architecture changed: update `docs/architecture/README.md` in the same PR.
