# Tasks

## 1. Implementation

- [x] 1.1 Give shapes ids and tables lookups by site (design D1); verify that ids aren't reused after shapes are collected
- [x] 1.2 Use sites for fields, methods and globals in compiled code, with one `Index` and `NewIndex` (D2, D3)
- [x] 1.3 Add the short paths for calls, returns and tail calls (D4)
- [x] 1.4 Run protected calls and `__call` without the loop (D5); verify by the .NET stack
- [x] 1.5 Compile the bit operators inline

## 2. Proof

- [x] 2.1 Add a conformance script that sends one instruction through every kind of table and change, recorded from PUC-Rio; verify it passes on every tier
- [x] 2.2 Verify that the longest functions still get small .NET frames, and that fields and methods allocate nothing
- [ ] 2.3 Measure `ScriptBenchmarks` for the interpreter before and after, and for compiled code before and after, on a quiet machine (engine R14)

## 3. Closing

- [ ] 3.1 Update `engine.md`, D-099 and the decision log; verify `openspec validate speed-up-compiled-code --strict` passes
