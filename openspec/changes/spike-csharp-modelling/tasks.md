# Tasks

## 1. Span-based front end

- [ ] 1.1 Add System.Memory to the front end's `netstandard2.0` build and to the build-time generator's package, and create `RESULTS-modelling.md`; verify the solution builds with no warnings and `GeneratorTests` pass
- [ ] 1.2 Move the lexer and parser to span input with token offsets (design D1), keeping the `string` version selectable for comparison; verify the compiler snapshots, the conformance corpus and the PUC-Rio oracle are unchanged
- [ ] 1.3 Run `FrontEnd` and `gencost` for both front ends on both targets; verify a real `dotnet build` of `BuildTime.Sample` and a design-time build both run the generator, and record the results

## 2. `[InlineArray]`

- [ ] 2.1 Replace `NativeResults` with an `[InlineArray(16)]` field and add `VarargBuffer` (design D2) behind a build flag; verify the conformance corpus passes on every tier and steady-state calls still allocate nothing
- [ ] 2.2 Run `Callbacks`, `CallStyles`, `fib`, `closures` and coroutine creation with and without the inline buffers; record time and bytes

## 3. Conclusions

- [ ] 3.1 Write the recommendation (front end input type, where M1 uses `[InlineArray]`) in `RESULTS-modelling.md` and update D-037 in `docs/spikes/decision-log.md`; verify every claim cites a measurement or test

## Workflow follow-up

- Land through a PR titled `test(compiler): spike C# modelling choices`.
- Archive once `RESULTS-modelling.md` is reviewed.
