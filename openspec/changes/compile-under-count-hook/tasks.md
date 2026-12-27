# Tasks

## 1. Implementation

- [ ] 1.1 Give functions a slot for code that counts, and the compiler's queue the form that is asked for (design D1)
- [ ] 1.2 Emit code that counts: segments, slow paths that give back, entries in the middle, jumps after tests (D2, D3, D4)
- [ ] 1.3 Have the call helpers and the hooked loop enter it, and go on after `Due` (D2, D5)

## 2. Proof

- [ ] 2.1 Compare every event of a count hook over the conformance corpus, interpreted and compiled, with the frames below it
- [ ] 2.2 Verify that loops under an instruction budget run compiled, that memory measurements come out of the budget alike, that the longest functions get small .NET frames, and that nothing is allocated
- [ ] 2.3 Measure `ScriptBenchmarks` with a budget, interpreted and compiled, and without one before and after (engine R14)

## 3. Closing

- [ ] 3.1 Update `embedding.md`, `engine.md` and the decision log; verify `openspec validate compile-under-count-hook --strict` passes
