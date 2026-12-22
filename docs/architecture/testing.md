# Testing

How looah proves it is accurate and fast. Governs `tests/`, `bench/` and what each PR must bring with it. Code review enforces the **Rules** section; reviewers cite rules by number (`testing R1`).

## Why

"Most accurate" and "fastest" are claims about behaviour other people can check, so they need outside references: PUC-Rio Lua 5.1.5, LuaJIT 2.1, the official test suite, and the competing .NET implementations. Several tiers running the same scripts also give a strong free check: they must agree.

## The idea

| Kind | Question it answers | Where |
| --- | --- | --- |
| Unit | Does this helper, table or lexer rule work? | `tests/<Project>.Tests` |
| Conformance | Does Lua code behave as in the reference? | official Lua 5.1 suite and LuaJIT's tests, plus a corpus of `.lua` files with recorded reference output |
| Differential | Do all tiers agree? | the same scripts, run through every tier |
| Model and property | Does an invariant survive random operations? | tables, strings, number formatting |
| Snapshot | Did generated C#, IR or a diagnostic change? | front end and generators |
| Generator host | Does the generator cache, and does its output compile? | generators |
| Allocation | Is this path still free of garbage? | runtime, interop |
| Architecture | Do references still point the right way? | `tests/Looah.Architecture.Tests` |
| NativeAOT | Does it work published, with no warnings? | an AOT harness run in CI |
| Benchmark | How fast, and against whom? | `bench/`, run by hand |

## Rules

- **R1. A Lua behaviour change MUST come with a Lua script whose expected output was recorded from the reference**: PUC-Rio 5.1.5, or LuaJIT 2.1 for its extensions (D-019). Never record looah's own output as the expectation. A script the reference can't run says why in its header.
- **R2. Conformance scripts MUST run on every tier** in one parameterised test. A tier that skips a script lists it with a reason. A difference between tiers is a bug even when no test expected otherwise.
- **R3. The official test suites are vendored as data, unmodified, with their licences.** Lines that can't pass go in a skip list with a reason; the files aren't edited.
- **R4. CI MUST NOT need a Lua binary or the network** beyond package restore. Reference output is committed.
- **R5. A path claimed to be allocation-free MUST have a test asserting zero bytes** in steady state, with `GC.GetAllocatedBytesForCurrentThread`. Test projects turn concurrent GC off, since a background GC's pause adds the unused rest of each thread's allocation context (up to 8 KB) to its count.
- **R6. A generator change MUST test three things:** the snapshot, that the output compiles and runs, and that an unrelated edit reuses cached steps.
- **R7. Tests MUST be parallel-safe and hermetic:** no sleeps, wall clock, shared mutable statics or files outside a temporary directory. Time comes from a fake `TimeProvider`.
- **R8. A flaky test is a bug with a cause.** No retries or skips. Capture the failing test's name and output before rerunning.
- **R9. A performance claim MUST cite a BenchmarkDotNet result** with time and allocations, the machine and the runtime, compared with MoonSharp, NLua and Lua-CSharp where they can run the workload. Use a full job, not `ShortRun`, for a number that decides something (D-003).
- **R10. Benchmarks don't gate CI on time**, because shared runners are too noisy. CI builds them. Allocation budgets (D-041) are checked by tests.
- **R11. Containment of untrusted scripts MUST be tested by attack:** runaway recursion, deep nesting in source, huge strings and tables, sandbox escapes.
- **R12. Prefer real objects to fakes, and fakes to mocks.** Only host ports need fakes.

## Anti-patterns

- **Updating an expected file because the test failed.** Instead: rerun the reference; if it agrees with the old file, looah is wrong.
- **A conformance test for the interpreter only, "for now".** Instead: run every tier, with a listed skip.
- **Comparing benchmark numbers from different machines or sessions.** Instead: alternate the two versions in one session.

## PR checklist

- [ ] New Lua behaviour has a reference-checked script, run on every tier (R1, R2).
- [ ] New hot paths have an allocation test (R5) and benchmark numbers (R9).
- [ ] No sleeps, clocks, retries or unexplained skips (R7, R8).

## References

The architecture plugin's `testing-architecture` skill; D-003, D-007, D-019, D-041 in the [decision log](../spikes/decision-log.md).
