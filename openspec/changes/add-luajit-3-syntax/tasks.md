# Tasks

Every recorded script comes from the pinned LuaJIT (b82d612) through `tools/record-luajit.sh`. "Both builds" means `netstandard2.0` and `net10.0`.

## 1. Baseline and shared contracts

- [ ] 1.1 Check that `add-official-test-suite` has landed, and keep `main` at 6a050e4 as the baseline that 4.2 and 6.3 measure in rounds interleaved with the change, since the machine's speed varies from hour to hour; verify the results are saved with the machine, runtime and commit
- [ ] 1.2 Add the seven bit opcodes to `OpCode`, `Instruction`'s modes, `ProtoListing` and `IrVerifier` (design D10); verify `InstructionTests` and `VerifierTests` cover each one, including an operand out of range, and the 13 `ListingTests` are unchanged
- [ ] 1.3 Move the 32-bit conversion and the bit operations into `LuaArithmetic`, expose `LuaBits.ToInt32`, and make `BitLibrary` use it (D10); verify `luajit/bit.lua` still matches, `BitLibrary` has no conversion of its own, and a both-builds test over boundary values (±2^31, ±2^32, 2^53 + 2, halves, 1e300, NaN, infinities)
- [ ] 1.4 Give `Proto` a main-chunk flag, `LuaChunk` the name it was loaded with, and `LuaDiagnostic` a physical line (D9, D13); verify `DiagnosticTests`, and that no code tests `LineDefined == 0` any more

## 2. Lexer

- [ ] 2.1 Read the new tokens (`!`, `!=`, `&`, `&&`, `|`, `||`, `~`, `<<`, `>>`, `~>>`, `?`, `?.`, `??`, `->`) and add the peek that restores the line (D2); verify `LexerTests` for each token and its neighbours (`a?.5`, `~ =`, `-->`), and that `const` and `continue` used as names keep 5.1's line information and its ambiguous-syntax error
- [ ] 2.2 Drop underscores in numerals (D9); verify recorded `luajit/syntax/underscores.lua`, that numerals without one are still read in place, and that `tonumber` rejects them
- [ ] 2.3 Read line directives, with the name and line rules of D9; verify recorded `luajit/syntax/directives.lua` and `.luajit` corpus entries for each malformed form, including the cases of design open question 3

## 3. Parser and code generator

- [ ] 3.1 Add the customary operators, empty statements, bit operators and constant folding, with the priorities of D1; verify recorded `luajit/syntax/precedence.lua` covering every pair of adjacent levels, and a both-builds test that folded results equal computed ones
- [ ] 3.2 Add `?:` with the method-call restriction (D3); verify recorded `luajit/syntax/conditional.lua` and corpus entries for the rejected forms (method in the middle, nested name before `:`, `::`)
- [ ] 3.3 Add `??` and `?.` in expressions, with `ExpKind.SafeCall` and exits added at the front of the list (D4, D11, D12); verify recorded `luajit/syntax/navigation.lua` for every form, every result-count context and evaluation order
- [ ] 3.4 Add compound assignment and `?.` in statements (D4, D5); verify recorded `luajit/syntax/compound.lua` with tracing metamethods, a target changed by the right-hand side for locals, upvalues, globals and fields, and corpus entries for `+ =`, `^=`, `??=`, `!=` and several targets
- [ ] 3.5 Add `continue` (D6); verify recorded `luajit/syntax/continue.lua` for each loop kind, captured locals and use as a name, corpus entries for both messages, and a test that a function using only `continue` compiles its breaks as before
- [ ] 3.6 Add `const` (D7); verify recorded `luajit/syntax/const.lua`, corpus entries for assignment and redeclaration in each form, and a runtime test for `const arg` before a vararg function
- [ ] 3.7 Add short functions (D8); verify recorded `luajit/syntax/short-functions.lua`, including tail calls, `debug.getinfo` lines and `|...| -> arg`
- [ ] 3.8 Update the corpus and fuzzers (D14): replace `unexpected-tilde.lua`, add fragments and new-syntax seeds; verify `SyntaxErrorCorpusTests` and `FuzzTests` pass on both builds, and the fuzzer compiles at least one input per new construct
- [ ] 3.9 Add hostile sources to `HostileSourceTests` (D12): 100,000-link `?.`, `??` and `|` chains, 10,000 `continue`s, nested `?:` and short functions past the limit, many constants with many nested functions; verify each compiles or is rejected on a 256 KB stack. That work for `?.` and constants grows linearly is by design, not by a test: an exit is put in front of a list, and constants are looked up in a dictionary. Check it once by measuring sources of doubling length, and record that in the decision log

## 4. Runtime

- [ ] 4.1 Run the bit opcodes in the interpreter, with the operand error of D10; verify recorded `luajit/syntax/bit-operators.lua` and `luajit/syntax/operand-names.lua`, and a zero-allocation test for all seven operators
- [ ] 4.2 Measure the interpreter loop (engine R14): `ScriptBenchmarks` before and after in interleaved rounds, plus a new `bitops.lua` against `bit.*` calls; verify no script slows by more than 3%, or take D10's fallback and measure both forms; put the numbers in the decision log
- [ ] 4.3 Carry directive names and lines through `LuaProto`, tracebacks and `debug`, cache shortened names, and add `ChunkName` to `LuaFunction` and `LuaCallLevel` (D9, D13); verify recorded `luajit/debug/directives.lua`, a test that a renamed chunk still reports the host's name, and one with a 1 MB name and 10,000 functions that shortens it once

## 5. Library

- [ ] 5.1 Keep a well-formed directive on a file's first line, through `LuaEngine.StartsWithLineDirective` (D9); verify file tests for a directive, a `#!` line, `# a comment`, `# 2024 My script`, a byte-order mark before each, and each through `loadfile`, `dofile` and `require`

## 6. Proof and closing

- [ ] 6.1 Run the whole corpus and the official suite on every tier; verify all pass, with `errors.lua` lines 39 to 41 as the only new skips, in category `luajit`
- [ ] 6.2 Run the new scripts through the NativeAOT harness; verify output equal to the JIT's, no AOT or trim warnings, and record the size change
- [ ] 6.3 Compare `FrontEndBenchmarks` with the baseline; verify compile time and allocations for 5.1 sources are within noise, or explain the difference in the decision log
- [ ] 6.4 Update `docs/embedding.md` (the syntax, the rules that surprise, attributing scripts by `ChunkName`), D-044, D-048 and D-076, and add a decision-log entry with the answers to the open questions; verify the samples run as tests and `openspec validate add-luajit-3-syntax --strict` passes
